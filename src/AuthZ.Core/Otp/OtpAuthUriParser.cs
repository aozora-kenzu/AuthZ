using System.Text;
using AuthZ.Core.Models;

namespace AuthZ.Core.Otp;

// Parser dan builder untuk URI standar otpauth://totp/... dan otpauth://hotp/...
public static class OtpAuthUriParser
{
    public static bool TryParse(string? rawUri, out OtpAccount? account, out string? error)
    {
        account = null;
        error = null;

        if (string.IsNullOrWhiteSpace(rawUri))
        {
            error = "URI cannot be empty.";
            return false;
        }

        var trimmed = rawUri.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            error = "Invalid URI format.";
            return false;
        }

        if (!uri.Scheme.Equals("otpauth", StringComparison.OrdinalIgnoreCase))
        {
            error = "URI must start with otpauth://.";
            return false;
        }

        OtpType type;
        if (uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase))
        {
            type = OtpType.Totp;
        }
        else if (uri.Host.Equals("hotp", StringComparison.OrdinalIgnoreCase))
        {
            type = OtpType.Hotp;
        }
        else
        {
            error = $"Unsupported OTP type '{uri.Host}'. Expected totp or hotp.";
            return false;
        }

        var query = ParseQueryString(uri.Query);
        if (!query.TryGetValue("secret", out var rawSecret) || string.IsNullOrWhiteSpace(rawSecret))
        {
            error = "Missing required 'secret' parameter.";
            return false;
        }

        var secret = Base32Codec.Normalize(rawSecret);
        if (!Base32Codec.IsValid(secret))
        {
            error = "Secret parameter is not valid Base32.";
            return false;
        }

        var rawLabel = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        var labelIssuer = string.Empty;
        var accountName = rawLabel;

        var colonIdx = rawLabel.IndexOf(':');
        if (colonIdx > 0)
        {
            labelIssuer = rawLabel[..colonIdx].Trim();
            accountName = rawLabel[(colonIdx + 1)..].Trim();
        }

        var issuer = query.TryGetValue("issuer", out var qIssuer) && !string.IsNullOrWhiteSpace(qIssuer)
            ? qIssuer.Trim()
            : labelIssuer;

        var algorithm = OtpAlgorithm.Sha1;
        if (query.TryGetValue("algorithm", out var rawAlg) && !string.IsNullOrWhiteSpace(rawAlg))
        {
            algorithm = rawAlg.Trim().ToUpperInvariant() switch
            {
                "SHA1" or "SHA-1" => OtpAlgorithm.Sha1,
                "SHA256" or "SHA-256" => OtpAlgorithm.Sha256,
                "SHA512" or "SHA-512" => OtpAlgorithm.Sha512,
                _ => OtpAlgorithm.Sha1
            };
        }

        var digits = 6;
        if (query.TryGetValue("digits", out var rawDigits) && int.TryParse(rawDigits, out var parsedDigits))
        {
            if (parsedDigits is >= 6 and <= 8)
            {
                digits = parsedDigits;
            }
        }

        var period = 30;
        if (query.TryGetValue("period", out var rawPeriod) && int.TryParse(rawPeriod, out var parsedPeriod))
        {
            if (parsedPeriod is >= 5 and <= 300)
            {
                period = parsedPeriod;
            }
        }

        long counter = 0;
        if (query.TryGetValue("counter", out var rawCounter) && long.TryParse(rawCounter, out var parsedCounter))
        {
            counter = Math.Max(0, parsedCounter);
        }

        account = new OtpAccount
        {
            Issuer = issuer,
            AccountName = accountName,
            SecretBase32 = secret,
            Type = type,
            Algorithm = algorithm,
            Digits = digits,
            Period = period,
            Counter = counter,
            Group = "General",
            AccentHex = PickAccentHex(issuer, accountName),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        return true;
    }

    public static string BuildUri(OtpAccount account)
    {
        var typePart = account.Type == OtpType.Hotp ? "hotp" : "totp";
        var label = !string.IsNullOrWhiteSpace(account.Issuer) && !string.IsNullOrWhiteSpace(account.AccountName)
            ? $"{account.Issuer.Trim()}:{account.AccountName.Trim()}"
            : (!string.IsNullOrWhiteSpace(account.AccountName) ? account.AccountName.Trim() : account.Issuer.Trim());

        var sb = new StringBuilder();
        sb.Append("otpauth://").Append(typePart).Append('/').Append(Uri.EscapeDataString(label));
        sb.Append("?secret=").Append(Uri.EscapeDataString(Base32Codec.Normalize(account.SecretBase32)));

        if (!string.IsNullOrWhiteSpace(account.Issuer))
        {
            sb.Append("&issuer=").Append(Uri.EscapeDataString(account.Issuer.Trim()));
        }

        var alg = account.Algorithm switch
        {
            OtpAlgorithm.Sha256 => "SHA256",
            OtpAlgorithm.Sha512 => "SHA512",
            _ => "SHA1"
        };
        sb.Append("&algorithm=").Append(alg);
        sb.Append("&digits=").Append(account.Digits);

        if (account.Type == OtpType.Hotp)
        {
            sb.Append("&counter=").Append(account.Counter);
        }
        else
        {
            sb.Append("&period=").Append(account.Period);
        }

        return sb.ToString();
    }

    public static string PickAccentHex(string? issuer, string? accountName)
    {
        var palette = new[] { "#58a6ff", "#3fb950", "#bc8cff", "#e3b341", "#d29922", "#f85149" };
        var seed = $"{issuer}|{accountName}".ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(seed))
        {
            return palette[0];
        }

        unchecked
        {
            var hash = 23;
            foreach (var ch in seed)
            {
                hash = (hash * 31) + ch;
            }
            return palette[(hash & int.MaxValue) % palette.Length];
        }
    }

    internal static Dictionary<string, string> ParseQueryString(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return result;
        }

        var trimmed = query.TrimStart('?');
        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIdx = pair.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..eqIdx].Replace('+', ' '));
            var value = Uri.UnescapeDataString(pair[(eqIdx + 1)..].Replace('+', ' '));
            result[key] = value;
        }

        return result;
    }
}
