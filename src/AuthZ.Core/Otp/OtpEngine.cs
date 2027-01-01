using System.Buffers.Binary;
using System.Security.Cryptography;
using AuthZ.Core.Models;

namespace AuthZ.Core.Otp;

// Mesin pembuat kode OTP standar RFC 4226 (HOTP) dan RFC 6238 (TOTP)
public static class OtpEngine
{
    private static readonly int[] Pow10 =
    [
        1, 10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000, 100_000_000, 1_000_000_000
    ];

    public static string ComputeHotp(
        ReadOnlySpan<byte> secret,
        long counter,
        int digits = 6,
        OtpAlgorithm algorithm = OtpAlgorithm.Sha1)
    {
        if (secret.IsEmpty)
        {
            throw new ArgumentException("Secret key cannot be empty.", nameof(secret));
        }

        if (digits < 6 || digits > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(digits), "OTP digits must be between 6 and 8.");
        }

        Span<byte> counterBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counterBytes, counter);

        var hash = ComputeHmac(secret, counterBytes, algorithm);
        var offset = hash[^1] & 0x0F;
        var binaryCode =
            ((hash[offset] & 0x7F) << 24) |
            ((hash[offset + 1] & 0xFF) << 16) |
            ((hash[offset + 2] & 0xFF) << 8) |
            (hash[offset + 3] & 0xFF);

        var otp = binaryCode % Pow10[digits];
        return otp.ToString().PadLeft(digits, '0');
    }

    public static string ComputeTotp(
        ReadOnlySpan<byte> secret,
        DateTimeOffset utcNow,
        int period = 30,
        int digits = 6,
        OtpAlgorithm algorithm = OtpAlgorithm.Sha1,
        long stepOffset = 0)
    {
        if (period <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(period), "TOTP period must be positive.");
        }

        var unixSeconds = utcNow.ToUnixTimeSeconds();
        var timeStep = Math.DivRem(unixSeconds, period, out _) + stepOffset;
        if (unixSeconds < 0 && unixSeconds % period != 0)
        {
            timeStep -= 1;
        }

        return ComputeHotp(secret, timeStep, digits, algorithm);
    }

    public static string ComputeAccountCode(OtpAccount account, DateTimeOffset utcNow, long totpStepOffset = 0)
    {
        var secret = Base32Codec.Decode(account.SecretBase32);
        return account.Type == OtpType.Hotp
            ? ComputeHotp(secret, account.Counter, ClampDigits(account.Digits), account.Algorithm)
            : ComputeTotp(secret, utcNow, ClampPeriod(account.Period), ClampDigits(account.Digits), account.Algorithm, totpStepOffset);
    }

    public static int GetRemainingSeconds(DateTimeOffset utcNow, int period = 30)
    {
        var safePeriod = ClampPeriod(period);
        var elapsed = (int)(utcNow.ToUnixTimeSeconds() % safePeriod);
        if (elapsed < 0)
        {
            elapsed += safePeriod;
        }
        return safePeriod - elapsed;
    }

    public static double GetRemainingFraction(DateTimeOffset utcNow, int period = 30)
    {
        var safePeriod = ClampPeriod(period);
        var periodMs = safePeriod * 1000.0;
        var unixMs = utcNow.ToUnixTimeMilliseconds();
        var elapsedMs = unixMs % (long)periodMs;
        if (elapsedMs < 0)
        {
            elapsedMs += (long)periodMs;
        }
        return Math.Clamp(1.0 - (elapsedMs / periodMs), 0.0, 1.0);
    }

    public static string FormatCode(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return "--- ---";
        }

        if (code.Length == 6)
        {
            return $"{code[..3]} {code[3..]}";
        }

        if (code.Length == 7)
        {
            return $"{code[..3]} {code[3..]}";
        }

        if (code.Length == 8)
        {
            return $"{code[..4]} {code[4..]}";
        }

        return code;
    }

    public static string MaskCode(int digits = 6) => digits switch
    {
        7 => "*** ****",
        8 => "**** ****",
        _ => "*** ***"
    };

    private static int ClampDigits(int digits) => digits is >= 6 and <= 8 ? digits : 6;

    private static int ClampPeriod(int period) => period is >= 5 and <= 300 ? period : 30;

    private static byte[] ComputeHmac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, OtpAlgorithm algorithm)
    {
        return algorithm switch
        {
            OtpAlgorithm.Sha1 => HMACSHA1.HashData(key, message),
            OtpAlgorithm.Sha256 => HMACSHA256.HashData(key, message),
            OtpAlgorithm.Sha512 => HMACSHA512.HashData(key, message),
            _ => HMACSHA1.HashData(key, message)
        };
    }
}
