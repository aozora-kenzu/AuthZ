using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using AuthZ.Core.Icons;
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
    public void SecretRedactor_RedactsSpacedAndDashedBase32Secrets()
    {
        var redactor = new SecretRedactor();
        redactor.RegisterSecret("JBSWY3DPEHPK3PXP");

        var log = "Manual input JBSW Y3DP EHPK 3PXP and dashed jbsw-y3dp-ehpk-3pxp must be masked";
        var safe = redactor.Redact(log);

        Assert.DoesNotContain("JBSW", safe, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("3PXP", safe, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", safe);
    }

    [Fact]
    public void VaultStore_BackupPreservesEmbeddedCustomIcons()
    {
        var sourceDir = Path.Combine(_tempDir, "src_pc");
        var destDir = Path.Combine(_tempDir, "dest_pc");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(destDir);

        var srcPaths = new PortablePaths(sourceDir);
        var srcRedactor = new SecretRedactor();
        var srcStore = new VaultStore(srcPaths, srcRedactor);

        // Buat file PNG custom icon di PC asal
        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.CornflowerBlue); }
        using var pngMs = new MemoryStream();
        bmp.Save(pngMs, ImageFormat.Png);
        var iconBytes = pngMs.ToArray();
        srcPaths.EnsureDirectories();
        File.WriteAllBytes(srcPaths.GetCustomIconPath("acc_icon.png"), iconBytes);

        var vault = new OtpVault();
        vault.Accounts.Add(new OtpAccount
        {
            Id = "acc_icon",
            Issuer = "CustomApp",
            SecretBase32 = "JBSWY3DPEHPK3PXP",
            CustomIconFileName = "acc_icon.png"
        });

        var backupBytes = srcStore.ExportEncryptedBackup(vault, "BackupPass!2026");

        // Restore di PC tujuan yang kosong
        var destPaths = new PortablePaths(destDir);
        var destStore = new VaultStore(destPaths, new SecretRedactor());
        var restored = destStore.ImportEncryptedBackup(backupBytes, "BackupPass!2026");

        Assert.Null(restored.EmbeddedCustomIcons);
        Assert.Single(restored.Accounts);
        Assert.Equal("acc_icon.png", restored.Accounts[0].CustomIconFileName);
        Assert.True(File.Exists(destPaths.GetCustomIconPath("acc_icon.png")));
        Assert.Equal(iconBytes, File.ReadAllBytes(destPaths.GetCustomIconPath("acc_icon.png")));
    }

    [Fact]
    public async Task PortableUpdaterService_Hardening_RequiresSha256AndCleansUpStagedFile()
    {
        var paths = new PortablePaths(_tempDir);
        using var handler = new FakeUpdateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not-a-valid-sha256")
        });
        using var http = new HttpClient(handler);
        var updater = new PortableUpdaterService(http, http, paths);

        // 1. Wajib ada .sha256 (fail-closed)
        var missingSha = new UpdateCheckResult("1.0.0", "1.1.0", true, "https://example.com", "https://example.com/AuthZ.exe", null, "AuthZ.exe", "", "");
        await Assert.ThrowsAsync<InvalidOperationException>(() => updater.DownloadAndVerifyUpdateAsync(missingSha));

        // 2. Format .sha256 tidak valid harus gagal tanpa meninggalkan file staged
        var badSha = new UpdateCheckResult("1.0.0", "../../evil/1.1.0", true, "https://example.com", "https://example.com/AuthZ.exe", "https://example.com/AuthZ.exe.sha256", "AuthZ.exe", "", "");
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.DownloadAndVerifyUpdateAsync(badSha));
        Assert.Empty(Directory.GetFiles(paths.UpdatesDirectory, "*.new"));

        // 3. Sanitasi versi & proteksi dotnet.exe
        var safeToken = PortableUpdaterService.SanitizeVersionToken("../../evil/1.2.3");
        Assert.DoesNotContain("/", safeToken);
        Assert.DoesNotContain("\\", safeToken);
        Assert.DoesNotContain("..", safeToken);

        Assert.False(PortableUpdaterService.IsValidSelfUpdateTarget(@"C:\Program Files\dotnet\dotnet.exe"));
        Assert.False(PortableUpdaterService.IsValidSelfUpdateTarget(@"C:\Portable\AuthZ\AuthZ.dll"));
        Assert.True(PortableUpdaterService.IsValidSelfUpdateTarget(@"C:\Portable\AuthZ\AuthZ.exe"));
    }

    [Fact]
    public void PortableUpdaterService_CompareSemVer()
    {
        Assert.True(PortableUpdaterService.CompareSemVer("1.1.0", "1.0.0") > 0);
        Assert.True(PortableUpdaterService.CompareSemVer("v2.0.0", "1.9.9") > 0);
        Assert.True(PortableUpdaterService.CompareSemVer("1.0.0", "1.0.0-beta.1") > 0);
        Assert.True(PortableUpdaterService.CompareSemVer("1.0.0-alpha.10", "1.0.0-alpha.2") > 0);
        Assert.True(PortableUpdaterService.CompareSemVer("1.0.0-alpha.1", "1.0.0-alpha") > 0);
        Assert.Equal(0, PortableUpdaterService.CompareSemVer("v1.0.0", "1.0.0"));
    }

    private sealed class FakeUpdateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
