using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using AuthZ.Core.Icons;
using AuthZ.Core.Models;
using AuthZ.Core.Otp;

namespace AuthZ.App.ViewModels;

// Cache thread-safe untuk ImmutableSolidColorBrush agar tidak mengalokasi SolidColorBrush berulang atau lintas thread
internal static class CachedBrushes
{
    private static readonly ConcurrentDictionary<string, IBrush> SolidCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, IBrush> SoftCache = new(StringComparer.OrdinalIgnoreCase);

    public static IBrush FromHex(string? hex, string fallbackHex = "#58a6ff")
    {
        var key = string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex.Trim();
        return SolidCache.GetOrAdd(key, k =>
        {
            try { return new ImmutableSolidColorBrush(Color.Parse(k)); }
            catch { return new ImmutableSolidColorBrush(Color.Parse(fallbackHex)); }
        });
    }

    public static IBrush SoftFromHex(string? hex, byte alpha = 34, string fallbackHex = "#58a6ff")
    {
        var key = $"{(string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex.Trim())}|{alpha}";
        return SoftCache.GetOrAdd(key, _ =>
        {
            Color c;
            try { c = Color.Parse(string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex.Trim()); }
            catch { c = Color.Parse(fallbackHex); }
            return new ImmutableSolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        });
    }
}

public sealed partial class OtpAccountItemViewModel : ObservableObject
{
    public OtpAccount Model { get; }

    [ObservableProperty] private string _formattedCode = "--- ---";
    [ObservableProperty] private string _rawCode = string.Empty;
    [ObservableProperty] private string _nextCodeFormatted = string.Empty;
    [ObservableProperty] private int _remainingSeconds = 30;
    [ObservableProperty] private double _progress = 1.0;
    [ObservableProperty] private bool _isCopied;
    [ObservableProperty] private bool _isTemporarilyRevealed;
    [ObservableProperty] private bool _isPrivacyActive;
    [ObservableProperty] private bool _showNextCode;
    [ObservableProperty] private Bitmap? _iconBitmap;

    public bool HasIconBitmap => IconBitmap is not null;

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIconBitmap));
    }

    public string Id => Model.Id;
    public string Issuer => Model.DisplayTitle;
    public string Subtitle => Model.DisplaySubtitle;
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Model.DisplaySubtitle);
    public string Group => string.IsNullOrWhiteSpace(Model.Group) ? "General" : Model.Group;
    public string WebsiteDomain => Model.WebsiteDomain;
    public bool IsPinned => Model.IsPinned;
    public bool IsTotp => Model.Type == OtpType.Totp;
    public bool IsHotp => Model.Type == OtpType.Hotp;
    public long Counter => Model.Counter;
    public string Notes => Model.Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Model.Notes);

    public string TypeBadge => Model.Type == OtpType.Hotp
        ? $"HOTP #{Model.Counter}"
        : $"{Model.Algorithm.ToString().ToUpperInvariant()} · {Model.Digits}d";

    public string Initials
    {
        get
        {
            var title = Model.DisplayTitle.Trim();
            if (string.IsNullOrEmpty(title))
            {
                return "?";
            }

            var words = title.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                return $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}";
            }

            return title.Length >= 2
                ? title[..2].ToUpperInvariant()
                : title.ToUpperInvariant();
        }
    }

    public IBrush AccentBrush { get; }
    public IBrush AccentSoftBrush { get; }

    public string DisplayedCode =>
        IsPrivacyActive && !IsTemporarilyRevealed
            ? OtpEngine.MaskCode(Model.Digits)
            : FormattedCode;

    public string DisplayedNextCode =>
        IsPrivacyActive && !IsTemporarilyRevealed
            ? $"Next: {OtpEngine.MaskCode(Model.Digits)}"
            : $"Next: {NextCodeFormatted}";

    public bool CanShowNextCode => IsTotp && ShowNextCode && !string.IsNullOrEmpty(NextCodeFormatted);

    public IBrush CountdownTextBrush =>
        RemainingSeconds <= 5
            ? RedBrush
            : (RemainingSeconds <= 10 ? YellowBrush : SecondaryBrush);

    public IBrush PinIconBrush => IsPinned ? YellowBrush : MutedBrush;

    private static readonly IBrush RedBrush = CachedBrushes.FromHex("#f85149");
    private static readonly IBrush YellowBrush = CachedBrushes.FromHex("#e3b341");
    private static readonly IBrush SecondaryBrush = CachedBrushes.FromHex("#8b949e");
    private static readonly IBrush MutedBrush = CachedBrushes.FromHex("#7d8590");

    public OtpAccountItemViewModel(OtpAccount model, bool privacyMode, bool showNextCode)
    {
        Model = model;
        IsPrivacyActive = privacyMode;
        ShowNextCode = showNextCode;

        AccentBrush = CachedBrushes.FromHex(model.AccentHex);
        AccentSoftBrush = CachedBrushes.SoftFromHex(model.AccentHex);

        RefreshCode(DateTimeOffset.UtcNow);
    }

    public void RefreshCode(DateTimeOffset utcNow)
    {
        try
        {
            var code = OtpEngine.ComputeAccountCode(Model, utcNow, totpStepOffset: 0);
            RawCode = code;
            FormattedCode = OtpEngine.FormatCode(code);

            if (Model.Type == OtpType.Totp)
            {
                var next = OtpEngine.ComputeAccountCode(Model, utcNow, totpStepOffset: 1);
                NextCodeFormatted = OtpEngine.FormatCode(next);
                RemainingSeconds = OtpEngine.GetRemainingSeconds(utcNow, Model.Period);
                Progress = OtpEngine.GetRemainingFraction(utcNow, Model.Period);
            }
            else
            {
                NextCodeFormatted = string.Empty;
                RemainingSeconds = 0;
                Progress = 1.0;
            }
        }
        catch
        {
            RawCode = string.Empty;
            FormattedCode = "ERR";
            NextCodeFormatted = string.Empty;
        }

        OnPropertyChanged(nameof(DisplayedCode));
        OnPropertyChanged(nameof(DisplayedNextCode));
        OnPropertyChanged(nameof(CanShowNextCode));
        OnPropertyChanged(nameof(CountdownTextBrush));
        OnPropertyChanged(nameof(TypeBadge));
        OnPropertyChanged(nameof(Counter));
    }

    public void UpdateDisplayFlags(bool privacyMode, bool showNextCode)
    {
        IsPrivacyActive = privacyMode;
        ShowNextCode = showNextCode;
        OnPropertyChanged(nameof(DisplayedCode));
        OnPropertyChanged(nameof(DisplayedNextCode));
        OnPropertyChanged(nameof(CanShowNextCode));
    }

    public void NotifyRevealChanged()
    {
        OnPropertyChanged(nameof(DisplayedCode));
        OnPropertyChanged(nameof(DisplayedNextCode));
    }
}

