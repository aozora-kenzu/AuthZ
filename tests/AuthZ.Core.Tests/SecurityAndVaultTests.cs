using System.Security.Cryptography;
using System.Text;
using AuthZ.Core.Models;
using AuthZ.Core.Qr;
using AuthZ.Core.Security;
using AuthZ.Core.Storage;
using AuthZ.Core.SystemServices;
using Xunit;

namespace AuthZ.Core.Tests;

public sealed class SecurityAndVaultTests : IDisposable
{
    private readonly string _tempDir;

    public SecurityAndVaultTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AuthZ_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch { }
    }

    [Fact]
    public void SecretRedactor_RedactsOtpUrisAndRegisteredSecrets()
    {
        var redactor = new SecretRedactor();
        redactor.RegisterSecret("JBSWY3DPEHPK3PXP");

        var log = "Importing otpauth://totp/Test:a@b.com?secret=ABCDEFGH234567&issuer=Test and raw JBSWY3DPEHPK3PXP";
        var safe = redactor.Redact(log);

        Assert.DoesNotContain("ABCDEFGH234567", safe);
        Assert.DoesNotContain("JBSWY3DPEHPK3PXP", safe);
        Assert.Contains("[REDACTED]", safe);
    }

    [Fact]
    public void VaultCryptoService_EncryptDecryptAndRejectWrongPassphrase()
    {
        var plain = Encoding.UTF8.GetBytes("{\"accounts\":[{\"issuer\":\"AuthZ\"}]}");
        var cipher = VaultCryptoService.EncryptWithPassphrase(plain, "SuperStrongPass!99", iterations: 20_000);

        Assert.True(VaultCryptoService.HasEncryptedHeader(cipher));
        var decrypted = VaultCryptoService.DecryptWithPassphrase(cipher, "SuperStrongPass!99");
        Assert.Equal(plain, decrypted);

        Assert.Throws<CryptographicException>(() =>
            VaultCryptoService.DecryptWithPassphrase(cipher, "WrongPassphrase"));
    }

    [Fact]
    public void VaultStore_DpapiAndMasterPassphraseAndBackupRoundTrip()
    {
        var paths = new PortablePaths(_tempDir);
        var redactor = new SecretRedactor();
        var store = new VaultStore(paths, redactor);

        var vault = new OtpVault();
        vault.Accounts.Add(new OtpAccount
        {
            Issuer = "GitHub",
            AccountName = "aozora@botsec.dev",
            SecretBase32 = "JBSWY3DPEHPK3PXP",
            Group = "DevOps"
        });

        // 1. Mode Windows DPAPI
        store.SaveVault(vault);
        Assert.False(store.IsVaultPassphraseProtected());
        var loadedDpapi = store.LoadVault();
        Assert.Single(loadedDpapi.Accounts);
        Assert.Equal("GitHub", loadedDpapi.Accounts[0].Issuer);

        // 2. Mode Master Passphrase (AES-256-GCM)
        store.SaveVault(vault, "MyVaultPass#2026");
        Assert.True(store.IsVaultPassphraseProtected());
        Assert.Throws<UnauthorizedAccessException>(() => store.LoadVault());
        var loadedMaster = store.LoadVault("MyVaultPass#2026");
        Assert.Single(loadedMaster.Accounts);
        Assert.Equal("JBSWY3DPEHPK3PXP", loadedMaster.Accounts[0].SecretBase32);

        // 3. Portable Encrypted Backup (.authz)
        var backup = store.ExportEncryptedBackup(vault, "BackupSecret123!");
        var restored = store.ImportEncryptedBackup(backup, "BackupSecret123!");
        Assert.Single(restored.Accounts);
        Assert.Equal("DevOps", restored.Accounts[0].Group);
    }

    [Fact]
    public void QrCodeService_GenerateAndDecodeRoundTrip()
    {
        const string payload = "otpauth://totp/AuthZ:demo@botsec.dev?secret=JBSWY3DPEHPK3PXP&issuer=AuthZ";
        var png = QrCodeService.GeneratePngBytes(payload, pixelsPerModule: 8);

        Assert.True(png.Length > 100);
        Assert.True(QrCodeService.TryDecodeFromImageBytes(png, out var decoded, out var err), err);
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void PortableUpdaterService_CompareSemVer()
    {
        Assert.True(PortableUpdaterService.CompareSemVer("1.1.0", "1.0.0") > 0);
        Assert.True(PortableUpdaterService.CompareSemVer("v2.0.0", "1.9.9") > 0);
        Assert.True(PortableUpdaterService.CompareSemVer("1.0.0", "1.0.0-beta.1") > 0);
        Assert.Equal(0, PortableUpdaterService.CompareSemVer("v1.0.0", "1.0.0"));
    }
}
