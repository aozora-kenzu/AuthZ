using AuthZ.Core.Models;
using AuthZ.Core.Otp;
using Xunit;

namespace AuthZ.Core.Tests;

public sealed class UriAndMigrationTests
{
    [Fact]
    public void OtpAuthUriParser_ParsesTotpAndHotpRoundTrip()
    {
        const string uri = "otpauth://totp/GitHub:aozora%40botsec.dev?secret=JBSWY3DPEHPK3PXP&issuer=GitHub&algorithm=SHA256&digits=8&period=60";

        Assert.True(OtpAuthUriParser.TryParse(uri, out var parsed, out var err), err);
        Assert.NotNull(parsed);
        Assert.Equal("GitHub", parsed.Issuer);
        Assert.Equal("aozora@botsec.dev", parsed.AccountName);
        Assert.Equal("JBSWY3DPEHPK3PXP", parsed.SecretBase32);
        Assert.Equal(OtpType.Totp, parsed.Type);
        Assert.Equal(OtpAlgorithm.Sha256, parsed.Algorithm);
        Assert.Equal(8, parsed.Digits);
        Assert.Equal(60, parsed.Period);

        var rebuilt = OtpAuthUriParser.BuildUri(parsed);
        Assert.True(OtpAuthUriParser.TryParse(rebuilt, out var roundTripped, out _));
        Assert.NotNull(roundTripped);
        Assert.Equal(parsed.SecretBase32, roundTripped.SecretBase32);
        Assert.Equal(parsed.Issuer, roundTripped.Issuer);
        Assert.Equal(parsed.AccountName, roundTripped.AccountName);
        Assert.Equal(parsed.Algorithm, roundTripped.Algorithm);
        Assert.Equal(parsed.Digits, roundTripped.Digits);
        Assert.Equal(parsed.Period, roundTripped.Period);
    }

    [Fact]
    public void GoogleMigrationParser_EncodesAndDecodesMultipleAccounts()
    {
        var input = new List<OtpAccount>
        {
            new()
            {
                Issuer = "GitHub",
                AccountName = "dev@botsec.dev",
                SecretBase32 = "JBSWY3DPEHPK3PXP",
                Type = OtpType.Totp,
                Algorithm = OtpAlgorithm.Sha1,
                Digits = 6
            },
            new()
            {
                Issuer = "Cloudflare",
                AccountName = "ops@botsec.dev",
                SecretBase32 = "MZXW6YTBOI",
                Type = OtpType.Hotp,
                Algorithm = OtpAlgorithm.Sha256,
                Digits = 8,
                Counter = 42
            }
        };

        var migrationUri = GoogleMigrationParser.EncodeMigrationUri(input);
        Assert.True(GoogleMigrationParser.IsMigrationUri(migrationUri));
        Assert.True(GoogleMigrationParser.TryParse(migrationUri, out var decoded, out var err), err);
        Assert.Equal(2, decoded.Count);

        Assert.Equal("GitHub", decoded[0].Issuer);
        Assert.Equal("dev@botsec.dev", decoded[0].AccountName);
        Assert.Equal("JBSWY3DPEHPK3PXP", decoded[0].SecretBase32);
        Assert.Equal(OtpType.Totp, decoded[0].Type);

        Assert.Equal("Cloudflare", decoded[1].Issuer);
        Assert.Equal("ops@botsec.dev", decoded[1].AccountName);
        Assert.Equal("MZXW6YTBOI", decoded[1].SecretBase32);
        Assert.Equal(OtpType.Hotp, decoded[1].Type);
        Assert.Equal(OtpAlgorithm.Sha256, decoded[1].Algorithm);
        Assert.Equal(8, decoded[1].Digits);
        Assert.Equal(42, decoded[1].Counter);
    }
}
