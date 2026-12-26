using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace AuthZ.Core.Security;

// Meredaksi secret OTP, URI otpauth, payload migrasi, dan token terdaftar sebelum masuk ke log UI/file
public sealed partial class SecretRedactor
{
    private readonly ConcurrentDictionary<string, byte> _registeredSecrets = new(StringComparer.OrdinalIgnoreCase);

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
    }

    public void UnregisterSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        _registeredSecrets.TryRemove(secret.Trim(), out _);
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

        // Redaksi semua secret terdaftar di runtime
        foreach (var secret in _registeredSecrets.Keys)
        {
            if (text.Contains(secret, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Replace(secret, "[REDACTED]", StringComparison.OrdinalIgnoreCase);
            }
        }

        return text;
    }

    [GeneratedRegex(@"(secret=)([^&\s""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex OtpSecretParamRegex();

    [GeneratedRegex(@"(otpauth-migration://[^\s""']*?data=)([^&\s""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex MigrationDataParamRegex();
}