public sealed partial class GroupFilterItem : ObservableObject
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string IconName { get; init; } = "folder-01";
    public string IconColorHex { get; init; } = "#8b949e";
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _isSelected;

    public IBrush IconBrush => CachedBrushes.FromHex(IconColorHex, "#8b949e");
}

public sealed class ToastNotification
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string IconName { get; init; } = "information-circle";
    public IBrush AccentBrush { get; init; } = CachedBrushes.FromHex("#58a6ff");
}

public sealed partial class AccentOption : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Hex { get; init; } = "#58a6ff";
    [ObservableProperty] private bool _isSelected;
    public IBrush Brush => CachedBrushes.FromHex(Hex);
}

public sealed partial class AccountEditorState : ObservableObject
{
    public static int DigitsToIndex(int digits) => digits switch
    {
        7 => 1,
        8 => 2,
        _ => 0
    };

    public static int IndexToDigits(int index) => index switch
    {
        1 => 7,
        2 => 8,
        _ => 6
    };

    [ObservableProperty] private bool _isEditMode;
    [ObservableProperty] private string _accountId = string.Empty;
    [ObservableProperty] private string _issuer = string.Empty;
    [ObservableProperty] private string _accountName = string.Empty;
    [ObservableProperty] private string _secretBase32 = string.Empty;
    [ObservableProperty] private int _typeIndex; // 0 = TOTP, 1 = HOTP
    [ObservableProperty] private int _algorithmIndex; // 0 = SHA1, 1 = SHA256, 2 = SHA512
    [ObservableProperty] private int _digitsIndex; // 0 = 6, 1 = 7, 2 = 8
    [ObservableProperty] private string _periodText = "30";
    [ObservableProperty] private string _counterText = "0";
    [ObservableProperty] private string _group = "General";
    [ObservableProperty] private string _websiteDomain = string.Empty;
    [ObservableProperty] private string _customIconFileName = string.Empty;
    [ObservableProperty] private string _pendingCustomIconSourcePath = string.Empty;
    [ObservableProperty] private bool _clearCustomIconRequested;
    [ObservableProperty] private Bitmap? _previewIconBitmap;
    [ObservableProperty] private string _accentHex = "#58a6ff";
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private string _quickUriText = string.Empty;
    [ObservableProperty] private string _validationError = string.Empty;
    [ObservableProperty] private string _livePreviewCode = "--- ---";

