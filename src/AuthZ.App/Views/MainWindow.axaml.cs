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
using AuthZ.App.ViewModels;
using AuthZ.Core.Models;

namespace AuthZ.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel? _vm;
    private bool _isRestoringState;
    private bool _isScanningScreen;
    private WindowState _windowStateBeforeScan = WindowState.Normal;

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
        }

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        PropertyChanged += OnWindowPropertyChanged;
        PointerPressed += (_, _) => _vm?.RecordUserActivity();
        KeyDown += OnGlobalKeyDown;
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
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Topmost = true;
            Activate();
            Topmost = false;
            _vm?.NotifySecondInstanceAttempt();
        });
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        RestoreWindowState();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        PersistWindowState();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized && !_isScanningScreen)
        {
            _vm?.HandleWindowMinimized();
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

        var state = new WindowStateModel
        {
            X = Position.X,
            Y = Position.Y,
            Width = Width,
            Height = Height,
            IsMaximized = WindowState == WindowState.Maximized
        };
        _vm.SaveWindowState(state);
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e)
    {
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
        _vm?.RecordUserActivity();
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

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && !_vm.IsVaultLocked)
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
