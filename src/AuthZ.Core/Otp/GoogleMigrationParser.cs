using System.Text;
using AuthZ.Core.Models;

namespace AuthZ.Core.Otp;

public sealed record GoogleMigrationBatch(
    string Uri,
    int FirstAccountNumber,
    int Count,
    int TotalAccounts,
    int BatchIndex,
    int BatchCount);

// Dekoder protobuf mandiri untuk URI ekspor Google Authenticator (otpauth-migration://offline?data=...)
public static class GoogleMigrationParser
{
    public static bool IsMigrationUri(string? text)
        => !string.IsNullOrWhiteSpace(text) &&
           text.Trim().StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? rawUri, out List<OtpAccount> accounts, out string? error)
    {
        accounts = [];
        error = null;

        if (string.IsNullOrWhiteSpace(rawUri))
        {
            error = "Migration URI cannot be empty.";
            return false;
        }

        var trimmed = rawUri.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals("otpauth-migration", StringComparison.OrdinalIgnoreCase))
        {
            error = "Invalid Google Authenticator migration URI.";
            return false;
        }

        var query = OtpAuthUriParser.ParseQueryString(uri.Query);
        if (!query.TryGetValue("data", out var encodedData) || string.IsNullOrWhiteSpace(encodedData))
        {
            error = "Missing 'data' payload in migration URI.";
            return false;
        }

        byte[] payloadBytes;
        try
        {
            var normalizedB64 = encodedData.Replace(' ', '+').Replace('-', '+').Replace('_', '/');
            var mod = normalizedB64.Length % 4;
            if (mod != 0)
            {
                normalizedB64 = normalizedB64.PadRight(normalizedB64.Length + (4 - mod), '=');
            }
            payloadBytes = Convert.FromBase64String(normalizedB64);
        }
        catch
        {
            error = "Invalid Base64 data in migration payload.";
            return false;
        }

        try
        {
            var idx = 0;
            while (idx < payloadBytes.Length)
            {
                var tag = ReadVarint(payloadBytes, ref idx);
                var fieldNumber = (int)(tag >> 3);
                var wireType = (int)(tag & 0x07);

                if (fieldNumber == 1 && wireType == 2)
                {
                    var length = (int)ReadVarint(payloadBytes, ref idx);
                    if (length < 0 || idx + length > payloadBytes.Length)
                    {
                        error = "Truncated protobuf entry in migration payload.";
                        return false;
                    }

                    var entrySpan = payloadBytes.AsSpan(idx, length);
                    idx += length;

                    var parsed = ParseOtpParameters(entrySpan);
                    if (parsed is not null)
                    {
                        accounts.Add(parsed);
                    }
                }
                else
                {
                    SkipField(payloadBytes, ref idx, wireType);
                }
            }

            if (accounts.Count == 0)
            {
                error = "No OTP accounts found in migration payload.";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to decode migration payload: {ex.Message}";
            return false;
        }
    }

    public static IReadOnlyList<GoogleMigrationBatch> EncodeMigrationBatches(
        IReadOnlyList<OtpAccount> accounts,
        int maxPerBatch = 10)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var perBatch = Math.Max(1, maxPerBatch);
        var validAccounts = accounts
            .Where(a => Base32Codec.TryDecode(a.SecretBase32, out var decoded) && decoded.Length > 0)
            .ToList();

        if (validAccounts.Count == 0)
        {
            return [];
        }

        var batchCount = (int)Math.Ceiling(validAccounts.Count / (double)perBatch);
        var batchId = batchCount > 1 ? Random.Shared.Next(1, int.MaxValue) : 0;
        var results = new List<GoogleMigrationBatch>(batchCount);

        for (var i = 0; i < batchCount; i++)
        {
            var start = i * perBatch;
            var slice = validAccounts.Skip(start).Take(perBatch).ToList();
            var uri = EncodeMigrationUri(slice, batchSize: batchCount, batchIndex: i, batchId: batchId);
            results.Add(new GoogleMigrationBatch(uri, start + 1, slice.Count, validAccounts.Count, i, batchCount));
        }

        return results;
    }

    public static string EncodeMigrationUri(
        IReadOnlyList<OtpAccount> accounts,
        int batchSize = 1,
        int batchIndex = 0,
        int batchId = 0)
    {
        using var payloadMs = new MemoryStream();
        foreach (var acc in accounts)
        {
            if (!Base32Codec.TryDecode(acc.SecretBase32, out var secretBytes) || secretBytes.Length == 0)
            {
                continue;
            }

            using var entryMs = new MemoryStream();
            WriteBytesField(entryMs, 1, secretBytes);

            var name = !string.IsNullOrWhiteSpace(acc.Issuer) && !string.IsNullOrWhiteSpace(acc.AccountName)
                ? $"{acc.Issuer.Trim()}:{acc.AccountName.Trim()}"
                : (!string.IsNullOrWhiteSpace(acc.AccountName) ? acc.AccountName.Trim() : acc.Issuer.Trim());

            if (!string.IsNullOrWhiteSpace(name))
            {
                WriteStringField(entryMs, 2, name);
            }

            if (!string.IsNullOrWhiteSpace(acc.Issuer))
            {
                WriteStringField(entryMs, 3, acc.Issuer.Trim());
            }

            var algEnum = acc.Algorithm switch
            {
                OtpAlgorithm.Sha256 => 2UL,
                OtpAlgorithm.Sha512 => 3UL,
                _ => 1UL
            };
            WriteVarintField(entryMs, 4, algEnum);
            WriteVarintField(entryMs, 5, acc.Digits == 8 ? 2UL : 1UL);
            WriteVarintField(entryMs, 6, acc.Type == OtpType.Hotp ? 1UL : 2UL);

            if (acc.Type == OtpType.Hotp && acc.Counter > 0)
            {
                WriteVarintField(entryMs, 7, (ulong)acc.Counter);
            }

            WriteBytesField(payloadMs, 1, entryMs.ToArray());
        }

        var safeBatchSize = Math.Max(1, batchSize);
        var safeBatchIndex = Math.Clamp(batchIndex, 0, safeBatchSize - 1);

        WriteVarintField(payloadMs, 2, 1); // version = 1
        WriteVarintField(payloadMs, 3, (ulong)safeBatchSize); // batch_size
        WriteVarintField(payloadMs, 4, (ulong)safeBatchIndex); // batch_index
        if (batchId > 0)
        {
            WriteVarintField(payloadMs, 5, (ulong)batchId); // batch_id
        }

        var base64 = Convert.ToBase64String(payloadMs.ToArray());
        return $"otpauth-migration://offline?data={Uri.EscapeDataString(base64)}";
    }

    private static OtpAccount? ParseOtpParameters(ReadOnlySpan<byte> data)
    {
        byte[] secretBytes = [];
        var name = string.Empty;
        var issuer = string.Empty;
        var algorithm = OtpAlgorithm.Sha1;
        var digits = 6;
        var type = OtpType.Totp;
        long counter = 0;

        var idx = 0;
        while (idx < data.Length)
        {
            var tag = ReadVarint(data, ref idx);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 1 when wireType == 2:
                    secretBytes = ReadLengthDelimited(data, ref idx).ToArray();
                    break;
                case 2 when wireType == 2:
                    name = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref idx));
                    break;
                case 3 when wireType == 2:
                    issuer = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref idx));
                    break;
                case 4 when wireType == 0:
                    var algVal = ReadVarint(data, ref idx);
                    algorithm = algVal switch
                    {
                        2 => OtpAlgorithm.Sha256,
                        3 => OtpAlgorithm.Sha512,
                        _ => OtpAlgorithm.Sha1
                    };
                    break;
                case 5 when wireType == 0:
                    var digitsVal = ReadVarint(data, ref idx);
                    digits = digitsVal == 2 ? 8 : 6;
                    break;
                case 6 when wireType == 0:
                    var typeVal = ReadVarint(data, ref idx);
                    type = typeVal == 1 ? OtpType.Hotp : OtpType.Totp;
                    break;
                case 7 when wireType == 0:
                    counter = (long)ReadVarint(data, ref idx);
                    break;
                default:
                    SkipField(data, ref idx, wireType);
                    break;
            }
        }

        if (secretBytes.Length == 0)
        {
            return null;
        }

        var accountName = name;
        var colonIdx = name.IndexOf(':');
        if (colonIdx > 0)
        {
            var prefix = name[..colonIdx].Trim();
            accountName = name[(colonIdx + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(issuer))
            {
                issuer = prefix;
            }
        }

        return new OtpAccount
        {
            Issuer = issuer.Trim(),
            AccountName = accountName.Trim(),
            SecretBase32 = Base32Codec.Encode(secretBytes),
            Type = type,
            Algorithm = algorithm,
            Digits = digits,
            Period = 30,
            Counter = Math.Max(0, counter),
            Group = "General",
            AccentHex = OtpAuthUriParser.PickAccentHex(issuer, accountName),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private static ReadOnlySpan<byte> ReadLengthDelimited(ReadOnlySpan<byte> data, ref int idx)
    {
        var length = (int)ReadVarint(data, ref idx);
        if (length < 0 || idx + length > data.Length)
        {
            throw new FormatException("Malformed protobuf length-delimited field.");
        }

        var slice = data.Slice(idx, length);
        idx += length;
        return slice;
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int idx)
    {
        ulong result = 0;
        var shift = 0;
        while (idx < data.Length)
        {
            var b = data[idx++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }
            shift += 7;
            if (shift > 63)
            {
                throw new FormatException("Protobuf varint overflow.");
            }
        }

        throw new FormatException("Unexpected end of protobuf stream.");
    }

    private static void SkipField(ReadOnlySpan<byte> data, ref int idx, int wireType)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint(data, ref idx);
                break;
            case 1:
                idx = Math.Min(data.Length, idx + 8);
                break;
            case 2:
                var len = (int)ReadVarint(data, ref idx);
                idx = Math.Min(data.Length, idx + Math.Max(0, len));
                break;
            case 5:
                idx = Math.Min(data.Length, idx + 4);
                break;
            default:
                throw new FormatException($"Unsupported protobuf wire type {wireType}.");
        }
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static void WriteVarintField(Stream stream, int fieldNumber, ulong value)
    {
        WriteVarint(stream, (ulong)((fieldNumber << 3) | 0));
        WriteVarint(stream, value);
    }

    private static void WriteBytesField(Stream stream, int fieldNumber, byte[] bytes)
    {
        WriteVarint(stream, (ulong)((fieldNumber << 3) | 2));
        WriteVarint(stream, (ulong)bytes.Length);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteStringField(Stream stream, int fieldNumber, string text)
    {
        WriteBytesField(stream, fieldNumber, Encoding.UTF8.GetBytes(text));
    }
}
