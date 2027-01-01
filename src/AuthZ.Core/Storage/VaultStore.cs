using System.Text;
using System.Text.Json;
using AuthZ.Core.Icons;
using AuthZ.Core.Models;
using AuthZ.Core.Security;

namespace AuthZ.Core.Storage;

// Format amplop penyimpanan vault.dat:
// - Mode DPAPI saja: byte[0] = 0x01 ("DPAPI"), diikuti bytes DPAPI(json)
// - Mode Master Passphrase + DPAPI: byte[0] = 0x02 ("PASS+DPAPI"), diikuti bytes AES-256-GCM(json)
public sealed class VaultStore
{
    private const byte ModeDpapiOnly = 0x01;
    private const byte ModePassphraseEncrypted = 0x02;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly Lock _fileLock = new();
    private readonly PortablePaths _paths;
    private readonly SecretRedactor _redactor;

    public VaultStore(PortablePaths paths, SecretRedactor redactor)
    {
        _paths = paths;
        _redactor = redactor;
        _paths.EnsureDirectories();
    }

    public bool VaultExists() => File.Exists(_paths.VaultFilePath);

    public bool IsVaultPassphraseProtected()
    {
        lock (_fileLock)
        {
            if (!File.Exists(_paths.VaultFilePath))
            {
                return false;
            }

            var bytes = File.ReadAllBytes(_paths.VaultFilePath);
            return bytes.Length > 1 && bytes[0] == ModePassphraseEncrypted;
        }
    }

    public OtpVault LoadVault(string? masterPassphrase = null)
    {
        lock (_fileLock)
        {
            if (!File.Exists(_paths.VaultFilePath))
            {
                return new OtpVault();
            }

            var raw = File.ReadAllBytes(_paths.VaultFilePath);
            if (raw.Length <= 1)
            {
                return new OtpVault();
            }

            var mode = raw[0];
            var payload = raw[1..];
            byte[] jsonBytes;

            if (mode == ModeDpapiOnly)
            {
                jsonBytes = DpapiProtector.Unprotect(payload);
            }
            else if (mode == ModePassphraseEncrypted)
            {
                if (string.IsNullOrEmpty(masterPassphrase))
                {
                    throw new UnauthorizedAccessException("Vault is locked with a master passphrase.");
                }
                jsonBytes = VaultCryptoService.DecryptWithPassphrase(payload, masterPassphrase);
            }
            else
            {
                throw new InvalidDataException($"Unknown vault encryption mode: 0x{mode:X2}");
            }

            var vault = JsonSerializer.Deserialize<OtpVault>(jsonBytes, JsonOptions) ?? new OtpVault();
            RegisterVaultSecrets(vault);
            EnsureDefaultGroups(vault);
            return vault;
        }
    }

    public void SaveVault(OtpVault vault, string? masterPassphrase = null)
    {
        lock (_fileLock)
        {
            _paths.EnsureDirectories();
            vault.UpdatedAtUtc = DateTimeOffset.UtcNow;
            EnsureDefaultGroups(vault);
            RegisterVaultSecrets(vault);

            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(vault, JsonOptions);
            byte[] wrapped;

            if (!string.IsNullOrEmpty(masterPassphrase))
            {
                var encrypted = VaultCryptoService.EncryptWithPassphrase(jsonBytes, masterPassphrase);
                wrapped = new byte[1 + encrypted.Length];
                wrapped[0] = ModePassphraseEncrypted;
                Buffer.BlockCopy(encrypted, 0, wrapped, 1, encrypted.Length);
            }
            else
            {
                var dpapi = DpapiProtector.Protect(jsonBytes);
                wrapped = new byte[1 + dpapi.Length];
                wrapped[0] = ModeDpapiOnly;
                Buffer.BlockCopy(dpapi, 0, wrapped, 1, dpapi.Length);
            }

            WriteBytesAtomic(_paths.VaultFilePath, wrapped);
        }
    }

    public byte[] ExportEncryptedBackup(OtpVault vault, string backupPassphrase)
    {
        var exportPayload = new OtpVault
        {
            SchemaVersion = vault.SchemaVersion,
            Accounts = vault.Accounts.Select(a => a.Clone()).ToList(),
            Groups = [.. vault.Groups],
            UpdatedAtUtc = vault.UpdatedAtUtc
        };

        var customIcons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var acc in exportPayload.Accounts)
        {
            if (string.IsNullOrWhiteSpace(acc.CustomIconFileName))
            {
                continue;
            }

            var safeName = Path.GetFileName(acc.CustomIconFileName);
            if (string.IsNullOrWhiteSpace(safeName) || customIcons.ContainsKey(safeName))
            {
                continue;
            }

            var iconPath = _paths.GetCustomIconPath(safeName);
            if (!File.Exists(iconPath))
            {
                continue;
            }

            try
            {
                var bytes = File.ReadAllBytes(iconPath);
                if (bytes.Length is > 0 and <= 2 * 1024 * 1024 && FaviconService.IsValidImagePayload(bytes))
                {
                    customIcons[safeName] = Convert.ToBase64String(bytes);
                }
            }
            catch
            {
                // Lewati file ikon yang tidak dapat dibaca agar backup tetap berjalan
            }
        }

