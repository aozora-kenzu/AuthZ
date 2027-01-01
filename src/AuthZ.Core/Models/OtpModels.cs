using System.Text.Json.Serialization;

namespace AuthZ.Core.Models;

public enum OtpType
{
    Totp = 0,
    Hotp = 1
}

public enum OtpAlgorithm
{
    Sha1 = 0,
    Sha256 = 1,
    Sha512 = 2
}

public enum AccountSortMode
{
    PinnedThenIssuer = 0,
    IssuerAscending = 1,
    RecentlyUsed = 2,
    RecentlyAdded = 3
}

public sealed class OtpAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Issuer { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string SecretBase32 { get; set; } = string.Empty;
    public OtpType Type { get; set; } = OtpType.Totp;
    public OtpAlgorithm Algorithm { get; set; } = OtpAlgorithm.Sha1;
    public int Digits { get; set; } = 6;
    public int Period { get; set; } = 30;
    public long Counter { get; set; } = 0;
    public string Group { get; set; } = "General";
    public string WebsiteDomain { get; set; } = string.Empty;
    public string CustomIconFileName { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
    public string AccentHex { get; set; } = "#58a6ff";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastCopiedAtUtc { get; set; }

    [JsonIgnore]
    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(Issuer)
            ? Issuer.Trim()
            : (!string.IsNullOrWhiteSpace(AccountName) ? AccountName.Trim() : "Untitled");

    [JsonIgnore]
    public string DisplaySubtitle =>
        !string.IsNullOrWhiteSpace(Issuer) && !string.IsNullOrWhiteSpace(AccountName)
            ? AccountName.Trim()
            : string.Empty;

    public OtpAccount Clone() => new()
    {
        Id = Id,
        Issuer = Issuer,
        AccountName = AccountName,
        SecretBase32 = SecretBase32,
        Type = Type,
        Algorithm = Algorithm,
        Digits = Digits,
        Period = Period,
        Counter = Counter,
        Group = Group,
        WebsiteDomain = WebsiteDomain,
        CustomIconFileName = CustomIconFileName,
        Notes = Notes,
        IsPinned = IsPinned,
        AccentHex = AccentHex,
        CreatedAtUtc = CreatedAtUtc,
        UpdatedAtUtc = UpdatedAtUtc,
        LastCopiedAtUtc = LastCopiedAtUtc
    };
}

public sealed class OtpVault
{
    public int SchemaVersion { get; set; } = 1;
    public List<OtpAccount> Accounts { get; set; } = [];
    public List<string> Groups { get; set; } = ["General", "Work", "Personal", "Finance", "DevOps"];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? EmbeddedCustomIcons { get; set; }
}

public sealed class AppSettings
{
    public bool PrivacyMode { get; set; }
    public int AutoClearClipboardSeconds { get; set; } = 20;
    public int AutoLockMinutes { get; set; } = 5;
    public bool LockOnMinimize { get; set; }
    public bool ShowNextCodePreview { get; set; } = true;
    public bool ForceSmoothAnimations { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool FetchServiceFavicons { get; set; } = true;
    public bool ShowLogsPanel { get; set; }
    public bool CompactCards { get; set; }
    public AccountSortMode SortMode { get; set; } = AccountSortMode.PinnedThenIssuer;
    public bool MasterLockEnabled { get; set; }
}

public sealed class WindowStateModel
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; } = 1120;
    public double Height { get; set; } = 740;
    public bool IsMaximized { get; set; }
}

public sealed record LogEntry(
    DateTimeOffset Timestamp,
    string Level,
    string Category,
    string Message)
{
    public string FormattedLine => $"[{Timestamp:HH:mm:ss}] [{Level,-5}] [{Category}] {Message}";
}

public sealed record UpdateCheckResult(
    string CurrentVersion,
    string LatestVersion,
    bool IsUpdateAvailable,
    string ReleaseUrl,
    string? DownloadUrl,
    string? Sha256Url,
    string? AssetName,
    string ReleaseNotes,
    string StatusMessage);