    public bool IsTotpSelected => TypeIndex == 0;
    public bool IsHotpSelected => TypeIndex == 1;
    public string ModalTitle => IsEditMode ? "Edit OTP Account" : "Add OTP Account";
    public string SaveButtonText => IsEditMode ? "Save Changes" : "Add Account";
    public bool HasPreviewIconBitmap => PreviewIconBitmap is not null;

    public bool HasCustomIcon =>
        !ClearCustomIconRequested &&
        (!string.IsNullOrWhiteSpace(PendingCustomIconSourcePath) || !string.IsNullOrWhiteSpace(CustomIconFileName));

    public string ResolvedDomainHint
    {
        get
        {
            if (HasCustomIcon)
            {
                return !string.IsNullOrWhiteSpace(PendingCustomIconSourcePath)
                    ? $"Custom icon selected: {Path.GetFileName(PendingCustomIconSourcePath)}"
                    : "Using custom local icon (data/icons/custom/)";
            }

            var resolved = FaviconService.ResolveDomain(WebsiteDomain, Issuer);
            return resolved is not null
                ? $"Auto favicon domain: {resolved}"
                : "No domain matched — initials badge will be shown";
        }
    }

    public string PreviewInitials
    {
        get
        {
            var title = !string.IsNullOrWhiteSpace(Issuer)
                ? Issuer.Trim()
                : (!string.IsNullOrWhiteSpace(AccountName) ? AccountName.Trim() : "AZ");

            var words = title.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                return $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}";
            }

            return title.Length >= 2 ? title[..2].ToUpperInvariant() : title.ToUpperInvariant();
        }
    }

    public IBrush PreviewAccentBrush => CachedBrushes.FromHex(AccentHex);
    public IBrush PreviewAccentSoftBrush => CachedBrushes.SoftFromHex(AccentHex);

    partial void OnIssuerChanged(string value)
    {
        OnPropertyChanged(nameof(ResolvedDomainHint));
        OnPropertyChanged(nameof(PreviewInitials));
    }

    partial void OnAccountNameChanged(string value)
    {
        OnPropertyChanged(nameof(PreviewInitials));
    }

    partial void OnWebsiteDomainChanged(string value)
    {
        OnPropertyChanged(nameof(ResolvedDomainHint));
    }

    partial void OnCustomIconFileNameChanged(string value)
    {
        OnPropertyChanged(nameof(HasCustomIcon));
        OnPropertyChanged(nameof(ResolvedDomainHint));
    }

    partial void OnPendingCustomIconSourcePathChanged(string value)
    {
        OnPropertyChanged(nameof(HasCustomIcon));
        OnPropertyChanged(nameof(ResolvedDomainHint));
    }

    partial void OnClearCustomIconRequestedChanged(bool value)
    {
        OnPropertyChanged(nameof(HasCustomIcon));
        OnPropertyChanged(nameof(ResolvedDomainHint));
    }

    partial void OnPreviewIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasPreviewIconBitmap));
    }

    partial void OnAccentHexChanged(string value)
    {
        OnPropertyChanged(nameof(PreviewAccentBrush));
        OnPropertyChanged(nameof(PreviewAccentSoftBrush));
    }

    partial void OnTypeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsTotpSelected));
        OnPropertyChanged(nameof(IsHotpSelected));
        UpdatePreview();
    }

    partial void OnSecretBase32Changed(string value) => UpdatePreview();
    partial void OnAlgorithmIndexChanged(int value) => UpdatePreview();
    partial void OnDigitsIndexChanged(int value) => UpdatePreview();
    partial void OnPeriodTextChanged(string value) => UpdatePreview();
    partial void OnCounterTextChanged(string value) => UpdatePreview();

    public void UpdatePreview()
    {
        var normalized = Base32Codec.Normalize(SecretBase32);
        if (!Base32Codec.IsValid(normalized))
        {
            LivePreviewCode = "--- ---";
            return;
        }

        try
        {
            var digits = IndexToDigits(DigitsIndex);
            var alg = AlgorithmIndex switch
            {
                1 => OtpAlgorithm.Sha256,
                2 => OtpAlgorithm.Sha512,
                _ => OtpAlgorithm.Sha1
            };
            var period = int.TryParse(PeriodText, out var p) && p is >= 5 and <= 300 ? p : 30;
            var counter = long.TryParse(CounterText, out var c) && c >= 0 ? c : 0;
            var secret = Base32Codec.Decode(normalized);

            var raw = TypeIndex == 1
                ? OtpEngine.ComputeHotp(secret, counter, digits, alg)
                : OtpEngine.ComputeTotp(secret, DateTimeOffset.UtcNow, period, digits, alg);

            LivePreviewCode = OtpEngine.FormatCode(raw);
        }
        catch
        {
            LivePreviewCode = "--- ---";
        }
    }
}
