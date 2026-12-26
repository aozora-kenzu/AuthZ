using System.Text;

namespace AuthZ.Core.Otp;

// Enkoder & dekoder Base32 sesuai RFC 4648 untuk secret TOTP/HOTP
public static class Base32Codec
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private static readonly int[] LookupTable = CreateLookupTable();

    private static int[] CreateLookupTable()
    {
        var table = new int[128];
        Array.Fill(table, -1);
        for (var i = 0; i < Alphabet.Length; i++)
        {
            table[Alphabet[i]] = i;
            table[char.ToLowerInvariant(Alphabet[i])] = i;
        }
        return table;
    }

    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch) || ch == '-' || ch == '=')
            {
                continue;
            }
            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }

    public static bool IsValid(string? input)
    {
        var normalized = Normalize(input);
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (var ch in normalized)
        {
            if (ch >= 128 || LookupTable[ch] < 0)
            {
                return false;
            }
        }

        return TryDecode(normalized, out var bytes) && bytes.Length > 0;
    }

    public static byte[] Decode(string input)
    {
        if (!TryDecode(input, out var result))
        {
            throw new FormatException("Invalid Base32 secret format.");
        }

        return result;
    }

    public static bool TryDecode(string? input, out byte[] bytes)
    {
        var normalized = Normalize(input);
        if (normalized.Length == 0)
        {
            bytes = [];
            return false;
        }

        var output = new List<byte>((normalized.Length * 5) / 8);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var ch in normalized)
        {
            if (ch >= 128)
            {
                bytes = [];
                return false;
            }

            var val = LookupTable[ch];
            if (val < 0)
            {
                bytes = [];
                return false;
            }

            buffer = (buffer << 5) | val;
            bitsLeft += 5;

            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        bytes = output.ToArray();
        return bytes.Length > 0;
    }

    public static string Encode(ReadOnlySpan<byte> data, bool includePadding = false)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(((data.Length * 8) + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;

            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                sb.Append(Alphabet[(buffer >> bitsLeft) & 0x1F]);
            }
        }

        if (bitsLeft > 0)
        {
            sb.Append(Alphabet[(buffer << (5 - bitsLeft)) & 0x1F]);
        }

        if (includePadding)
        {
            while (sb.Length % 8 != 0)
            {
                sb.Append('=');
            }
        }

        return sb.ToString();
    }
}
