using System.Text;
using AuthZ.Core.Models;
using AuthZ.Core.Otp;
using Xunit;

namespace AuthZ.Core.Tests;

public sealed class OtpEngineTests
{
    // Vektor uji resmi RFC 4226 Lampiran D (secret ASCII "12345678901234567890")
    [Theory]
    [InlineData(0, "755224")]
    [InlineData(1, "287082")]
    [InlineData(2, "359152")]
    [InlineData(3, "969429")]
    [InlineData(4, "338314")]
    [InlineData(5, "254676")]
    [InlineData(6, "287922")]
    [InlineData(7, "162583")]
    [InlineData(8, "399871")]
    [InlineData(9, "520489")]
    public void ComputeHotp_MatchesRfc4226Vectors(long counter, string expected)
    {
        var secret = Encoding.ASCII.GetBytes("12345678901234567890");
        var actual = OtpEngine.ComputeHotp(secret, counter, digits: 6, algorithm: OtpAlgorithm.Sha1);
        Assert.Equal(expected, actual);
    }

    // Vektor uji resmi RFC 6238 Lampiran B (SHA1, SHA256, SHA512, 8 digit)
    [Theory]
    [InlineData(59L, OtpAlgorithm.Sha1, "94287082")]
    [InlineData(1111111109L, OtpAlgorithm.Sha1, "07081804")]
    [InlineData(1234567890L, OtpAlgorithm.Sha1, "89005924")]
    [InlineData(2000000000L, OtpAlgorithm.Sha1, "69279037")]
    [InlineData(59L, OtpAlgorithm.Sha256, "46119246")]
    [InlineData(1111111109L, OtpAlgorithm.Sha256, "68084774")]
    [InlineData(1234567890L, OtpAlgorithm.Sha256, "91819424")]
    [InlineData(59L, OtpAlgorithm.Sha512, "90693936")]
    [InlineData(1111111109L, OtpAlgorithm.Sha512, "25091201")]
    [InlineData(1234567890L, OtpAlgorithm.Sha512, "93441116")]
    public void ComputeTotp_MatchesRfc6238Vectors(long unixTime, OtpAlgorithm alg, string expected)
    {
        var secret = alg switch
        {
            OtpAlgorithm.Sha1 => Encoding.ASCII.GetBytes("12345678901234567890"),
            OtpAlgorithm.Sha256 => Encoding.ASCII.GetBytes("12345678901234567890123456789012"),
            OtpAlgorithm.Sha512 => Encoding.ASCII.GetBytes("1234567890123456789012345678901234567890123456789012345678901234"),
            _ => throw new ArgumentOutOfRangeException(nameof(alg))
        };

        var utc = DateTimeOffset.FromUnixTimeSeconds(unixTime);
        var actual = OtpEngine.ComputeTotp(secret, utc, period: 30, digits: 8, algorithm: alg);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Base32Codec_RoundTripAndNormalization()
    {
        var raw = Encoding.UTF8.GetBytes("AuthZ-Portable-2FA-Secret!");
        var encoded = Base32Codec.Encode(raw);
        var noisy = $"  {encoded[..4].ToLowerInvariant()}-{encoded[4..]}== ";

        Assert.True(Base32Codec.IsValid(noisy));
        var decoded = Base32Codec.Decode(noisy);
        Assert.Equal(raw, decoded);
    }

    [Fact]
    public void FormatCode_FormatsSixSevenAndEightDigits()
    {
        Assert.Equal("123 456", OtpEngine.FormatCode("123456"));
        Assert.Equal("123 4567", OtpEngine.FormatCode("1234567"));
        Assert.Equal("1234 5678", OtpEngine.FormatCode("12345678"));
        Assert.Equal("*** ***", OtpEngine.MaskCode(6));
        Assert.Equal("*** ****", OtpEngine.MaskCode(7));
        Assert.Equal("**** ****", OtpEngine.MaskCode(8));
    }
}