        if (customIcons.Count > 0)
        {
            exportPayload.EmbeddedCustomIcons = customIcons;
        }

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(exportPayload, JsonOptions);
        return VaultCryptoService.EncryptWithPassphrase(jsonBytes, backupPassphrase);
    }

    public OtpVault ImportEncryptedBackup(byte[] backupBytes, string backupPassphrase)
    {
        var jsonBytes = VaultCryptoService.DecryptWithPassphrase(backupBytes, backupPassphrase);
        var vault = JsonSerializer.Deserialize<OtpVault>(jsonBytes, JsonOptions)
            ?? throw new InvalidDataException("Backup file does not contain a valid AuthZ vault.");

        if (vault.EmbeddedCustomIcons is { Count: > 0 })
        {
            _paths.EnsureDirectories();
            foreach (var kvp in vault.EmbeddedCustomIcons)
            {
                var safeName = Path.GetFileName(kvp.Key);
                if (string.IsNullOrWhiteSpace(safeName) || string.IsNullOrWhiteSpace(kvp.Value))
                {
                    continue;
                }

                try
                {
                    var bytes = Convert.FromBase64String(kvp.Value);
                    if (bytes.Length is > 0 and <= 2 * 1024 * 1024 && FaviconService.IsValidImagePayload(bytes))
                    {
                        WriteBytesAtomic(_paths.GetCustomIconPath(safeName), bytes);
                    }
                }
                catch
                {
                    // Abaikan entry ikon rusak agar restore akun tetap sukses
                }
            }

            vault.EmbeddedCustomIcons = null;
        }

        EnsureDefaultGroups(vault);
        return vault;
    }

    public AppSettings LoadSettings()
    {
        lock (_fileLock)
        {
            try
            {
                if (!File.Exists(_paths.SettingsFilePath))
                {
                    return new AppSettings();
                }

                var json = File.ReadAllText(_paths.SettingsFilePath, Encoding.UTF8);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        lock (_fileLock)
        {
            _paths.EnsureDirectories();
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            WriteTextAtomic(_paths.SettingsFilePath, json);
        }
    }

    public WindowStateModel? LoadWindowState()
    {
        lock (_fileLock)
        {
            try
            {
                if (!File.Exists(_paths.WindowStateFilePath))
                {
                    return null;
                }

                var json = File.ReadAllText(_paths.WindowStateFilePath, Encoding.UTF8);
                return JsonSerializer.Deserialize<WindowStateModel>(json, JsonOptions);
            }
            catch
            {
                return null;
            }
        }
    }

    public void SaveWindowState(WindowStateModel state)
    {
        lock (_fileLock)
        {
            _paths.EnsureDirectories();
            var json = JsonSerializer.Serialize(state, JsonOptions);
            WriteTextAtomic(_paths.WindowStateFilePath, json);
        }
    }

    public void AppendLog(LogEntry entry)
    {
        try
        {
            lock (_fileLock)
            {
                _paths.EnsureDirectories();
                var safeMessage = _redactor.Redact(entry.Message);
                var line = $"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{entry.Level,-5}] [{entry.Category}] {safeMessage}{Environment.NewLine}";
                File.AppendAllText(_paths.GetDailyLogPath(entry.Timestamp), line, Encoding.UTF8);
            }
        }
        catch
        {
            // Hindari error pencatatan log mengganggu alur utama aplikasi
        }
    }

    private void RegisterVaultSecrets(OtpVault vault)
    {
        foreach (var account in vault.Accounts)
        {
            _redactor.RegisterSecret(account.SecretBase32);
        }
    }

    private static void EnsureDefaultGroups(OtpVault vault)
    {
        vault.Groups ??= [];
        if (!vault.Groups.Any(g => g.Equals("General", StringComparison.OrdinalIgnoreCase)))
        {
            vault.Groups.Insert(0, "General");
        }

        foreach (var acc in vault.Accounts)
        {
            if (string.IsNullOrWhiteSpace(acc.Group))
            {
                acc.Group = "General";
            }
            else if (!vault.Groups.Any(g => g.Equals(acc.Group, StringComparison.OrdinalIgnoreCase)))
            {
                vault.Groups.Add(acc.Group.Trim());
            }
        }
    }

    private static void WriteBytesAtomic(string path, byte[] data)
    {
        var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tmpPath, data);
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
            }

            throw;
        }
    }

    private static void WriteTextAtomic(string path, string text)
    {
        var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
            }

            throw;
        }
    }
}
