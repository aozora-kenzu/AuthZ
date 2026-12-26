namespace AuthZ.Core.Storage;

// Menentukan seluruh lokasi file portabel di dalam folder data/ di sebelah AuthZ.exe
public sealed class PortablePaths
{
    public string AppDirectory { get; }
    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string BackupsDirectory { get; }
    public string UpdatesDirectory { get; }
    public string IconsDirectory { get; }
    public string CustomIconsDirectory { get; }

    public string VaultFilePath => Path.Combine(DataDirectory, "vault.dat");
    public string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");
    public string WindowStateFilePath => Path.Combine(DataDirectory, "window-state.json");

    public PortablePaths(string? appDirectoryOverride = null)
    {
        var resolved = !string.IsNullOrWhiteSpace(appDirectoryOverride)
            ? Path.GetFullPath(appDirectoryOverride)
            : ResolveExecutableDirectory();

        AppDirectory = resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        DataDirectory = Path.Combine(AppDirectory, "data");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        BackupsDirectory = Path.Combine(DataDirectory, "backups");
        UpdatesDirectory = Path.Combine(DataDirectory, "updates");
        IconsDirectory = Path.Combine(DataDirectory, "icons");
        CustomIconsDirectory = Path.Combine(IconsDirectory, "custom");
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
        Directory.CreateDirectory(IconsDirectory);
        Directory.CreateDirectory(CustomIconsDirectory);
    }

    public string GetCachedFaviconPath(string normalizedDomain)
    {
        var safe = Path.GetFileName(normalizedDomain.Trim().ToLowerInvariant());
        return Path.Combine(IconsDirectory, $"{safe}.png");
    }

    public string GetCustomIconPath(string fileName)
    {
        var safe = Path.GetFileName(fileName.Trim());
        return Path.Combine(CustomIconsDirectory, safe);
    }

    public string GetDailyLogPath(DateTimeOffset? date = null)
    {
        var d = date ?? DateTimeOffset.Now;
        return Path.Combine(LogsDirectory, $"authz-{d:yyyyMMdd}.log");
    }

    private static string ResolveExecutableDirectory()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var dir = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                return dir;
            }
        }

        return AppContext.BaseDirectory;
    }
}
