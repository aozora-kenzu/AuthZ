using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AuthZ.Core.Otp;

namespace AuthZ.Core.Security;

// Meredaksi secret OTP, URI otpauth, payload migrasi, dan token terdaftar sebelum masuk ke log UI/file
public sealed partial class SecretRedactor
{
    private readonly ConcurrentDictionary<string, byte> _registeredSecrets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Regex> _flexibleSecretPatterns = new(StringComparer.OrdinalIgnoreCase);

    public void RegisterSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        var trimmed = secret.Trim();
        if (trimmed.Length >= 8)
        {
            _registeredSecrets[trimmed] = 0;
        }

        var normalized = Base32Codec.Normalize(trimmed);
        if (normalized.Length >= 8)
        {
            _registeredSecrets[normalized] = 0;
            _flexibleSecretPatterns.GetOrAdd(normalized, BuildFlexibleSecretRegex);
        }
    }

    public void UnregisterSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        var trimmed = secret.Trim();
        _registeredSecrets.TryRemove(trimmed, out _);

        var normalized = Base32Codec.Normalize(trimmed);
        if (!string.IsNullOrEmpty(normalized))
        {
            _registeredSecrets.TryRemove(normalized, out _);
            _flexibleSecretPatterns.TryRemove(normalized, out _);
        }
    }

    public string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var text = input;

        // Redaksi parameter secret=... pada otpauth://
        text = OtpSecretParamRegex().Replace(text, "$1[REDACTED]");

        // Redaksi payload data=... pada otpauth-migration://
        text = MigrationDataParamRegex().Replace(text, "$1[REDACTED]");

        // Redaksi semua secret terdaftar di runtime (persis)
        foreach (var secret in _registeredSecrets.Keys)
        {
            if (text.Contains(secret, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Replace(secret, "[REDACTED]", StringComparison.OrdinalIgnoreCase);
            }
        }

        // Redaksi secret Base32 yang dipisahkan spasi atau strip (mis. JBSW Y3DP EHPK 3PXP)
        foreach (var pattern in _flexibleSecretPatterns.Values)
        {
            if (pattern.IsMatch(text))
            {
                text = pattern.Replace(text, "[REDACTED]");
            }
        }

        return text;
    }

    private static Regex BuildFlexibleSecretRegex(string normalizedSecret)
    {
        var pattern = string.Join(@"[\s-]*", normalizedSecret.Select(ch => Regex.Escape(ch.ToString())));
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    [GeneratedRegex(@"(secret=)([^&\s""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex OtpSecretParamRegex();

    [GeneratedRegex(@"(otpauth-migration://[^\s""']*?data=)([^&\s""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex MigrationDataParamRegex();
}
