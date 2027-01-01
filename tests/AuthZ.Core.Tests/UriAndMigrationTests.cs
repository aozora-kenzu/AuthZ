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

    [Fact]
    public void GoogleMigrationParser_EncodesMultipleBatchesAboveTenAccounts()
    {
        var accounts = Enumerable.Range(1, 23).Select(i => new OtpAccount
        {
            Issuer = $"Service{i}",
            AccountName = $"user{i}@example.com",
            SecretBase32 = "JBSWY3DPEHPK3PXP",
            Type = OtpType.Totp,
            Algorithm = OtpAlgorithm.Sha1,
            Digits = 6
        }).ToList();

        var batches = GoogleMigrationParser.EncodeMigrationBatches(accounts, maxPerBatch: 10);
        Assert.Equal(3, batches.Count);
        Assert.Equal(10, batches[0].Count);
        Assert.Equal(10, batches[1].Count);
        Assert.Equal(3, batches[2].Count);
        Assert.Equal(1, batches[0].FirstAccountNumber);
        Assert.Equal(11, batches[1].FirstAccountNumber);
        Assert.Equal(21, batches[2].FirstAccountNumber);

        var decodedAll = new List<OtpAccount>();
        foreach (var batch in batches)
        {
            Assert.True(GoogleMigrationParser.TryParse(batch.Uri, out var parsed, out var err), err);
            decodedAll.AddRange(parsed);
        }

        Assert.Equal(23, decodedAll.Count);
        Assert.Equal("Service1", decodedAll[0].Issuer);
        Assert.Equal("Service23", decodedAll[22].Issuer);
    }

    [Fact]
    public void OtpAuthUriParser_PickAccentHex_ReturnsValidPaletteColor()
    {
        for (var i = 0; i < 200; i++)
        {
            var hex = OtpAuthUriParser.PickAccentHex($"Issuer-{i}", $"acct-{i}@example.com");
            Assert.StartsWith("#", hex);
            Assert.Equal(7, hex.Length);
        }
    }
}
