using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AuthZ.App.ViewModels;
using AuthZ.Core.Models;

namespace AuthZ.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel? _vm;
    private bool _isRestoringState;
    private bool _isScanningScreen;
    private WindowState _windowStateBeforeScan = WindowState.Normal;

    // Simpan dimensi & posisi Normal terakhir agar menutup saat Maximized tidak menimpa ukuran normal
    private bool _hasNormalBounds;
    private int _lastNormalX;
    private int _lastNormalY;
    private double _lastNormalWidth = 1120;
    private double _lastNormalHeight = 740;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(MainWindowViewModel? vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;

        if (_vm is not null)
        {
            WireViewCallbacks(_vm);
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            _vm.LogEntries.CollectionChanged += OnLogEntriesCollectionChanged;
        }

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
        PositionChanged += OnWindowPositionChanged;
        PropertyChanged += OnWindowPropertyChanged;

        // Gunakan Tunneling + handledEventsToo agar klik tombol/ketikan di TextBox tetap mereset timer Auto-Lock
        AddHandler(PointerPressedEvent, (_, _) => _vm?.RecordUserActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => _vm?.RecordUserActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnGlobalKeyDown, RoutingStrategies.Tunnel);

        if (VaultCardsScrollViewer is not null)
        {
            VaultCardsScrollViewer.SizeChanged += (_, _) => UpdateResponsiveCardWidth();
        }
    }

    private void WireViewCallbacks(MainWindowViewModel vm)
    {
        vm.SetClipboardTextAsync = async text =>
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(text);
            }
        };

        vm.GetClipboardTextAsync = async () =>
        {
            if (Clipboard is null)
            {
                return null;
            }
            return await Clipboard.TryGetTextAsync();
        };

        vm.PickQrImageFileAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select QR Code Image",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Image Files") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.gif"] },
                    FilePickerFileTypes.All
                ]
            });

            return files.FirstOrDefault()?.TryGetLocalPath();
        };

        vm.PickCustomIconFileAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Custom Account Icon",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Icon & Image Files") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.ico", "*.bmp", "*.gif"] },
                    FilePickerFileTypes.All
                ]
            });

            return files.FirstOrDefault()?.TryGetLocalPath();
        };

        vm.PickSaveQrPngFileAsync = async suggestedName =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save QR Code PNG",
                SuggestedFileName = suggestedName,
                DefaultExtension = "png",
                FileTypeChoices =
                [
                    new FilePickerFileType("PNG Image") { Patterns = ["*.png"] }
                ]
            });

            return file?.TryGetLocalPath();
        };

        vm.PickSaveBackupFileAsync = async suggestedName =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Encrypted AuthZ Backup",
                SuggestedFileName = suggestedName,
                DefaultExtension = "authz",
                FileTypeChoices =
                [
                    new FilePickerFileType("AuthZ Encrypted Backup") { Patterns = ["*.authz"] }
                ]
            });

            return file?.TryGetLocalPath();
        };

        vm.PickOpenBackupFileAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Restore Encrypted AuthZ Backup",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("AuthZ Encrypted Backup") { Patterns = ["*.authz"] },
                    FilePickerFileTypes.All
                ]
            });

            return files.FirstOrDefault()?.TryGetLocalPath();
        };

        vm.SetWindowHiddenForScanAsync = async hide =>
        {
            if (hide)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _isScanningScreen = true;
                    _windowStateBeforeScan = WindowState;

                    var hwnd = OperatingSystem.IsWindows() ? (TryGetPlatformHandle()?.Handle ?? IntPtr.Zero) : IntPtr.Zero;
                    if (hwnd != IntPtr.Zero)
                    {
                        ShowWindow(hwnd, SwHide);
                    }
                    else
                    {
                        Hide();
                    }
                });

                // Tunggu DWM selesai komposisi ulang desktop tanpa jendela AuthZ
                if (OperatingSystem.IsWindows())
                {
                    try { _ = DwmFlush(); } catch { }
                    await Task.Delay(140);
                    try { _ = DwmFlush(); } catch { }
                }
                else
                {
                    await Task.Delay(180);
                }
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var hwnd = OperatingSystem.IsWindows() ? (TryGetPlatformHandle()?.Handle ?? IntPtr.Zero) : IntPtr.Zero;
                    if (hwnd != IntPtr.Zero)
                    {
                        ShowWindow(hwnd, SwShow);
                    }
                    else
                    {
                        Show();
                    }

                    if (WindowState != _windowStateBeforeScan && _windowStateBeforeScan != WindowState.Minimized)
                    {
                        WindowState = _windowStateBeforeScan;
                    }

                    Opacity = 1;
                    Activate();
                    _isScanningScreen = false;
                });
            }
        };

        vm.SelectScreenQrRegionAsync = (captured, hintMessage) =>
            ScreenQrSnipWindow.SelectRegionAsync(this, captured, hintMessage);

        vm.RequestAppShutdown = () =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown();
                }
                else
                {
                    Close();
                }
            });
        };
    }

    public async Task CaptureShowcaseScreenshotsAsync(string outputDir)
    {
        if (_vm is null)
        {
            return;
        }

        Directory.CreateDirectory(outputDir);
        Width = 1120;
        Height = 740;
        await Task.Delay(1200);

        async Task SaveFrame(string fileName)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                InvalidateVisual();
                UpdateLayout();
            }, DispatcherPriority.Render);
            await Task.Delay(250);

            var w = Math.Max(1, (int)Math.Round(Bounds.Width));
            var h = Math.Max(1, (int)Math.Round(Bounds.Height));
            using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            rtb.Render(this);
            using var fs = File.Create(Path.Combine(outputDir, fileName));
            rtb.Save(fs);
        }

        // 1. Hero Vault (with live logs closed)
        _vm.ActiveTabIndex = 0;
        _vm.IsLogsPanelVisible = false;
        await SaveFrame("hero-vault.png");

        // 2. Vault + Live Logs open
        _vm.IsLogsPanelVisible = true;
        await SaveFrame("vault-active.png");

        // 3. Import & Backup tab
        _vm.IsLogsPanelVisible = false;
        _vm.ActiveTabIndex = 1;
        await SaveFrame("import-backup.png");

        // 4. Security & Settings tab
        _vm.ActiveTabIndex = 2;
        await SaveFrame("settings-security.png");

        // 5. About & Portable Updater modal over Vault
        _vm.ActiveTabIndex = 0;
        _vm.IsAboutModalOpen = true;
        await SaveFrame("about-updater.png");
    }

    public void BringToFrontFromSecondInstance()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var hwnd = OperatingSystem.IsWindows() ? (TryGetPlatformHandle()?.Handle ?? IntPtr.Zero) : IntPtr.Zero;
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, SwShow);
            }
            else
            {
                Show();
            }

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Opacity = 1;
            Topmost = true;
            Activate();
            Topmost = false;
            _vm?.NotifySecondInstanceAttempt();
        });
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        RestoreWindowState();
        SyncWindowStateToViewModel();
        UpdateResponsiveCardWidth();

        if (_vm?.IsVaultLocked == true)
        {
            FocusUnlockPassphraseBox();
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        _vm?.FlushPendingVaultSaveSync();
        PersistWindowState();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _vm.LogEntries.CollectionChanged -= OnLogEntriesCollectionChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsVaultLocked) && _vm.IsVaultLocked)
        {
            FocusUnlockPassphraseBox();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.CompactCards) ||
                 e.PropertyName == nameof(MainWindowViewModel.IsSidebarVisible))
        {
            Dispatcher.UIThread.Post(UpdateResponsiveCardWidth, DispatcherPriority.Background);
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsLogsPanelVisible) && _vm.IsLogsPanelVisible)
        {
            Dispatcher.UIThread.Post(() => LogsScrollViewer?.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    private void OnLogEntriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm?.IsLogsPanelVisible == true && e.Action == NotifyCollectionChangedAction.Add)
        {
            Dispatcher.UIThread.Post(() => LogsScrollViewer?.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    private void FocusUnlockPassphraseBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            UnlockPassphraseBox?.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        CaptureNormalBoundsIfApplicable();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            SyncWindowStateToViewModel();
            if (WindowState == WindowState.Minimized && !_isScanningScreen)
            {
                _vm?.HandleWindowMinimized();
            }
            else if (WindowState == WindowState.Normal)
            {
                CaptureNormalBoundsIfApplicable();
            }
        }
        else if (e.Property == WidthProperty || e.Property == HeightProperty || e.Property == BoundsProperty)
        {
            CaptureNormalBoundsIfApplicable();
        }
    }

    private void SyncWindowStateToViewModel()
    {
        if (_vm is not null)
        {
            _vm.IsWindowMaximized = WindowState == WindowState.Maximized;
        }
    }

    private void CaptureNormalBoundsIfApplicable()
    {
        if (_isRestoringState || WindowState != WindowState.Normal)
        {
            return;
        }

        if (double.IsNaN(Width) || double.IsNaN(Height) || Width < MinWidth || Height < MinHeight)
        {
            return;
        }

        _lastNormalX = Position.X;
        _lastNormalY = Position.Y;
        _lastNormalWidth = Width;
        _lastNormalHeight = Height;
        _hasNormalBounds = true;
    }

    private void UpdateResponsiveCardWidth()
    {
        if (_vm is null || VaultCardsScrollViewer is null)
        {
            return;
        }

        var viewportWidth = VaultCardsScrollViewer.Bounds.Width;
        if (viewportWidth <= 0)
        {
            return;
        }

        var compact = _vm.CompactCards;
        // Kurangi padding horizontal (16 kiri + 16 kanan) dan sedikit ruang scrollbar vertikal
        var available = Math.Max(260, viewportWidth - 44);
        var minCardWidth = compact ? 256.0 : 308.0;
        var gap = compact ? 8.0 : 12.0;

        var columns = Math.Max(1, (int)Math.Floor((available + gap) / (minCardWidth + gap)));
        var rawWidth = Math.Floor((available - ((columns - 1) * gap)) / columns);
        var maxCardWidth = compact ? 420.0 : 540.0;
        var finalWidth = Math.Clamp(rawWidth, minCardWidth, maxCardWidth);

        if (Math.Abs(_vm.CardWidth - finalWidth) >= 1.0)
        {
            _vm.CardWidth = finalWidth;
        }
    }

    private void RestoreWindowState()
    {
        if (_vm is null)
        {
            return;
        }

        var saved = _vm.LoadWindowState();
        if (saved is null)
        {
            CaptureNormalBoundsIfApplicable();
            return;
        }

        _isRestoringState = true;
        try
        {
            var width = Math.Clamp(saved.Width, MinWidth, 3840);
            var height = Math.Clamp(saved.Height, MinHeight, 2160);
            Width = width;
            Height = height;

            // Validasi posisi terhadap seluruh monitor aktif agar jendela tidak pernah hilang di luar layar
            var targetPoint = new PixelPoint(saved.X, saved.Y);
            var isVisibleOnAnyScreen = Screens.All.Any(screen =>
            {
                var area = screen.WorkingArea;
                return targetPoint.X >= area.X - 80 &&
                       targetPoint.X <= area.Right - 120 &&
                       targetPoint.Y >= area.Y - 20 &&
                       targetPoint.Y <= area.Bottom - 80;
            });

            if (isVisibleOnAnyScreen)
            {
                Position = targetPoint;
            }

            _lastNormalX = isVisibleOnAnyScreen ? targetPoint.X : Position.X;
            _lastNormalY = isVisibleOnAnyScreen ? targetPoint.Y : Position.Y;
            _lastNormalWidth = width;
            _lastNormalHeight = height;
            _hasNormalBounds = true;

            if (saved.IsMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }
        finally
        {
            _isRestoringState = false;
        }
    }

    private void PersistWindowState()
    {
        if (_vm is null || _isRestoringState)
        {
            return;
        }

        var isMaximized = WindowState == WindowState.Maximized;
        var useSavedNormal = (isMaximized || WindowState == WindowState.Minimized) && _hasNormalBounds;

        var state = new WindowStateModel
        {
            X = useSavedNormal ? _lastNormalX : Position.X,
            Y = useSavedNormal ? _lastNormalY : Position.Y,
            Width = useSavedNormal ? _lastNormalWidth : Width,
            Height = useSavedNormal ? _lastNormalHeight : Height,
            IsMaximized = isMaximized
        };
        _vm.SaveWindowState(state);
    }

    private static bool IsInteractiveTitleBarChild(object? source)
    {
        for (var current = source as Visual; current is not null; current = current.GetVisualParent())
        {
            if (current is Button or TextBox or ComboBox)
            {
                return true;
            }
        }

        return false;
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsInteractiveTitleBarChild(e.Source))
        {
            return;
        }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsInteractiveTitleBarChild(e.Source))
        {
            return;
        }

        ToggleMaximize();
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeRestore_Click(object? sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void UnlockPassphraseBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm?.UnlockVaultCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_vm.IsDeleteConfirmOpen) { _vm.CancelDeleteAccountCommand.Execute(null); e.Handled = true; return; }
            if (_vm.IsQrModalOpen) { _vm.CloseQrModalCommand.Execute(null); e.Handled = true; return; }
            if (_vm.IsAccountEditorOpen) { _vm.CloseAccountEditorModalCommand.Execute(null); e.Handled = true; return; }
            if (_vm.IsAboutModalOpen) { _vm.CloseAboutModalCommand.Execute(null); e.Handled = true; return; }
        }

        // Blokir shortcut global saat vault terkunci atau ada modal aktif
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && !_vm.IsVaultLocked && !_vm.HasAnyModalOpen)
        {
            switch (e.Key)
            {
                case Key.F:
                    _vm.ActiveTabIndex = 0;
                    SearchBox?.Focus();
                    SearchBox?.SelectAll();
                    e.Handled = true;
                    break;
                case Key.N:
                    _vm.OpenAddAccountModalCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.P:
                    _vm.TogglePrivacyModeCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.L when _vm.IsMasterLockEnabled:
                    _vm.LockVaultCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
    }

    private const int SwHide = 0;
    private const int SwShow = 5;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
