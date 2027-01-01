using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AuthZ.App.Services;
using AuthZ.Core.Icons;
using AuthZ.Core.Models;
using AuthZ.Core.Otp;
using AuthZ.Core.Qr;
using AuthZ.Core.Security;
using AuthZ.Core.Storage;
using AuthZ.Core.SystemServices;

namespace AuthZ.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const string AppName = "AuthZ";
    public const string DeveloperName = "Aozora Kenzu";
    public const string OrganizationName = "AKZ Team";
    public const string EmailAddress = "aozora@botsec.dev";
    public const string WebsiteUrl = "https://botsec.dev";
    public const string TelegramHandle = "@AozoraKZ";
    public const string TelegramUrl = "https://t.me/AozoraKZ";
    public const string GitHubUrl = "https://github.com/aozora-kenzu/AuthZ";
    public const string GitHubProfileUrl = "https://github.com/aozora-kenzu";
    public const string DonateUrl = "https://sociabuzz.com/akz_team/tribe";
    public const string LicenseText = "MIT License (Copyright © 2026 Aozora Kenzu / AKZ Team)";
    public const string StackText = ".NET 10 + Avalonia UI 12 + CommunityToolkit.Mvvm";

    private readonly PortablePaths _paths;
    private readonly VaultStore _store;
    private readonly SecretRedactor _redactor;
    private readonly PortableUpdaterService _updater;
    private readonly FaviconService _faviconService;

    private readonly DispatcherTimer _otpTimer;
    private readonly DispatcherTimer _idleTimer;
    private readonly Dictionary<string, Bitmap> _bitmapCache = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _iconLoadCts;
    private CancellationTokenSource? _copyIndicatorCts;
    private Bitmap? _editorPendingPreviewBitmap;

    private OtpVault _vault = new();
    private AppSettings _settings = new();
    private string? _activeMasterPassphrase;
    private string? _lastCopiedSecret;
    private string _lastCopiedLabel = "OTP code";
    private DateTimeOffset _clipboardClearAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastUserActivityUtc = DateTimeOffset.UtcNow;
    private UpdateCheckResult? _latestUpdateResult;
    private byte[]? _currentQrPngBytes;
    private IReadOnlyList<GoogleMigrationBatch>? _qrMigrationBatches;
    private int _qrMigrationBatchIndex;
    private bool _isLoadingSettings;
    private bool _isUpdatingMotionFlags;
    private bool _disposed;

    // Antrean penyimpanan vault latar belakang agar PBKDF2-SHA256 310k iterasi tidak memblokir UI thread
    private readonly object _vaultSaveSync = new();
    private OtpVault? _pendingSaveSnapshot;
    private string? _pendingSavePassphrase;
    private bool _hasPendingSave;
    private CancellationTokenSource? _saveDebounceCts;
    private Task _vaultSaveWorker = Task.CompletedTask;

    // Callback dari View untuk operasi clipboard, file dialog, minimize-before-screen-scan, snip region, dan shutdown
    public Func<string, Task>? SetClipboardTextAsync { get; set; }
    public Func<Task<string?>>? GetClipboardTextAsync { get; set; }
    public Func<Task<string?>>? PickQrImageFileAsync { get; set; }
    public Func<Task<string?>>? PickCustomIconFileAsync { get; set; }
    public Func<string, Task<string?>>? PickSaveQrPngFileAsync { get; set; }
    public Func<string, Task<string?>>? PickSaveBackupFileAsync { get; set; }
    public Func<Task<string?>>? PickOpenBackupFileAsync { get; set; }
    public Func<bool, Task>? SetWindowHiddenForScanAsync { get; set; }
    public Func<CapturedScreen, string, Task<System.Drawing.Rectangle?>>? SelectScreenQrRegionAsync { get; set; }
    public Action? RequestAppShutdown { get; set; }

    public string AppVersion { get; }
    public string VersionBadge => $"v{AppVersion}";
    public string AppFolderPath => _previewDisplayAppPath ?? _paths.AppDirectory;
    public string DataFolderPath => _previewDisplayDataPath ?? _paths.DataDirectory;

    private string? _previewDisplayAppPath;
    private string? _previewDisplayDataPath;

    public ObservableCollection<OtpAccountItemViewModel> FilteredAccounts { get; } = [];
    public ObservableCollection<GroupFilterItem> GroupFilters { get; } = [];
    public ObservableCollection<ToastNotification> Toasts { get; } = [];
    public ObservableCollection<LogEntry> LogEntries { get; } = [];

    public IReadOnlyList<string> SortOptions { get; } =
    [
        "Pinned & Issuer",
        "Issuer (A-Z)",
        "Recently Used",
        "Recently Added"
    ];

    public IReadOnlyList<string> AutoClearOptions { get; } =
    [
        "Disabled",
        "10 seconds",
        "20 seconds",
        "30 seconds",
        "60 seconds"
    ];

    public IReadOnlyList<string> AutoLockOptions { get; } =
    [
        "Disabled",
        "1 minute",
        "5 minutes",
        "15 minutes",
        "30 minutes"
    ];

    public IReadOnlyList<AccentOption> AccentOptions { get; } =
    [
        new() { Name = "Blue", Hex = "#58a6ff" },
        new() { Name = "Green", Hex = "#3fb950" },
        new() { Name = "Purple", Hex = "#bc8cff" },
        new() { Name = "Yellow", Hex = "#e3b341" },
        new() { Name = "Orange", Hex = "#d29922" },
        new() { Name = "Red", Hex = "#f85149" }
    ];

    [ObservableProperty] private int _activeTabIndex; // 0 = Vault, 1 = Import/Export, 2 = Settings
    [ObservableProperty] private bool _isSidebarVisible = true;
    [ObservableProperty] private bool _isLogsPanelVisible;
    [ObservableProperty] private bool _isWindowMaximized;
    [ObservableProperty] private double _cardWidth = 372;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedGroupKey = "__ALL__";
    [ObservableProperty] private int _selectedSortIndex;
    [ObservableProperty] private bool _privacyMode;
    [ObservableProperty] private bool _showNextCodePreview = true;
    [ObservableProperty] private bool _compactCards;
    [ObservableProperty] private bool _forceSmoothAnimations = true;
    [ObservableProperty] private bool _reducedMotion;
    [ObservableProperty] private bool _checkUpdatesOnStartup = true;
    [ObservableProperty] private bool _fetchServiceFavicons = true;
    [ObservableProperty] private bool _isRefreshingFavicons;
    [ObservableProperty] private string _faviconCacheSummary = "0 cached favicons";
    [ObservableProperty] private bool _lockOnMinimize;
    [ObservableProperty] private int _autoClearClipboardIndex = 2;
    [ObservableProperty] private int _autoLockIndex = 2;

    // Status Vault & Lock Screen
    [ObservableProperty] private bool _isVaultLocked;
    [ObservableProperty] private bool _isMasterLockEnabled;
    [ObservableProperty] private bool _isUpdatingMasterLock;
    [ObservableProperty] private string _unlockPassphrase = string.Empty;
    [ObservableProperty] private string _unlockError = string.Empty;
    [ObservableProperty] private string _clipboardStatusText = string.Empty;
    [ObservableProperty] private bool _hasClipboardCountdown;

    // Master Passphrase Settings Form
    [ObservableProperty] private string _currentMasterPassInput = string.Empty;
    [ObservableProperty] private string _newMasterPassInput = string.Empty;
    [ObservableProperty] private string _confirmMasterPassInput = string.Empty;

    // Import / Export Form
    [ObservableProperty] private string _importUriInput = string.Empty;
    [ObservableProperty] private string _backupPassphrase = string.Empty;
    [ObservableProperty] private string _restorePassphrase = string.Empty;
    [ObservableProperty] private bool _restoreMergeMode = true;

    // Modals
    [ObservableProperty] private bool _isAccountEditorOpen;
    [ObservableProperty] private AccountEditorState _editor = new();
    [ObservableProperty] private bool _isQrModalOpen;
    [ObservableProperty] private string _qrModalTitle = string.Empty;
    [ObservableProperty] private string _qrModalSubtitle = string.Empty;
    [ObservableProperty] private string _qrModalPayloadUri = string.Empty;
    [ObservableProperty] private Bitmap? _qrModalBitmap;
    [ObservableProperty] private bool _hasMultipleQrBatches;
    [ObservableProperty] private string _qrBatchPageText = string.Empty;
    [ObservableProperty] private bool _canGoPreviousQrBatch;
    [ObservableProperty] private bool _canGoNextQrBatch;
    [ObservableProperty] private bool _isDeleteConfirmOpen;
    [ObservableProperty] private OtpAccountItemViewModel? _pendingDeleteAccount;
    [ObservableProperty] private bool _isAboutModalOpen;

    // Update State
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _hasUpdateDownloadAsset;
    [ObservableProperty] private double _updateDownloadProgress;
    [ObservableProperty] private string _updateStatusText = "Not checked yet.";
    [ObservableProperty] private string _latestVersionText = string.Empty;

    public bool IsVaultTabActive => ActiveTabIndex == 0;
    public bool IsImportTabActive => ActiveTabIndex == 1;
    public bool IsSettingsTabActive => ActiveTabIndex == 2;
    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool HasAnyModalOpen => IsAccountEditorOpen || IsQrModalOpen || IsDeleteConfirmOpen || IsAboutModalOpen;
    public bool CanUseWorkspaceControls => !IsVaultLocked && !HasAnyModalOpen;
    public bool CanCheckForUpdates => !IsCheckingUpdate && !IsDownloadingUpdate;
    public bool CanInstallUpdate => IsUpdateAvailable && HasUpdateDownloadAsset && !IsDownloadingUpdate;
    public bool ShowOpenReleaseFallbackButton => IsUpdateAvailable && !HasUpdateDownloadAsset;
    public string LatestReleaseUrl => _latestUpdateResult?.ReleaseUrl ?? PortableUpdaterService.ReleasesPageUrl;
    public bool HasNoFilteredAccounts => FilteredAccounts.Count == 0;
    public int TotalAccountCount => _vault.Accounts.Count;
    public string VaultProtectionLabel => IsMasterLockEnabled ? "AES-256-GCM Master Lock" : "Windows DPAPI (CurrentUser)";
    public string EmptyStateTitle => _vault.Accounts.Count == 0 ? "Your AuthZ Vault is Empty" : "No Matching Accounts";
    public string EmptyStateSubtitle => _vault.Accounts.Count == 0
        ? "Add your first 2FA account manually, scan a QR code from screen/image/clipboard, or import from Google Authenticator."
        : "Try clearing your search filter or switching to All Accounts in the sidebar.";

    private readonly List<OtpAccountItemViewModel> _allAccountVms = [];

    public MainWindowViewModel(
        PortablePaths paths,
        VaultStore store,
        SecretRedactor redactor,
        PortableUpdaterService updater,
        FaviconService faviconService)
    {
        _paths = paths;
        _store = store;
        _redactor = redactor;
        _updater = updater;
        _faviconService = faviconService;

        var rawVer = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
            ?? "1.0.1";
        AppVersion = PortableUpdaterService.NormalizeSemVer(rawVer);
        LatestVersionText = $"v{AppVersion}";

        LoadSettingsFromDisk();
        AppAnimationPolicy.Apply(ForceSmoothAnimations, ReducedMotion);

        _otpTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(AppAnimationPolicy.ShouldAnimate() ? 100 : 1000)
        };
        _otpTimer.Tick += OnOtpTimerTick;
        _otpTimer.Start();

        _idleTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _idleTimer.Tick += OnIdleTimerTick;
        _idleTimer.Start();

        AppAnimationPolicy.PolicyChanged += OnAnimationPolicyChanged;
        AttachEditorHandlers(Editor);
        UpdateSelectedAccentOption(Editor.AccentHex);

        InitializeVaultOnStartup();

        if (CheckUpdatesOnStartup)
        {
            RunBackgroundSafe(() => CheckForUpdatesInternalAsync(silentIfUpToDate: true), "Updater");
        }
    }

    private void RunBackgroundSafe(Func<Task> action, string category)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    AddLog("ERROR", category, $"Background task error: {ex.Message}");
                }
            }
        });
    }

    public void RecordUserActivity()
    {
        _lastUserActivityUtc = DateTimeOffset.UtcNow;
    }

    public void HandleWindowMinimized()
    {
        if (LockOnMinimize && IsMasterLockEnabled && !IsVaultLocked)
        {
            LockVault();
        }
    }

    public void NotifySecondInstanceAttempt()
    {
        ShowToast("AuthZ Already Running", "Focused the active portable instance.", ToastLevel.Info);
        AddLog("INFO", "App", "Second instance launch intercepted; activated existing window.");
    }

    public void LoadDemoAccountsInMemoryForPreview()
    {
        // Gunakan path portabel netral pada screenshot dokumentasi agar tidak mengekspos path/username lokal
        _previewDisplayAppPath = @"C:\Portable\AuthZ";
        _previewDisplayDataPath = @"C:\Portable\AuthZ\data";
        OnPropertyChanged(nameof(AppFolderPath));
        OnPropertyChanged(nameof(DataFolderPath));

        _vault = new OtpVault
        {
            Accounts =
            [
                new OtpAccount { Issuer = "GitHub", AccountName = "aozora@botsec.dev", SecretBase32 = "JBSWY3DPEHPK3PXP", Type = OtpType.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Period = 30, Group = "DevOps", IsPinned = true, AccentHex = "#58a6ff", Notes = "Primary org 2FA" },
                new OtpAccount { Issuer = "Cloudflare", AccountName = "ops@botsec.dev", SecretBase32 = "MZXW6YTBOI5W433N", Type = OtpType.Totp, Algorithm = OtpAlgorithm.Sha256, Digits = 6, Period = 30, Group = "DevOps", IsPinned = true, AccentHex = "#d29922", Notes = "DNS & Zero Trust" },
                new OtpAccount { Issuer = "AWS Root", AccountName = "infra@akz.team", SecretBase32 = "KRSXG5CTMVRXEZLU", Type = OtpType.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Period = 30, Group = "Work", AccentHex = "#e3b341", Notes = "Production console" },
                new OtpAccount { Issuer = "Proton Mail", AccountName = "aozora@proton.me", SecretBase32 = "ONXW2ZJAMRQXIYJ2", Type = OtpType.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Period = 30, Group = "Personal", AccentHex = "#bc8cff" },
                new OtpAccount { Issuer = "Stripe", AccountName = "billing@botsec.dev", SecretBase32 = "NB2HI4DTHIXS653X", Type = OtpType.Totp, Algorithm = OtpAlgorithm.Sha512, Digits = 8, Period = 30, Group = "Finance", AccentHex = "#3fb950", Notes = "8-digit SHA-512" },
                new OtpAccount { Issuer = "Hardware Token", AccountName = "yubikey-slot2", SecretBase32 = "GEZDGNBVGY3TQOJQ", Type = OtpType.Hotp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Counter = 7, Group = "Work", AccentHex = "#f85149", Notes = "Counter-based HOTP" }
            ]
        };
        RebuildAccountViewModels();
        AddLog("INFO", "Vault", "Loaded 6 demo accounts in memory for preview.");
        AddLog("INFO", "Security", "DPAPI (CurrentUser) & SecretRedactor active.");
    }

    public WindowStateModel? LoadWindowState() => _store.LoadWindowState();
    public void SaveWindowState(WindowStateModel state) => _store.SaveWindowState(state);

    private void InitializeVaultOnStartup()
    {
        IsMasterLockEnabled = _store.IsVaultPassphraseProtected();
        if (IsMasterLockEnabled)
        {
            IsVaultLocked = true;
            AddLog("INFO", "Vault", "Encrypted vault detected. Waiting for master passphrase.");
            return;
        }

        try
        {
            _vault = _store.LoadVault();
            RebuildAccountViewModels();
            AddLog("INFO", "Vault", $"Loaded {_vault.Accounts.Count} account(s) from portable vault.");
        }
        catch (Exception ex)
        {
            _vault = new OtpVault();
            RebuildAccountViewModels();
            AddLog("ERROR", "Vault", $"Failed to load vault: {ex.Message}");
            ShowToast("Vault Load Warning", "Could not decrypt existing vault. Check logs for details.", ToastLevel.Error);
        }
    }

    private void LoadSettingsFromDisk()
    {
        _isLoadingSettings = true;
        try
        {
            _settings = _store.LoadSettings();
            PrivacyMode = _settings.PrivacyMode;
            ShowNextCodePreview = _settings.ShowNextCodePreview;
            CompactCards = _settings.CompactCards;
            ReducedMotion = _settings.ReducedMotion;
            ForceSmoothAnimations = !_settings.ReducedMotion && _settings.ForceSmoothAnimations;
            CheckUpdatesOnStartup = _settings.CheckUpdatesOnStartup;
            FetchServiceFavicons = _settings.FetchServiceFavicons;
            IsLogsPanelVisible = _settings.ShowLogsPanel;
            LockOnMinimize = _settings.LockOnMinimize;
            SelectedSortIndex = (int)_settings.SortMode;
            AutoClearClipboardIndex = _settings.AutoClearClipboardSeconds switch
            {
                <= 0 => 0,
                <= 10 => 1,
                <= 20 => 2,
                <= 30 => 3,
                _ => 4
            };
            AutoLockIndex = _settings.AutoLockMinutes switch
            {
                <= 0 => 0,
                <= 1 => 1,
                <= 5 => 2,
                <= 15 => 3,
                _ => 4
            };
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private void PersistSettings()
    {
        if (_isLoadingSettings)
        {
            return;
        }
        _settings.PrivacyMode = PrivacyMode;
        _settings.ShowNextCodePreview = ShowNextCodePreview;
        _settings.CompactCards = CompactCards;
        _settings.ForceSmoothAnimations = ForceSmoothAnimations;
        _settings.ReducedMotion = ReducedMotion;
        _settings.CheckUpdatesOnStartup = CheckUpdatesOnStartup;
        _settings.FetchServiceFavicons = FetchServiceFavicons;
        _settings.ShowLogsPanel = IsLogsPanelVisible;
        _settings.LockOnMinimize = LockOnMinimize;
        _settings.SortMode = (AccountSortMode)Math.Clamp(SelectedSortIndex, 0, 3);
        _settings.AutoClearClipboardSeconds = AutoClearClipboardIndex switch
        {
            0 => 0,
            1 => 10,
            2 => 20,
            3 => 30,
            _ => 60
        };
        _settings.AutoLockMinutes = AutoLockIndex switch
        {
            0 => 0,
            1 => 1,
            2 => 5,
            3 => 15,
            _ => 30
        };
        _settings.MasterLockEnabled = IsMasterLockEnabled;
        _store.SaveSettings(_settings);
    }

    private OtpVault CreateVaultSnapshot()
    {
        return new OtpVault
        {
            SchemaVersion = _vault.SchemaVersion,
            Accounts = _vault.Accounts.Select(a => a.Clone()).ToList(),
            Groups = [.. _vault.Groups],
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private void QueueVaultSave(int debounceMs = 0)
    {
        if (IsVaultLocked || _disposed)
        {
            return;
        }

        var snapshot = CreateVaultSnapshot();
        var passphrase = IsMasterLockEnabled ? _activeMasterPassphrase : null;

        CancellationTokenSource? delayCts = null;
        lock (_vaultSaveSync)
        {
            _pendingSaveSnapshot = snapshot;
            _pendingSavePassphrase = passphrase;
            _hasPendingSave = true;

            _saveDebounceCts?.Cancel();
            _saveDebounceCts?.Dispose();
            _saveDebounceCts = null;

            if (debounceMs <= 0)
            {
                ScheduleVaultSaveWorkerLocked();
            }
            else
            {
                delayCts = new CancellationTokenSource();
                _saveDebounceCts = delayCts;
            }
        }

        if (delayCts is not null)
        {
            var token = delayCts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(debounceMs, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    lock (_vaultSaveSync)
                    {
                        if (_hasPendingSave)
                        {
                            ScheduleVaultSaveWorkerLocked();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
            });
        }
    }

    private void ScheduleVaultSaveWorkerLocked()
    {
        _vaultSaveWorker = _vaultSaveWorker.ContinueWith(
            _ => FlushVaultSaveQueueOnBackgroundThread(),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    private void FlushVaultSaveQueueOnBackgroundThread()
    {
        while (true)
        {
            OtpVault? snapshot;
            string? passphrase;

            lock (_vaultSaveSync)
            {
                if (!_hasPendingSave || _pendingSaveSnapshot is null)
                {
                    return;
                }

                snapshot = _pendingSaveSnapshot;
                passphrase = _pendingSavePassphrase;
                _pendingSaveSnapshot = null;
                _pendingSavePassphrase = null;
                _hasPendingSave = false;
            }

            try
            {
                _store.SaveVault(snapshot, passphrase);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    AddLog("ERROR", "Vault", $"Failed to save vault: {ex.Message}");
                    ShowToast("Vault Save Error", ex.Message, ToastLevel.Error);
                }
            }
        }
    }

    public void FlushPendingVaultSaveSync()
    {
        Task workerToWait;
        lock (_vaultSaveSync)
        {
            _saveDebounceCts?.Cancel();
            _saveDebounceCts?.Dispose();
            _saveDebounceCts = null;

            if (_hasPendingSave)
            {
                ScheduleVaultSaveWorkerLocked();
            }

            workerToWait = _vaultSaveWorker;
        }

        try
        {
            workerToWait.Wait(TimeSpan.FromSeconds(5));
        }
        catch
        {
            // Hindari crash saat shutdown/lock bila worker sudah mencatat error
        }
    }

    private void OnAnimationPolicyChanged()
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                _otpTimer.Interval = TimeSpan.FromMilliseconds(AppAnimationPolicy.ShouldAnimate() ? 100 : 1000);
            }
        });
    }

    private void OnOtpTimerTick(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.UtcNow;

        if (!IsVaultLocked)
        {
            foreach (var item in _allAccountVms)
            {
                item.RefreshCode(now);
            }

            if (IsAccountEditorOpen)
            {
                Editor.UpdatePreview();
            }
        }

        // Countdown auto-clear clipboard
        if (_lastCopiedSecret is not null && _clipboardClearAtUtc > DateTimeOffset.MinValue)
        {
            var remain = _clipboardClearAtUtc - now;
            if (remain <= TimeSpan.Zero)
            {
                _ = ClearClipboardIfMatchesAsync();
            }
            else
            {
                var secs = (int)Math.Ceiling(remain.TotalSeconds);
                ClipboardStatusText = $"Clears {secs}s";
                HasClipboardCountdown = true;
            }
        }
    }

    private void OnIdleTimerTick(object? sender, EventArgs e)
    {
        if (IsVaultLocked || !IsMasterLockEnabled)
        {
            return;
        }

        var minutes = _settings.AutoLockMinutes;
        if (minutes <= 0)
        {
            return;
        }

        if (DateTimeOffset.UtcNow - _lastUserActivityUtc >= TimeSpan.FromMinutes(minutes))
        {
            LockVault();
            AddLog("INFO", "Security", $"Vault auto-locked after {minutes} minute(s) of inactivity.");
        }
    }

    private void ScheduleClipboardAutoClear(string copiedSecret, string label)
    {
        var clearSeconds = _settings.AutoClearClipboardSeconds;
        if (clearSeconds <= 0)
        {
            return;
        }

        _lastCopiedSecret = copiedSecret;
        _lastCopiedLabel = label;
        _clipboardClearAtUtc = DateTimeOffset.UtcNow.AddSeconds(clearSeconds);
        ClipboardStatusText = $"Clears {clearSeconds}s";
        HasClipboardCountdown = true;
    }

    private async Task ClearClipboardIfMatchesAsync()
    {
        var expected = _lastCopiedSecret;
        var label = _lastCopiedLabel;
        _lastCopiedSecret = null;
        _clipboardClearAtUtc = DateTimeOffset.MinValue;
        ClipboardStatusText = string.Empty;
        HasClipboardCountdown = false;

        if (expected is null || SetClipboardTextAsync is null)
        {
            return;
        }

        try
        {
            string? current = null;
            if (GetClipboardTextAsync is not null)
            {
                current = await GetClipboardTextAsync();
            }

            if (current is null || string.Equals(current.Trim(), expected.Trim(), StringComparison.Ordinal))
            {
                await SetClipboardTextAsync(string.Empty);
                AddLog("INFO", "Security", $"Auto-cleared copied {label} from clipboard.");
            }
        }
        catch
        {
            // Abaikan bila clipboard sedang dikunci proses lain
        }
    }

    partial void OnActiveTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsVaultTabActive));
        OnPropertyChanged(nameof(IsImportTabActive));
        OnPropertyChanged(nameof(IsSettingsTabActive));
    }

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        ApplyFiltersAndSort();
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    partial void OnIsVaultLockedChanged(bool value) => OnPropertyChanged(nameof(CanUseWorkspaceControls));

    partial void OnIsAccountEditorOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(HasAnyModalOpen));
        OnPropertyChanged(nameof(CanUseWorkspaceControls));
    }

    partial void OnIsQrModalOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(HasAnyModalOpen));
        OnPropertyChanged(nameof(CanUseWorkspaceControls));
    }

    partial void OnIsDeleteConfirmOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(HasAnyModalOpen));
        OnPropertyChanged(nameof(CanUseWorkspaceControls));
    }

    partial void OnIsAboutModalOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(HasAnyModalOpen));
        OnPropertyChanged(nameof(CanUseWorkspaceControls));
    }

    partial void OnIsCheckingUpdateChanged(bool value) => OnPropertyChanged(nameof(CanCheckForUpdates));

    partial void OnIsDownloadingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanCheckForUpdates));
        OnPropertyChanged(nameof(CanInstallUpdate));
    }

    partial void OnIsUpdateAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstallUpdate));
        OnPropertyChanged(nameof(ShowOpenReleaseFallbackButton));
    }

    partial void OnHasUpdateDownloadAssetChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstallUpdate));
        OnPropertyChanged(nameof(ShowOpenReleaseFallbackButton));
    }

    partial void OnEditorChanged(AccountEditorState? oldValue, AccountEditorState newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnEditorPropertyChanged;
        }

        AttachEditorHandlers(newValue);
        UpdateSelectedAccentOption(newValue.AccentHex);
    }

    private void AttachEditorHandlers(AccountEditorState editor)
    {
        editor.PropertyChanged -= OnEditorPropertyChanged;
        editor.PropertyChanged += OnEditorPropertyChanged;
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AccountEditorState.Issuer) or nameof(AccountEditorState.WebsiteDomain))
        {
            if (!Editor.HasCustomIcon)
            {
                Editor.PreviewIconBitmap = ResolveCachedEditorFavicon();
            }
        }
        else if (e.PropertyName == nameof(AccountEditorState.AccentHex))
        {
            UpdateSelectedAccentOption(Editor.AccentHex);
        }
    }

    private void UpdateSelectedAccentOption(string? hex)
    {
        foreach (var opt in AccentOptions)
        {
            opt.IsSelected = string.Equals(opt.Hex, hex, StringComparison.OrdinalIgnoreCase);
        }
    }

    partial void OnSelectedSortIndexChanged(int value)
    {
        PersistSettings();
        ApplyFiltersAndSort();
    }

    partial void OnPrivacyModeChanged(bool value)
    {
        foreach (var item in _allAccountVms)
        {
            item.IsTemporarilyRevealed = false;
            item.UpdateDisplayFlags(value, ShowNextCodePreview);
        }
        PersistSettings();
    }

    partial void OnShowNextCodePreviewChanged(bool value)
    {
        foreach (var item in _allAccountVms)
        {
            item.UpdateDisplayFlags(PrivacyMode, value);
        }
        PersistSettings();
    }

    partial void OnCompactCardsChanged(bool value) => PersistSettings();
    partial void OnCheckUpdatesOnStartupChanged(bool value) => PersistSettings();

    partial void OnFetchServiceFaviconsChanged(bool value)
    {
        PersistSettings();
        if (!_isLoadingSettings && !IsVaultLocked)
        {
            RunBackgroundSafe(() => LoadIconsForAccountsAsync(forceRefresh: false), "Icons");
        }
    }

    partial void OnIsLogsPanelVisibleChanged(bool value) => PersistSettings();
    partial void OnLockOnMinimizeChanged(bool value) => PersistSettings();
    partial void OnAutoClearClipboardIndexChanged(int value) => PersistSettings();
    partial void OnAutoLockIndexChanged(int value) => PersistSettings();

    partial void OnForceSmoothAnimationsChanged(bool value)
    {
        if (_isUpdatingMotionFlags)
        {
            return;
        }

        _isUpdatingMotionFlags = true;
        try
        {
            if (value && ReducedMotion)
            {
                ReducedMotion = false;
            }
            AppAnimationPolicy.Apply(ForceSmoothAnimations, ReducedMotion);
            PersistSettings();
        }
        finally
        {
            _isUpdatingMotionFlags = false;
        }
    }

    partial void OnReducedMotionChanged(bool value)
    {
        if (_isUpdatingMotionFlags)
        {
            return;
        }

        _isUpdatingMotionFlags = true;
        try
        {
            if (value && ForceSmoothAnimations)
            {
                ForceSmoothAnimations = false;
            }
            AppAnimationPolicy.Apply(ForceSmoothAnimations, ReducedMotion);
            PersistSettings();
        }
        finally
        {
            _isUpdatingMotionFlags = false;
        }
    }

    partial void OnIsMasterLockEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(VaultProtectionLabel));
    }

    private void RebuildAccountViewModels()
    {
        _allAccountVms.Clear();
        foreach (var acc in _vault.Accounts)
        {
            _redactor.RegisterSecret(acc.SecretBase32);
            _allAccountVms.Add(new OtpAccountItemViewModel(acc, PrivacyMode, ShowNextCodePreview));
        }

        RebuildGroupFilters();
        ApplyFiltersAndSort();
        UpdateFaviconCacheSummary();
        OnPropertyChanged(nameof(TotalAccountCount));
        RunBackgroundSafe(() => LoadIconsForAccountsAsync(forceRefresh: false), "Icons");
    }

    private void RebuildGroupFilters()
    {
        GroupFilters.Clear();

        GroupFilters.Add(new GroupFilterItem
        {
            Key = "__ALL__",
            DisplayName = "All Accounts",
            IconName = "shield-key",
            IconColorHex = "#58a6ff",
            Count = _vault.Accounts.Count,
            IsSelected = SelectedGroupKey == "__ALL__"
        });

        GroupFilters.Add(new GroupFilterItem
        {
            Key = "__PINNED__",
            DisplayName = "Pinned",
            IconName = "star",
            IconColorHex = "#e3b341",
            Count = _vault.Accounts.Count(a => a.IsPinned),
            IsSelected = SelectedGroupKey == "__PINNED__"
        });

        var groups = _vault.Groups
            .Concat(_vault.Accounts.Select(a => string.IsNullOrWhiteSpace(a.Group) ? "General" : a.Group.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Equals("General", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(g => g, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var count = _vault.Accounts.Count(a =>
                string.Equals(string.IsNullOrWhiteSpace(a.Group) ? "General" : a.Group, group, StringComparison.OrdinalIgnoreCase));

            GroupFilters.Add(new GroupFilterItem
            {
                Key = group,
                DisplayName = group,
                IconName = "folder-01",
                IconColorHex = count > 0 ? "#3fb950" : "#8b949e",
                Count = count,
                IsSelected = string.Equals(SelectedGroupKey, group, StringComparison.OrdinalIgnoreCase)
            });
        }

        // Pastikan SelectedGroupKey selalu valid; bila grup sebelumnya sudah hilang, kembali ke All Accounts
        if (!GroupFilters.Any(g => g.IsSelected))
        {
            SelectedGroupKey = "__ALL__";
            if (GroupFilters.Count > 0)
            {
                GroupFilters[0].IsSelected = true;
            }
        }
    }

    private void ApplyFiltersAndSort()
    {
        IEnumerable<OtpAccountItemViewModel> query = _allAccountVms;

        if (SelectedGroupKey == "__PINNED__")
        {
            query = query.Where(a => a.IsPinned);
        }
        else if (SelectedGroupKey != "__ALL__")
        {
            query = query.Where(a => string.Equals(a.Group, SelectedGroupKey, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var term = SearchQuery.Trim();
            query = query.Where(a =>
                a.Issuer.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                a.Subtitle.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                a.Group.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                a.WebsiteDomain.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                a.Notes.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        query = (AccountSortMode)Math.Clamp(SelectedSortIndex, 0, 3) switch
        {
            AccountSortMode.IssuerAscending => query
                .OrderBy(a => a.Issuer, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Subtitle, StringComparer.OrdinalIgnoreCase),
            AccountSortMode.RecentlyUsed => query
                .OrderByDescending(a => a.Model.LastCopiedAtUtc ?? DateTimeOffset.MinValue)
                .ThenBy(a => a.Issuer, StringComparer.OrdinalIgnoreCase),
            AccountSortMode.RecentlyAdded => query
                .OrderByDescending(a => a.Model.CreatedAtUtc),
            _ => query
                .OrderByDescending(a => a.IsPinned)
                .ThenBy(a => a.Issuer, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Subtitle, StringComparer.OrdinalIgnoreCase)
        };

        FilteredAccounts.Clear();
        foreach (var item in query)
        {
            FilteredAccounts.Add(item);
        }

        OnPropertyChanged(nameof(HasNoFilteredAccounts));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateSubtitle));
    }

    // --- Navigation Commands ---

    [RelayCommand]
    private void SelectTab(string indexStr)
    {
        if (int.TryParse(indexStr, out var idx))
        {
            ActiveTabIndex = Math.Clamp(idx, 0, 2);
        }
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarVisible = !IsSidebarVisible;

    [RelayCommand]
    private void ToggleLogsPanel() => IsLogsPanelVisible = !IsLogsPanelVisible;

    [RelayCommand]
    private void TogglePrivacyMode()
    {
        PrivacyMode = !PrivacyMode;
        ShowToast(
            PrivacyMode ? "Privacy Mode Enabled" : "Privacy Mode Disabled",
            PrivacyMode ? "OTP codes are masked until clicked or revealed." : "OTP codes are now visible.",
            ToastLevel.Info);
    }

    [RelayCommand]
    private void ToggleCompactCards() => CompactCards = !CompactCards;

    [RelayCommand]
    private void SelectGroup(GroupFilterItem? filter)
    {
        if (filter is null)
        {
            return;
        }

        SelectedGroupKey = filter.Key;
        foreach (var g in GroupFilters)
        {
            g.IsSelected = string.Equals(g.Key, filter.Key, StringComparison.OrdinalIgnoreCase);
        }

        ActiveTabIndex = 0;
        ApplyFiltersAndSort();
    }

    // --- Vault Lock / Unlock ---

    [RelayCommand]
    private void UnlockVault()
    {
        UnlockError = string.Empty;
        if (string.IsNullOrWhiteSpace(UnlockPassphrase))
        {
            UnlockError = "Please enter your master passphrase.";
            return;
        }

        try
        {
            var loaded = _store.LoadVault(UnlockPassphrase);
            _vault = loaded;
            _activeMasterPassphrase = UnlockPassphrase;
            UnlockPassphrase = string.Empty;
            IsVaultLocked = false;
            RecordUserActivity();
            RebuildAccountViewModels();
            AddLog("INFO", "Security", $"Vault unlocked ({_vault.Accounts.Count} account(s)).");
            ShowToast("Vault Unlocked", $"Loaded {_vault.Accounts.Count} authenticator account(s).", ToastLevel.Success);
        }
        catch (Exception)
        {
            UnlockError = "Incorrect master passphrase. Please try again.";
            AddLog("WARN", "Security", "Failed vault unlock attempt.");
        }
    }

    [RelayCommand]
    private void LockVault()
    {
        if (!IsMasterLockEnabled)
        {
            ShowToast("Master Lock Not Configured", "Enable Master Passphrase Lock in Security & Settings first.", ToastLevel.Warning);
            return;
        }

        // Pastikan seluruh penyimpanan tertunda selesai sebelum passphrase dibersihkan dari memori
        FlushPendingVaultSaveSync();

        _activeMasterPassphrase = null;
        _iconLoadCts?.Cancel();
        _vault = new OtpVault();
        _allAccountVms.Clear();
        FilteredAccounts.Clear();
        GroupFilters.Clear();

        // Bersihkan seluruh modal & data sensitif di memori
        CloseAccountEditorModal();
        Editor = new AccountEditorState();
        CloseQrModal();
        PendingDeleteAccount = null;
        IsDeleteConfirmOpen = false;
        IsAboutModalOpen = false;

        ImportUriInput = string.Empty;
        CurrentMasterPassInput = string.Empty;
        NewMasterPassInput = string.Empty;
        ConfirmMasterPassInput = string.Empty;
        BackupPassphrase = string.Empty;
        RestorePassphrase = string.Empty;
        UnlockPassphrase = string.Empty;
        UnlockError = string.Empty;

        OnPropertyChanged(nameof(TotalAccountCount));
        OnPropertyChanged(nameof(HasNoFilteredAccounts));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateSubtitle));

        IsVaultLocked = true;
        AddLog("INFO", "Security", "Vault locked; cleared sensitive secrets from memory.");
    }

    [RelayCommand]
    private async Task ApplyMasterPassphraseAsync()
    {
        if (IsVaultLocked || IsUpdatingMasterLock)
        {
            return;
        }

        if (IsMasterLockEnabled && !string.Equals(CurrentMasterPassInput, _activeMasterPassphrase, StringComparison.Ordinal))
        {
            ShowToast("Invalid Current Passphrase", "Enter your current master passphrase to change it.", ToastLevel.Error);
            return;
        }

        if (string.IsNullOrWhiteSpace(NewMasterPassInput) || NewMasterPassInput.Length < 6)
        {
            ShowToast("Passphrase Too Short", "Use at least 6 characters for the master passphrase.", ToastLevel.Warning);
            return;
        }

        if (!string.Equals(NewMasterPassInput, ConfirmMasterPassInput, StringComparison.Ordinal))
        {
            ShowToast("Passphrase Mismatch", "New passphrase and confirmation do not match.", ToastLevel.Warning);
            return;
        }

        IsUpdatingMasterLock = true;
        try
        {
            FlushPendingVaultSaveSync();
            var newPassphrase = NewMasterPassInput;
            var snapshot = CreateVaultSnapshot();
            await Task.Run(() => _store.SaveVault(snapshot, newPassphrase));

            _activeMasterPassphrase = newPassphrase;
            IsMasterLockEnabled = true;
            PersistSettings();

            CurrentMasterPassInput = string.Empty;
            NewMasterPassInput = string.Empty;
            ConfirmMasterPassInput = string.Empty;

            AddLog("INFO", "Security", "Master passphrase enabled/updated (AES-256-GCM + PBKDF2-SHA256).");
            ShowToast("Master Lock Active", "Vault is now encrypted with your master passphrase.", ToastLevel.Success);
        }
        catch (Exception ex)
        {
            AddLog("ERROR", "Security", $"Failed to enable master lock: {ex.Message}");
            ShowToast("Encryption Error", ex.Message, ToastLevel.Error);
        }
        finally
        {
            IsUpdatingMasterLock = false;
        }
    }

    [RelayCommand]
    private async Task RemoveMasterPassphraseAsync()
    {
        if (!IsMasterLockEnabled || IsVaultLocked || IsUpdatingMasterLock)
        {
            return;
        }

        if (!string.Equals(CurrentMasterPassInput, _activeMasterPassphrase, StringComparison.Ordinal))
        {
            ShowToast("Verification Required", "Enter your current master passphrase to disable Master Lock.", ToastLevel.Warning);
            return;
        }

        IsUpdatingMasterLock = true;
        try
        {
            FlushPendingVaultSaveSync();
            var snapshot = CreateVaultSnapshot();
            await Task.Run(() => _store.SaveVault(snapshot, null));

            _activeMasterPassphrase = null;
            IsMasterLockEnabled = false;
            PersistSettings();
            CurrentMasterPassInput = string.Empty;
            NewMasterPassInput = string.Empty;
            ConfirmMasterPassInput = string.Empty;

            AddLog("INFO", "Security", "Master passphrase disabled; switched back to Windows DPAPI storage.");
            ShowToast("Master Lock Removed", "Vault now uses Windows DPAPI (CurrentUser) protection.", ToastLevel.Info);
        }
        catch (Exception ex)
        {
            AddLog("ERROR", "Security", $"Failed to disable master lock: {ex.Message}");
            ShowToast("Error", ex.Message, ToastLevel.Error);
        }
        finally
        {
            IsUpdatingMasterLock = false;
        }
    }

    // --- Account Actions ---

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CopyCodeAsync(OtpAccountItemViewModel? item)
    {
        if (item is null || string.IsNullOrEmpty(item.RawCode) || SetClipboardTextAsync is null)
        {
            return;
        }

        try
        {
            await SetClipboardTextAsync(item.RawCode);
            item.Model.LastCopiedAtUtc = DateTimeOffset.UtcNow;

            foreach (var other in _allAccountVms)
            {
                if (!ReferenceEquals(other, item) && other.IsCopied)
                {
                    other.IsCopied = false;
                }
            }

            item.IsCopied = true;
            QueueVaultSave(debounceMs: 500);

            if (SelectedSortIndex == (int)AccountSortMode.RecentlyUsed)
            {
                ApplyFiltersAndSort();
            }

            ScheduleClipboardAutoClear(item.RawCode, "OTP code");

            ShowToast("Code Copied", $"{item.Issuer}: copied to clipboard.", ToastLevel.Success);
            AddLog("INFO", "Vault", $"Copied OTP code for '{item.Issuer}'.");

            _copyIndicatorCts?.Cancel();
            _copyIndicatorCts?.Dispose();
            var cts = new CancellationTokenSource();
            _copyIndicatorCts = cts;
            _ = ResetCopiedIndicatorLaterAsync(item, cts.Token);
        }
        catch (Exception ex)
        {
            AddLog("ERROR", "Clipboard", $"Failed to copy code: {ex.Message}");
            ShowToast("Copy Failed", ex.Message, ToastLevel.Error);
        }
    }

    private static async Task ResetCopiedIndicatorLaterAsync(OtpAccountItemViewModel item, CancellationToken ct)
    {
        try
        {
            await Task.Delay(1500, ct);
            if (!ct.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() => item.IsCopied = false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private void ToggleRevealItem(OtpAccountItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsTemporarilyRevealed = !item.IsTemporarilyRevealed;
        item.NotifyRevealChanged();
    }

    [RelayCommand]
    private void IncrementHotp(OtpAccountItemViewModel? item)
    {
        if (item is null || item.Model.Type != OtpType.Hotp)
        {
            return;
        }

        item.Model.Counter += 1;
        item.Model.UpdatedAtUtc = DateTimeOffset.UtcNow;
        item.RefreshCode(DateTimeOffset.UtcNow);
        QueueVaultSave();
        AddLog("INFO", "HOTP", $"Advanced counter for '{item.Issuer}' to #{item.Model.Counter}.");
        ShowToast("HOTP Counter Advanced", $"{item.Issuer} moved to counter #{item.Model.Counter}.", ToastLevel.Info);
    }

    [RelayCommand]
    private void TogglePin(OtpAccountItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.Model.IsPinned = !item.Model.IsPinned;
        item.Model.UpdatedAtUtc = DateTimeOffset.UtcNow;
        QueueVaultSave();
        RebuildGroupFilters();
        ApplyFiltersAndSort();
    }

    // --- Add / Edit / Delete Account Modals ---

    [RelayCommand]
    private void OpenAddAccountModal()
    {
        DisposeEditorPendingPreview();
        Editor = new AccountEditorState
        {
            IsEditMode = false,
            Group = SelectedGroupKey.StartsWith("__", StringComparison.Ordinal) ? "General" : SelectedGroupKey,
            AccentHex = "#58a6ff"
        };
        IsAccountEditorOpen = true;
    }

    [RelayCommand]
    private void OpenEditAccountModal(OtpAccountItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        DisposeEditorPendingPreview();
        var m = item.Model;
        Editor = new AccountEditorState
        {
            IsEditMode = true,
            AccountId = m.Id,
            Issuer = m.Issuer,
            AccountName = m.AccountName,
            SecretBase32 = m.SecretBase32,
            TypeIndex = m.Type == OtpType.Hotp ? 1 : 0,
            AlgorithmIndex = m.Algorithm switch
            {
                OtpAlgorithm.Sha256 => 1,
                OtpAlgorithm.Sha512 => 2,
                _ => 0
            },
            DigitsIndex = AccountEditorState.DigitsToIndex(m.Digits),
            PeriodText = m.Period.ToString(),
            CounterText = m.Counter.ToString(),
            Group = string.IsNullOrWhiteSpace(m.Group) ? "General" : m.Group,
            WebsiteDomain = m.WebsiteDomain,
            CustomIconFileName = m.CustomIconFileName,
            PreviewIconBitmap = item.IconBitmap,
            AccentHex = string.IsNullOrWhiteSpace(m.AccentHex) ? "#58a6ff" : m.AccentHex,
            Notes = m.Notes
        };
        Editor.UpdatePreview();
        IsAccountEditorOpen = true;
    }

    [RelayCommand]
    private void CloseAccountEditorModal()
    {
        IsAccountEditorOpen = false;
        DisposeEditorPendingPreview();
    }

    [RelayCommand]
    private async Task PickCustomIconAsync()
    {
        if (PickCustomIconFileAsync is null)
        {
            return;
        }

        var path = await PickCustomIconFileAsync();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            if (!FaviconService.IsValidImagePayload(bytes))
            {
                Editor.ValidationError = "Selected file is not a supported image format (PNG, JPG, WEBP, BMP, GIF, ICO).";
                return;
            }

            if (!TryCreateAvaloniaBitmap(bytes, out var preview) || preview is null)
            {
                Editor.ValidationError = "Selected file could not be decoded as a valid image.";
                return;
            }

            DisposeEditorPendingPreview();
            _editorPendingPreviewBitmap = preview;
            Editor.PendingCustomIconSourcePath = path;
            Editor.ClearCustomIconRequested = false;
            Editor.PreviewIconBitmap = preview;
            Editor.ValidationError = string.Empty;
        }
        catch (Exception ex)
        {
            Editor.ValidationError = $"Could not load icon image: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ClearCustomIcon()
    {
        DisposeEditorPendingPreview();
        Editor.PendingCustomIconSourcePath = string.Empty;
        Editor.ClearCustomIconRequested = true;
        Editor.PreviewIconBitmap = ResolveCachedEditorFavicon();
    }

    private Bitmap? ResolveCachedEditorFavicon()
    {
        if (!FetchServiceFavicons)
        {
            return null;
        }

        var domain = FaviconService.ResolveDomain(Editor.WebsiteDomain, Editor.Issuer);
        if (domain is null)
        {
            return null;
        }

        var cacheKey = $"domain:{domain}";
        if (_bitmapCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var diskBytes = _faviconService.TryLoadCachedFaviconBytes(domain);
        if (diskBytes is not null && TryCreateAvaloniaBitmap(diskBytes, out var diskBmp) && diskBmp is not null)
        {
            SetCachedBitmap(cacheKey, diskBmp);
            return diskBmp;
        }

        return null;
    }

    private void DisposeEditorPendingPreview()
    {
        if (_editorPendingPreviewBitmap is not null)
        {
            if (ReferenceEquals(Editor.PreviewIconBitmap, _editorPendingPreviewBitmap))
            {
                Editor.PreviewIconBitmap = null;
            }
            _editorPendingPreviewBitmap.Dispose();
            _editorPendingPreviewBitmap = null;
        }
    }

    [RelayCommand]
    private void SelectEditorAccent(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            Editor.AccentHex = hex;
        }
    }

    [RelayCommand]
    private void GenerateRandomSecret()
    {
        var bytes = RandomNumberGenerator.GetBytes(20);
        Editor.SecretBase32 = Base32Codec.Encode(bytes);
        Editor.ValidationError = string.Empty;
    }

    [RelayCommand]
    private void FillEditorFromUri()
    {
        Editor.ValidationError = string.Empty;
        if (OtpAuthUriParser.TryParse(Editor.QuickUriText, out var parsed, out var err) && parsed is not null)
        {
            Editor.Issuer = parsed.Issuer;
            Editor.AccountName = parsed.AccountName;
            Editor.SecretBase32 = parsed.SecretBase32;
            Editor.TypeIndex = parsed.Type == OtpType.Hotp ? 1 : 0;
            Editor.AlgorithmIndex = parsed.Algorithm switch
            {
                OtpAlgorithm.Sha256 => 1,
                OtpAlgorithm.Sha512 => 2,
                _ => 0
            };
            Editor.DigitsIndex = AccountEditorState.DigitsToIndex(parsed.Digits);
            Editor.PeriodText = parsed.Period.ToString();
            Editor.CounterText = parsed.Counter.ToString();
            Editor.AccentHex = parsed.AccentHex;
            Editor.QuickUriText = string.Empty;
            ShowToast("URI Parsed", "Populated account fields from otpauth:// URI.", ToastLevel.Success);
        }
        else
        {
            Editor.ValidationError = err ?? "Invalid otpauth:// URI.";
        }
    }

    [RelayCommand]
    private void SaveAccountEditor()
    {
        Editor.ValidationError = string.Empty;

        var issuer = Editor.Issuer.Trim();
        var accountName = Editor.AccountName.Trim();
        if (string.IsNullOrWhiteSpace(issuer) && string.IsNullOrWhiteSpace(accountName))
        {
            Editor.ValidationError = "Enter an Issuer or Account Name.";
            return;
        }

        var secret = Base32Codec.Normalize(Editor.SecretBase32);
        if (!Base32Codec.IsValid(secret))
        {
            Editor.ValidationError = "Secret key must be valid Base32 (A-Z, 2-7).";
            return;
        }

        var type = Editor.TypeIndex == 1 ? OtpType.Hotp : OtpType.Totp;
        var algorithm = Editor.AlgorithmIndex switch
        {
            1 => OtpAlgorithm.Sha256,
            2 => OtpAlgorithm.Sha512,
            _ => OtpAlgorithm.Sha1
        };
        var digits = AccountEditorState.IndexToDigits(Editor.DigitsIndex);

        if (!int.TryParse(Editor.PeriodText, out var period) || period < 5 || period > 300)
        {
            Editor.ValidationError = "TOTP period must be between 5 and 300 seconds.";
            return;
        }

        if (!long.TryParse(Editor.CounterText, out var counter) || counter < 0)
        {
            Editor.ValidationError = "HOTP counter must be 0 or greater.";
            return;
        }

        var group = string.IsNullOrWhiteSpace(Editor.Group) ? "General" : Editor.Group.Trim();

        var rawDomain = Editor.WebsiteDomain.Trim();
        var normalizedDomain = string.Empty;
        if (!string.IsNullOrWhiteSpace(rawDomain))
        {
            var parsedDomain = FaviconService.NormalizeDomain(rawDomain);
            if (parsedDomain is null)
            {
                Editor.ValidationError = "Website / Domain must be a valid domain (e.g. github.com) or left empty.";
                return;
            }
            normalizedDomain = parsedDomain;
        }

        if (Editor.IsEditMode)
        {
            var existing = _vault.Accounts.FirstOrDefault(a => a.Id == Editor.AccountId);
            if (existing is not null)
            {
                var updatedCustomIcon = existing.CustomIconFileName;
                if (Editor.ClearCustomIconRequested)
                {
                    if (!string.IsNullOrWhiteSpace(existing.CustomIconFileName))
                    {
                        _faviconService.DeleteCustomIcon(existing.CustomIconFileName);
                        EvictCachedBitmap($"custom:{existing.CustomIconFileName}");
                    }
                    updatedCustomIcon = string.Empty;
                }
                else if (!string.IsNullOrWhiteSpace(Editor.PendingCustomIconSourcePath))
                {
                    try
                    {
                        var savedFile = _faviconService.SaveCustomIconFromFile(existing.Id, Editor.PendingCustomIconSourcePath);
                        if (!string.IsNullOrWhiteSpace(existing.CustomIconFileName) &&
                            !string.Equals(existing.CustomIconFileName, savedFile, StringComparison.OrdinalIgnoreCase))
                        {
                            _faviconService.DeleteCustomIcon(existing.CustomIconFileName);
                            EvictCachedBitmap($"custom:{existing.CustomIconFileName}");
                        }
                        EvictCachedBitmap($"custom:{savedFile}");
                        updatedCustomIcon = savedFile;
                    }
                    catch (Exception ex)
                    {
                        Editor.ValidationError = $"Failed to save custom icon: {ex.Message}";
                        return;
                    }
                }

                existing.Issuer = issuer;
                existing.AccountName = accountName;
                existing.SecretBase32 = secret;
                existing.Type = type;
                existing.Algorithm = algorithm;
                existing.Digits = digits;
                existing.Period = period;
                existing.Counter = counter;
                existing.Group = group;
                existing.WebsiteDomain = normalizedDomain;
                existing.CustomIconFileName = updatedCustomIcon;
                existing.AccentHex = Editor.AccentHex;
                existing.Notes = Editor.Notes.Trim();
                existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
                AddLog("INFO", "Vault", $"Updated account '{existing.DisplayTitle}'.");
                ShowToast("Account Updated", $"Saved changes to {existing.DisplayTitle}.", ToastLevel.Success);
            }
        }
        else
        {
            var created = new OtpAccount
            {
                Issuer = issuer,
                AccountName = accountName,
                SecretBase32 = secret,
                Type = type,
                Algorithm = algorithm,
                Digits = digits,
                Period = period,
                Counter = counter,
                Group = group,
                WebsiteDomain = normalizedDomain,
                AccentHex = Editor.AccentHex,
                Notes = Editor.Notes.Trim(),
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            if (!Editor.ClearCustomIconRequested && !string.IsNullOrWhiteSpace(Editor.PendingCustomIconSourcePath))
            {
                try
                {
                    created.CustomIconFileName = _faviconService.SaveCustomIconFromFile(created.Id, Editor.PendingCustomIconSourcePath);
                    EvictCachedBitmap($"custom:{created.CustomIconFileName}");
                }
                catch (Exception ex)
                {
                    Editor.ValidationError = $"Failed to save custom icon: {ex.Message}";
                    return;
                }
            }

            _vault.Accounts.Add(created);
            AddLog("INFO", "Vault", $"Added new {type.ToString().ToUpperInvariant()} account '{created.DisplayTitle}'.");
            ShowToast("Account Added", $"Added {created.DisplayTitle} to {group}.", ToastLevel.Success);
        }

        DisposeEditorPendingPreview();
        QueueVaultSave();
        RebuildAccountViewModels();
        IsAccountEditorOpen = false;
        ActiveTabIndex = 0;
    }

    [RelayCommand]
    private void RequestDeleteAccount(OtpAccountItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        PendingDeleteAccount = item;
        IsDeleteConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelDeleteAccount()
    {
        PendingDeleteAccount = null;
        IsDeleteConfirmOpen = false;
    }

    [RelayCommand]
    private void ConfirmDeleteAccount()
    {
        if (PendingDeleteAccount is null)
        {
            IsDeleteConfirmOpen = false;
            return;
        }

        var target = PendingDeleteAccount.Model;
        _vault.Accounts.RemoveAll(a => a.Id == target.Id);
        _redactor.UnregisterSecret(target.SecretBase32);
        if (!string.IsNullOrWhiteSpace(target.CustomIconFileName))
        {
            _faviconService.DeleteCustomIcon(target.CustomIconFileName);
            EvictCachedBitmap($"custom:{target.CustomIconFileName}");
        }
        QueueVaultSave();
        RebuildAccountViewModels();

        AddLog("WARN", "Vault", $"Deleted account '{target.DisplayTitle}'.");
        ShowToast("Account Deleted", $"Removed {target.DisplayTitle} from vault.", ToastLevel.Warning);

        PendingDeleteAccount = null;
        IsDeleteConfirmOpen = false;
    }

    // --- QR Export Modal ---

    [RelayCommand]
    private void ShowAccountQr(OtpAccountItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        ResetQrMigrationBatches();
        var uri = OtpAuthUriParser.BuildUri(item.Model);
        OpenQrModal(item.Issuer, item.HasSubtitle ? item.Subtitle : item.TypeBadge, uri);
    }

    [RelayCommand]
    private void ExportGoogleMigrationQr()
    {
        if (_vault.Accounts.Count == 0)
        {
            ShowToast("Vault Empty", "Add at least one account before exporting.", ToastLevel.Warning);
            return;
        }

        var batches = GoogleMigrationParser.EncodeMigrationBatches(_vault.Accounts, maxPerBatch: 10);
        if (batches.Count == 0)
        {
            ShowToast("Export Failed", "No valid Base32 accounts found to export.", ToastLevel.Warning);
            return;
        }

        _qrMigrationBatches = batches;
        _qrMigrationBatchIndex = 0;
        ShowCurrentMigrationBatch();
        AddLog("INFO", "Export", $"Generated Google Authenticator migration QR ({_vault.Accounts.Count} account(s), {batches.Count} batch(es)).");
    }

    [RelayCommand]
    private void PreviousQrBatch()
    {
        if (_qrMigrationBatches is null || _qrMigrationBatchIndex <= 0)
        {
            return;
        }

        _qrMigrationBatchIndex--;
        ShowCurrentMigrationBatch();
    }

    [RelayCommand]
    private void NextQrBatch()
    {
        if (_qrMigrationBatches is null || _qrMigrationBatchIndex >= _qrMigrationBatches.Count - 1)
        {
            return;
        }

        _qrMigrationBatchIndex++;
        ShowCurrentMigrationBatch();
    }

    private void ShowCurrentMigrationBatch()
    {
        if (_qrMigrationBatches is null || _qrMigrationBatches.Count == 0)
        {
            return;
        }

        var batch = _qrMigrationBatches[_qrMigrationBatchIndex];
        HasMultipleQrBatches = batch.BatchCount > 1;
        CanGoPreviousQrBatch = batch.BatchIndex > 0;
        CanGoNextQrBatch = batch.BatchIndex < batch.BatchCount - 1;

        var lastAccNum = batch.FirstAccountNumber + batch.Count - 1;
        QrBatchPageText = $"Batch {batch.BatchIndex + 1} / {batch.BatchCount}";

        var subtitle = batch.BatchCount > 1
            ? $"Accounts {batch.FirstAccountNumber}–{lastAccNum} of {batch.TotalAccounts} (scan each batch in order)"
            : $"{batch.Count} account(s) in Google Authenticator migration format";

        OpenQrModal("Google Migration Export", subtitle, batch.Uri);
    }

    private void ResetQrMigrationBatches()
    {
        _qrMigrationBatches = null;
        _qrMigrationBatchIndex = 0;
        HasMultipleQrBatches = false;
        QrBatchPageText = string.Empty;
        CanGoPreviousQrBatch = false;
        CanGoNextQrBatch = false;
    }

    private void OpenQrModal(string title, string subtitle, string payloadUri)
    {
        try
        {
            var png = QrCodeService.GeneratePngBytes(payloadUri, pixelsPerModule: 8);
            _currentQrPngBytes = png;
            QrModalBitmap?.Dispose();
            using var ms = new MemoryStream(png);
            QrModalBitmap = new Bitmap(ms);
            QrModalTitle = title;
            QrModalSubtitle = subtitle;
            QrModalPayloadUri = payloadUri;
            IsQrModalOpen = true;
        }
        catch (Exception ex)
        {
            AddLog("ERROR", "QR", $"Failed to generate QR code: {ex.Message}");
            ShowToast("QR Error", ex.Message, ToastLevel.Error);
        }
    }

    [RelayCommand]
    private void CloseQrModal()
    {
        IsQrModalOpen = false;
        QrModalPayloadUri = string.Empty;
        _currentQrPngBytes = null;
        QrModalBitmap?.Dispose();
        QrModalBitmap = null;
        ResetQrMigrationBatches();
    }

    [RelayCommand]
    private async Task CopyQrUriAsync()
    {
        if (string.IsNullOrWhiteSpace(QrModalPayloadUri) || SetClipboardTextAsync is null)
        {
            return;
        }

        var payload = QrModalPayloadUri;
        await SetClipboardTextAsync(payload);
        ScheduleClipboardAutoClear(payload, "export URI");
        ShowToast("URI Copied", "Copied otpauth URI to clipboard. Keep it private!", ToastLevel.Warning);
        AddLog("WARN", "Export", $"Copied export URI for '{QrModalTitle}' to clipboard.");
    }

    [RelayCommand]
    private async Task SaveQrPngAsync()
    {
        if (_currentQrPngBytes is null || PickSaveQrPngFileAsync is null)
        {
            return;
        }

        var safeName = string.Concat(QrModalTitle.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var path = await PickSaveQrPngFileAsync($"AuthZ-{safeName}.png");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await File.WriteAllBytesAsync(path, _currentQrPngBytes);
        ShowToast("QR Image Saved", Path.GetFileName(path), ToastLevel.Success);
        AddLog("INFO", "Export", $"Saved QR image to '{Path.GetFileName(path)}'.");
    }

    // --- QR Scanning & Import Commands ---

    [RelayCommand]
    private async Task ScanQrFromScreenAsync()
    {
        if (IsVaultLocked)
        {
            return;
        }

        var windowHidden = false;
        try
        {
            if (SetWindowHiddenForScanAsync is not null)
            {
                await SetWindowHiddenForScanAsync(true);
                windowHidden = true;
            }

            CapturedScreen? captured = null;
            string? captureError = null;
            var captureOk = await Task.Run(() => QrCodeService.TryCaptureVirtualScreen(out captured, out captureError));

            if (!captureOk || captured is null)
            {
                if (windowHidden && SetWindowHiddenForScanAsync is not null)
                {
                    await SetWindowHiddenForScanAsync(false);
                    windowHidden = false;
                }

                ShowToast("Screen Capture Failed", captureError ?? "Could not capture desktop screen.", ToastLevel.Error);
                AddLog("ERROR", "QR", captureError ?? "Screen capture failed.");
                return;
            }

            using (captured)
            {
                // 1. Coba pindai otomatis seluruh layar (mencari URI otpauth:// atau otpauth-migration://)
                string? autoDecoded = null;
                var autoOk = await Task.Run(() =>
                    QrCodeService.TryDecodeFromScreenBitmap(captured.Image, out autoDecoded, requireOtpPayload: true));

                if (autoOk && !string.IsNullOrWhiteSpace(autoDecoded))
                {
                    if (windowHidden && SetWindowHiddenForScanAsync is not null)
                    {
                        await SetWindowHiddenForScanAsync(false);
                        windowHidden = false;
                    }

                    ImportDecodedPayload(autoDecoded, "Screen Capture QR");
                    return;
                }

                // 2. Fallback interaktif: tampilkan overlay snip layar beku agar pengguna bisa memilih area QR secara presisi
                if (SelectScreenQrRegionAsync is not null)
                {
                    const string hint = "No 2FA QR auto-detected — drag around the QR code to scan  ·  Right-click or Esc to cancel";
                    var selectedRect = await SelectScreenQrRegionAsync(captured, hint);

                    if (selectedRect is null)
                    {
                        if (windowHidden && SetWindowHiddenForScanAsync is not null)
                        {
                            await SetWindowHiddenForScanAsync(false);
                            windowHidden = false;
                        }

                        ShowToast("Screen QR Cancelled", "Screen QR selection was cancelled.", ToastLevel.Info);
                        return;
                    }

                    string? manualDecoded = null;
                    var manualOk = await Task.Run(() =>
                    {
                        using var crop = captured.CropRegion(
                            selectedRect.Value.X,
                            selectedRect.Value.Y,
                            selectedRect.Value.Width,
                            selectedRect.Value.Height,
                            marginPx: 14);
                        return crop is not null && QrCodeService.TryDecodeFromBitmap(crop, out manualDecoded);
                    });

                    if (windowHidden && SetWindowHiddenForScanAsync is not null)
                    {
                        await SetWindowHiddenForScanAsync(false);
                        windowHidden = false;
                    }

                    if (manualOk && !string.IsNullOrWhiteSpace(manualDecoded))
                    {
                        ImportDecodedPayload(manualDecoded, "Screen Selection QR");
                    }
                    else
                    {
                        ShowToast(
                            "No QR Found in Selection",
                            "No readable QR code was found in the selected region. Try dragging slightly wider around the QR code.",
                            ToastLevel.Warning);
                        AddLog("WARN", "QR", "No readable QR code detected in manual screen selection.");
                    }

                    return;
                }
            }

            if (windowHidden && SetWindowHiddenForScanAsync is not null)
            {
                await SetWindowHiddenForScanAsync(false);
                windowHidden = false;
            }

            ShowToast("No QR Found on Screen", "No QR code detected on screen. Make sure the QR code is clearly visible and unobstructed.", ToastLevel.Warning);
            AddLog("WARN", "QR", "No QR code detected during screen capture.");
        }
        catch (Exception ex)
        {
            if (windowHidden && SetWindowHiddenForScanAsync is not null)
            {
                await SetWindowHiddenForScanAsync(false);
                windowHidden = false;
            }
            AddLog("ERROR", "QR", $"Screen scan error: {ex.Message}");
            ShowToast("Screen Scan Error", ex.Message, ToastLevel.Error);
        }
    }

    [RelayCommand]
    private async Task ScanQrFromClipboardAsync()
    {
        if (IsVaultLocked)
        {
            return;
        }

        try
        {
            if (ClipboardImageHelper.TryGetClipboardImageBytes(out var pngBytes))
            {
                var (decodedOk, decoded, err) = await Task.Run(() =>
                {
                    var ok = QrCodeService.TryDecodeFromImageBytes(pngBytes, out var payload, out var error);
                    return (ok, payload, error);
                });

                if (decodedOk && !string.IsNullOrWhiteSpace(decoded))
                {
                    ImportDecodedPayload(decoded, "Clipboard QR Image");
                    return;
                }

                ShowToast("Clipboard Image Has No QR", err ?? "Could not decode a QR code from the clipboard image.", ToastLevel.Warning);
                return;
            }

            var text = ClipboardImageHelper.TryGetClipboardText();
            if (string.IsNullOrWhiteSpace(text) && GetClipboardTextAsync is not null)
            {
                text = await GetClipboardTextAsync();
            }

            if (!string.IsNullOrWhiteSpace(text) &&
                (text.Contains("otpauth://", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("otpauth-migration://", StringComparison.OrdinalIgnoreCase)))
            {
                ImportDecodedPayload(text, "Clipboard URI");
                return;
            }

            ShowToast("Clipboard Empty", "Copy a QR screenshot or an otpauth:// URI to clipboard first.", ToastLevel.Info);
        }
        catch (Exception ex)
        {
            AddLog("ERROR", "QR", $"Clipboard scan error: {ex.Message}");
            ShowToast("Clipboard Scan Failed", ex.Message, ToastLevel.Error);
        }
    }

    [RelayCommand]
    private async Task ScanQrFromFileAsync()
    {
        if (IsVaultLocked || PickQrImageFileAsync is null)
        {
            return;
        }

        var path = await PickQrImageFileAsync();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var (decodedOk, decoded, err) = await Task.Run(() =>
        {
            var ok = QrCodeService.TryDecodeFromFile(path, out var payload, out var error);
            if (!ok)
            {
                // Fallback lewat Avalonia/Skia Bitmap agar format modern (.webp, dsb.) ikut didukung
                try
                {
                    using var skiaBmp = new Bitmap(path);
                    using var ms = new MemoryStream();
                    skiaBmp.Save(ms);
                    ok = QrCodeService.TryDecodeFromImageBytes(ms.ToArray(), out payload, out error);
                }
                catch
                {
                    // Pertahankan pesan error awal
                }
            }

            return (ok, payload, error);
        });

        if (decodedOk && !string.IsNullOrWhiteSpace(decoded))
        {
            ImportDecodedPayload(decoded, $"Image ({Path.GetFileName(path)})");
        }
        else
        {
            ShowToast("QR Decode Failed", err ?? "No QR code found in selected image.", ToastLevel.Warning);
            AddLog("WARN", "QR", $"QR decode failed for '{Path.GetFileName(path)}': {err}");
        }
    }

    [RelayCommand]
    private void ImportFromUriBox()
    {
        if (IsVaultLocked || string.IsNullOrWhiteSpace(ImportUriInput))
        {
            ShowToast("Nothing to Import", "Paste one or more otpauth:// or otpauth-migration:// URIs.", ToastLevel.Warning);
            return;
        }

        var imported = ImportDecodedPayload(ImportUriInput, "URI Input");
        if (imported > 0)
        {
            ImportUriInput = string.Empty;
        }
    }

    private int ImportDecodedPayload(string payload, string sourceLabel)
    {
        var lines = payload
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var addedCount = 0;
        var skippedDuplicates = 0;
        string? lastError = null;

        foreach (var line in lines)
        {
            if (GoogleMigrationParser.IsMigrationUri(line))
            {
                if (GoogleMigrationParser.TryParse(line, out var batch, out var err))
                {
                    foreach (var acc in batch)
                    {
                        if (AddImportedAccountIfUnique(acc))
                        {
                            addedCount++;
                        }
                        else
                        {
                            skippedDuplicates++;
                        }
                    }
                }
                else
                {
                    lastError = err;
                }
            }
            else if (OtpAuthUriParser.TryParse(line, out var acc, out var err) && acc is not null)
            {
                if (AddImportedAccountIfUnique(acc))
                {
                    addedCount++;
                }
                else
                {
                    skippedDuplicates++;
                }
            }
            else
            {
                lastError = err;
            }
        }

        if (addedCount > 0)
        {
            QueueVaultSave();
            RebuildAccountViewModels();
            ActiveTabIndex = 0;
            var dupNote = skippedDuplicates > 0 ? $" ({skippedDuplicates} duplicate skipped)" : string.Empty;
            ShowToast("Import Successful", $"Imported {addedCount} account(s) from {sourceLabel}{dupNote}.", ToastLevel.Success);
            AddLog("INFO", "Import", $"Imported {addedCount} account(s) from {sourceLabel}{dupNote}.");
        }
        else if (skippedDuplicates > 0)
        {
            ShowToast("Already Exists", $"All {skippedDuplicates} account(s) from {sourceLabel} are already in your vault.", ToastLevel.Info);
            AddLog("INFO", "Import", $"Skipped {skippedDuplicates} duplicate account(s) from {sourceLabel}.");
        }
        else
        {
            ShowToast("Import Failed", lastError ?? "Unsupported QR/URI payload.", ToastLevel.Error);
            AddLog("WARN", "Import", $"Import from {sourceLabel} failed: {lastError}");
        }

        return addedCount;
    }

    private bool AddImportedAccountIfUnique(OtpAccount candidate)
    {
        var normalizedSecret = Base32Codec.Normalize(candidate.SecretBase32);
        candidate.SecretBase32 = normalizedSecret;

        var exists = _vault.Accounts.Any(a =>
            string.Equals(Base32Codec.Normalize(a.SecretBase32), normalizedSecret, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Issuer.Trim(), candidate.Issuer.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.AccountName.Trim(), candidate.AccountName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (exists)
        {
            return false;
        }

        _vault.Accounts.Add(candidate);
        return true;
    }

    // --- Encrypted Portable Backup / Restore (.authz) ---

    [RelayCommand]
    private async Task ExportEncryptedBackupAsync()
    {
        if (IsVaultLocked || PickSaveBackupFileAsync is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(BackupPassphrase) || BackupPassphrase.Length < 6)
        {
            ShowToast("Passphrase Required", "Enter a backup passphrase (minimum 6 characters).", ToastLevel.Warning);
            return;
        }

        var defaultName = $"AuthZ-backup-{DateTime.Now:yyyyMMdd-HHmm}.authz";
        var path = await PickSaveBackupFileAsync(defaultName);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var encrypted = _store.ExportEncryptedBackup(_vault, BackupPassphrase);
            await File.WriteAllBytesAsync(path, encrypted);
            BackupPassphrase = string.Empty;
            ShowToast("Backup Exported", $"Saved encrypted backup ({_vault.Accounts.Count} accounts).", ToastLevel.Success);
            AddLog("INFO", "Backup", $"Exported encrypted backup to '{Path.GetFileName(path)}'.");
        }
        catch (Exception ex)
        {
            AddLog("ERROR", "Backup", $"Backup export failed: {ex.Message}");
            ShowToast("Backup Failed", ex.Message, ToastLevel.Error);
        }
    }

    [RelayCommand]
    private async Task ImportEncryptedBackupAsync()
    {
        if (IsVaultLocked || PickOpenBackupFileAsync is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(RestorePassphrase))
        {
            ShowToast("Passphrase Required", "Enter the passphrase used when creating the .authz backup.", ToastLevel.Warning);
            return;
        }

        var path = await PickOpenBackupFileAsync();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var raw = await File.ReadAllBytesAsync(path);
            var restored = _store.ImportEncryptedBackup(raw, RestorePassphrase);

            var added = 0;
            if (RestoreMergeMode)
            {
                foreach (var acc in restored.Accounts)
                {
                    if (AddImportedAccountIfUnique(acc))
                    {
                        added++;
                    }
                }
            }
            else
            {
                _vault = restored;
                added = restored.Accounts.Count;
            }

            QueueVaultSave();
            RebuildAccountViewModels();
            RestorePassphrase = string.Empty;
            ActiveTabIndex = 0;

            ShowToast("Backup Restored", RestoreMergeMode
                ? $"Merged {added} new account(s) from encrypted backup."
                : $"Replaced vault with {added} account(s) from backup.", ToastLevel.Success);
            AddLog("INFO", "Backup", $"Restored encrypted backup from '{Path.GetFileName(path)}' ({added} account(s)).");
        }
        catch (Exception ex)
        {
            AddLog("WARN", "Backup", $"Backup restore failed: {ex.Message}");
            ShowToast("Restore Failed", ex.Message, ToastLevel.Error);
        }
    }

    // --- About & Portable Updater ---

    [RelayCommand]
    private void OpenAboutModal() => IsAboutModalOpen = true;

    [RelayCommand]
    private void CloseAboutModal() => IsAboutModalOpen = false;

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        await CheckForUpdatesInternalAsync(silentIfUpToDate: false);
    }

    private async Task CheckForUpdatesInternalAsync(bool silentIfUpToDate)
    {
        if (IsCheckingUpdate || IsDownloadingUpdate)
        {
            return;
        }

        IsCheckingUpdate = true;
        UpdateStatusText = "Checking GitHub Releases...";
        try
        {
            var result = await _updater.CheckForUpdateAsync(AppVersion);
            _latestUpdateResult = result;
            var hasVerifiedAsset = !string.IsNullOrWhiteSpace(result.DownloadUrl) &&
                                   !string.IsNullOrWhiteSpace(result.Sha256Url);
            HasUpdateDownloadAsset = result.IsUpdateAvailable && hasVerifiedAsset;
            IsUpdateAvailable = result.IsUpdateAvailable;
            LatestVersionText = $"v{result.LatestVersion}";
            UpdateStatusText = result.IsUpdateAvailable && !hasVerifiedAsset
                ? $"Update v{result.LatestVersion} found, but release assets (AuthZ.exe + .sha256) are not attached yet."
                : result.StatusMessage;
            OnPropertyChanged(nameof(LatestReleaseUrl));

            AddLog("INFO", "Updater", UpdateStatusText);

            if (result.IsUpdateAvailable)
            {
                ShowToast("Update Available", $"AuthZ v{result.LatestVersion} is ready to install from About.", ToastLevel.Info);
            }
            else if (!silentIfUpToDate)
            {
                ShowToast("Update Check", result.StatusMessage, ToastLevel.Info);
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAndInstallUpdateAsync()
    {
        if (_latestUpdateResult is null || !_latestUpdateResult.IsUpdateAvailable || !HasUpdateDownloadAsset || IsDownloadingUpdate)
        {
            return;
        }

        var currentExe = Environment.ProcessPath;
        if (!PortableUpdaterService.IsValidSelfUpdateTarget(currentExe))
        {
            ShowToast("Cannot Self-Update", "Portable self-update is only supported from the published AuthZ.exe.", ToastLevel.Warning);
            return;
        }

        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateStatusText = "Downloading update and verifying SHA-256...";
        try
        {
            var progress = new Progress<double>(p => Dispatcher.UIThread.Post(() => UpdateDownloadProgress = p * 100.0));
            var staged = await _updater.DownloadAndVerifyUpdateAsync(_latestUpdateResult, progress);

            UpdateStatusText = "Verified! Restarting to apply update...";
            AddLog("INFO", "Updater", $"Verified update v{_latestUpdateResult.LatestVersion}; launching swap helper.");

            FlushPendingVaultSaveSync();
            Program.InstanceGuard?.ReleaseForRestart();
            _updater.LaunchSwapHelperAndPrepareRestart(staged, currentExe!);
            RequestAppShutdown?.Invoke();
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Update failed: {ex.Message}";
            AddLog("ERROR", "Updater", $"Portable update failed: {ex.Message}");
            ShowToast("Update Failed", ex.Message, ToastLevel.Error);
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("Open Link Failed", ex.Message, ToastLevel.Error);
        }
    }

    [RelayCommand]
    private void OpenFolder(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("Open Folder Failed", ex.Message, ToastLevel.Error);
        }
    }

    // --- Service Favicons & Local Icon Cache ---

    [RelayCommand]
    private async Task RefreshFaviconsAsync()
    {
        if (IsVaultLocked || IsRefreshingFavicons)
        {
            return;
        }

        if (!FetchServiceFavicons)
        {
            ShowToast("Favicons Disabled", "Enable 'Fetch Service Favicons (Google)' first to refresh icons.", ToastLevel.Warning);
            return;
        }

        IsRefreshingFavicons = true;
        try
        {
            await LoadIconsForAccountsAsync(forceRefresh: true);
            var count = _faviconService.GetCachedFaviconCount();
            AddLog("INFO", "Icons", $"Refreshed service favicons ({count} cached in data/icons/).");
            ShowToast("Icons Refreshed", $"Updated account icons ({count} cached locally).", ToastLevel.Success);
        }
        finally
        {
            IsRefreshingFavicons = false;
        }
    }

    [RelayCommand]
    private void ClearFaviconCache()
    {
        _iconLoadCts?.Cancel();

        var removed = _faviconService.ClearFaviconCache();

        foreach (var item in _allAccountVms)
        {
            if (string.IsNullOrWhiteSpace(item.Model.CustomIconFileName))
            {
                item.IconBitmap = null;
            }
        }

        var domainKeys = _bitmapCache.Keys
            .Where(k => k.StartsWith("domain:", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var key in domainKeys)
        {
            EvictCachedBitmap(key);
        }

        UpdateFaviconCacheSummary();
        AddLog("INFO", "Icons", $"Cleared {removed} cached favicon(s) from data/icons/.");
        ShowToast("Icon Cache Cleared", $"Removed {removed} cached favicon file(s). Custom local icons were kept.", ToastLevel.Info);
    }

    private void UpdateFaviconCacheSummary()
    {
        var count = _faviconService.GetCachedFaviconCount();
        FaviconCacheSummary = count == 1 ? "1 cached icon" : $"{count} cached icons";
    }

    private async Task LoadIconsForAccountsAsync(bool forceRefresh)
    {
        _iconLoadCts?.Cancel();
        _iconLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _iconLoadCts = cts;
        var ct = cts.Token;

        var items = _allAccountVms.ToList();
        var domainsToFetch = new Dictionary<string, List<OtpAccountItemViewModel>>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            // 1. Prioritas tertinggi: Custom Local Icon (selalu tampil walaupun FetchServiceFavicons mati)
            if (!string.IsNullOrWhiteSpace(item.Model.CustomIconFileName))
            {
                var customKey = $"custom:{item.Model.CustomIconFileName}";
                if (_bitmapCache.TryGetValue(customKey, out var cachedCustom))
                {
                    item.IconBitmap = cachedCustom;
                    continue;
                }

                var customBytes = _faviconService.TryLoadCustomIconBytes(item.Model.CustomIconFileName);
                if (customBytes is not null && TryCreateAvaloniaBitmap(customBytes, out var customBmp) && customBmp is not null)
                {
                    SetCachedBitmap(customKey, customBmp);
                    item.IconBitmap = customBmp;
                    continue;
                }
            }

            // 2. Google Favicon Grabber (hanya jika aktif di Settings)
            if (!FetchServiceFavicons)
            {
                item.IconBitmap = null;
                continue;
            }

            var domain = FaviconService.ResolveDomain(item.Model);
            if (domain is null)
            {
                item.IconBitmap = null;
                continue;
            }

            var domainKey = $"domain:{domain}";
            if (!forceRefresh && _bitmapCache.TryGetValue(domainKey, out var cachedDomain))
            {
                item.IconBitmap = cachedDomain;
                continue;
            }

            if (!forceRefresh)
            {
                var diskBytes = _faviconService.TryLoadCachedFaviconBytes(domain);
                if (diskBytes is not null && TryCreateAvaloniaBitmap(diskBytes, out var diskBmp) && diskBmp is not null)
                {
                    SetCachedBitmap(domainKey, diskBmp);
                    item.IconBitmap = diskBmp;
                    continue;
                }
            }

            if (!domainsToFetch.TryGetValue(domain, out var list))
            {
                list = [];
                domainsToFetch[domain] = list;
            }
            list.Add(item);
        }

        if (domainsToFetch.Count == 0)
        {
            UpdateFaviconCacheSummary();
            return;
        }

        using var throttler = new SemaphoreSlim(4);
        var tasks = domainsToFetch.Select(async kvp =>
        {
            var domain = kvp.Key;
            var targets = kvp.Value;
            try
            {
                await throttler.WaitAsync(ct);
                try
                {
                    var bytes = await _faviconService.GetOrFetchFaviconAsync(
                        domain,
                        allowNetwork: true,
                        forceRefresh: forceRefresh,
                        cancellationToken: ct);

                    if (ct.IsCancellationRequested || bytes is null)
                    {
                        return;
                    }

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (ct.IsCancellationRequested || !FetchServiceFavicons)
                        {
                            return;
                        }

                        if (!TryCreateAvaloniaBitmap(bytes, out var bmp) || bmp is null)
                        {
                            return;
                        }

                        SetCachedBitmap($"domain:{domain}", bmp);
                        foreach (var target in targets)
                        {
                            if (string.IsNullOrWhiteSpace(target.Model.CustomIconFileName))
                            {
                                target.IconBitmap = bmp;
                            }
                        }
                    });
                }
                finally
                {
                    throttler.Release();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Kegagalan jaringan diam-diam fallback ke badge inisial
            }
        });

        await Task.WhenAll(tasks);

        if (!ct.IsCancellationRequested)
        {
            Dispatcher.UIThread.Post(UpdateFaviconCacheSummary);
        }
    }

    private void SetCachedBitmap(string key, Bitmap bitmap)
    {
        if (_bitmapCache.TryGetValue(key, out var existing) && !ReferenceEquals(existing, bitmap))
        {
            // Lepas referensi dari item sebelum dispose jika ada
            foreach (var item in _allAccountVms)
            {
                if (ReferenceEquals(item.IconBitmap, existing))
                {
                    item.IconBitmap = bitmap;
                }
            }

            if (ReferenceEquals(Editor.PreviewIconBitmap, existing))
            {
                Editor.PreviewIconBitmap = bitmap;
            }

            existing.Dispose();
        }

        _bitmapCache[key] = bitmap;
    }

    private void EvictCachedBitmap(string key)
    {
        if (_bitmapCache.Remove(key, out var existing))
        {
            foreach (var item in _allAccountVms)
            {
                if (ReferenceEquals(item.IconBitmap, existing))
                {
                    item.IconBitmap = null;
                }
            }

            if (ReferenceEquals(Editor.PreviewIconBitmap, existing))
            {
                Editor.PreviewIconBitmap = null;
            }

            existing.Dispose();
        }
    }

    private static bool TryCreateAvaloniaBitmap(byte[] bytes, out Bitmap? bitmap)
    {
        bitmap = null;
        try
        {
            using var ms = new MemoryStream(bytes);
            bitmap = new Bitmap(ms);
            return true;
        }
        catch
        {
            // Fallback untuk berkas .ico (baik BMP-in-ICO maupun PNG-in-ICO) karena Skia tidak mendekode .ico secara native
            if (FaviconService.IsIcoPayload(bytes) && FaviconService.TryConvertIcoToPngBytes(bytes, out var pngBytes))
            {
                try
                {
                    using var pngMs = new MemoryStream(pngBytes);
                    bitmap = new Bitmap(pngMs);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }
    }

    // --- Logs & Toasts ---

    [RelayCommand]
    private void ClearLogs() => LogEntries.Clear();

    [RelayCommand]
    private async Task CopyLogsAsync()
    {
        if (SetClipboardTextAsync is null || LogEntries.Count == 0)
        {
            return;
        }

        var all = string.Join(Environment.NewLine, LogEntries.Select(l => l.FormattedLine));
        await SetClipboardTextAsync(all);
        ShowToast("Logs Copied", $"Copied {LogEntries.Count} redacted log line(s).", ToastLevel.Info);
    }

    public void AddLog(string level, string category, string message)
    {
        var safe = _redactor.Redact(message);
        var entry = new LogEntry(DateTimeOffset.Now, level, category, safe);
        _store.AppendLog(entry);

        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            LogEntries.Add(entry);
            while (LogEntries.Count > 400)
            {
                LogEntries.RemoveAt(0);
            }
        });
    }

    public enum ToastLevel { Info, Success, Warning, Error }

    public void ShowToast(string title, string message, ToastLevel level = ToastLevel.Info)
    {
        if (_disposed)
        {
            return;
        }

        var (icon, colorHex) = level switch
        {
            ToastLevel.Success => ("checkmark-circle-02", "#3fb950"),
            ToastLevel.Warning => ("alert-02", "#e3b341"),
            ToastLevel.Error => ("alert-circle", "#f85149"),
            _ => ("information-circle", "#58a6ff")
        };

        var toast = new ToastNotification
        {
            Title = title,
            Message = _redactor.Redact(message),
            IconName = icon,
            AccentBrush = CachedBrushes.FromHex(colorHex)
        };

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            Toasts.Add(toast);
            while (Toasts.Count > 4)
            {
                Toasts.RemoveAt(0);
            }
        });

        _ = Task.Run(async () =>
        {
            await Task.Delay(3800).ConfigureAwait(false);
            if (_disposed)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    Toasts.Remove(toast);
                }
            });
        });
    }

    [RelayCommand]
    private void DismissToast(ToastNotification? toast)
    {
        if (toast is not null)
        {
            Toasts.Remove(toast);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushPendingVaultSaveSync();
        _disposed = true;
        Editor.PropertyChanged -= OnEditorPropertyChanged;
        _iconLoadCts?.Cancel();
        _iconLoadCts?.Dispose();
        _copyIndicatorCts?.Cancel();
        _copyIndicatorCts?.Dispose();
        AppAnimationPolicy.PolicyChanged -= OnAnimationPolicyChanged;
        _otpTimer.Stop();
        _idleTimer.Stop();
        QrModalBitmap?.Dispose();
        DisposeEditorPendingPreview();
        foreach (var bmp in _bitmapCache.Values)
        {
            bmp.Dispose();
        }
        _bitmapCache.Clear();
    }
}
