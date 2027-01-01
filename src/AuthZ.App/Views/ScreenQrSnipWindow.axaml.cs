using System.Drawing;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AuthZ.Core.Qr;
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;

namespace AuthZ.App.Views;

public partial class ScreenQrSnipWindow : Window
{
    private readonly PixelRect _monitorBounds;
    private readonly Action<Rectangle?> _onCompleted;
    private AvaloniaBitmap? _monitorBitmap;
    private bool _isDragging;
    private Avalonia.Point _dragStart;
    private Avalonia.Point _dragCurrent;

    public ScreenQrSnipWindow() : this(default, [], string.Empty, _ => { })
    {
    }

    public ScreenQrSnipWindow(
        PixelRect monitorBounds,
        byte[] monitorPngBytes,
        string hintMessage,
        Action<Rectangle?> onCompleted)
    {
        _monitorBounds = monitorBounds;
        _onCompleted = onCompleted;

        InitializeComponent();

        if (!string.IsNullOrWhiteSpace(hintMessage))
        {
            HintText.Text = hintMessage;
        }

        if (monitorPngBytes.Length > 0)
        {
            using var ms = new MemoryStream(monitorPngBytes);
            _monitorBitmap = new AvaloniaBitmap(ms);
            ScreenshotImage.Source = _monitorBitmap;
        }

        Opened += OnSnipWindowOpened;
        SizeChanged += (_, _) => UpdateFullScrimSize();
        KeyDown += OnSnipKeyDown;
        Closed += (_, _) =>
        {
            _monitorBitmap?.Dispose();
            _monitorBitmap = null;
            // Pastikan SelectRegionAsync tidak pernah hang jika jendela snip ditutup via Alt+F4 / sistem
            _onCompleted(null);
        };
    }

    public static async Task<Rectangle?> SelectRegionAsync(
        Window owner,
        CapturedScreen captured,
        string hintMessage)
    {
        var tcs = new TaskCompletionSource<Rectangle?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var windows = new List<ScreenQrSnipWindow>();
        var finished = 0;

        void Complete(Rectangle? result)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                foreach (var win in windows)
                {
                    try
                    {
                        win.Close();
                    }
                    catch
                    {
                        // Abaikan jika jendela sudah tertutup
                    }
                }

                tcs.TrySetResult(result);
            });
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var screens = owner.Screens.All;
            if (screens.Count > 0)
            {
                ScreenQrSnipWindow? primaryWin = null;
                foreach (var screen in screens)
                {
                    var bounds = screen.Bounds;
                    var png = captured.CropRegionAsPngBytes(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    if (png is null || png.Length == 0)
                    {
                        continue;
                    }

                    var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
                    var win = new ScreenQrSnipWindow(bounds, png, hintMessage, Complete)
                    {
                        Position = new PixelPoint(bounds.X, bounds.Y),
                        Width = bounds.Width / scaling,
                        Height = bounds.Height / scaling
                    };

                    windows.Add(win);
                    if (screen.IsPrimary)
                    {
                        primaryWin = win;
                    }
                }

                if (windows.Count == 0)
                {
                    Complete(null);
                    return;
                }

                foreach (var win in windows)
                {
                    win.Show();
                }

                (primaryWin ?? windows[0]).Activate();
            }
            else
            {
                var bounds = new PixelRect(captured.VirtualLeft, captured.VirtualTop, captured.VirtualWidth, captured.VirtualHeight);
                var png = captured.CropRegionAsPngBytes(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                if (png is null || png.Length == 0)
                {
                    Complete(null);
                    return;
                }

                var win = new ScreenQrSnipWindow(bounds, png, hintMessage, Complete)
                {
                    Position = new PixelPoint(bounds.X, bounds.Y),
                    Width = bounds.Width,
                    Height = bounds.Height
                };
                windows.Add(win);
                win.Show();
                win.Activate();
            }
        });

        return await tcs.Task;
    }

    private void OnSnipWindowOpened(object? sender, EventArgs e)
    {
        // Paksa posisi dan ukuran fisik eksak pada monitor target (aman untuk mixed-DPI multi-monitor)
        if (OperatingSystem.IsWindows() && _monitorBounds.Width > 0 && _monitorBounds.Height > 0)
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(
                    hwnd,
                    HwndTopMost,
                    _monitorBounds.X,
                    _monitorBounds.Y,
                    _monitorBounds.Width,
                    _monitorBounds.Height,
                    SwpShowWindow);
            }
        }

        UpdateFullScrimSize();
    }

    private void UpdateFullScrimSize()
    {
        Canvas.SetLeft(FullScrim, 0);
        Canvas.SetTop(FullScrim, 0);
        FullScrim.Width = Math.Max(1, Bounds.Width);
        FullScrim.Height = Math.Max(1, Bounds.Height);
    }

    private void OnSnipKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _onCompleted(null);
        }
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        _onCompleted(null);
    }

    private void OverlayCanvas_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(OverlayCanvas).Properties;
        if (props.IsRightButtonPressed)
        {
            e.Handled = true;
            _onCompleted(null);
            return;
        }

        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        _isDragging = true;
        _dragStart = ClampToCanvas(e.GetPosition(OverlayCanvas));
        _dragCurrent = _dragStart;
        e.Pointer.Capture(OverlayCanvas);
        HintBar.IsVisible = false;
        UpdateSelectionVisuals();
        e.Handled = true;
    }

    private void OverlayCanvas_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _dragCurrent = ClampToCanvas(e.GetPosition(OverlayCanvas));
        UpdateSelectionVisuals();
        e.Handled = true;
    }

    private void OverlayCanvas_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        e.Pointer.Capture(null);
        _dragCurrent = ClampToCanvas(e.GetPosition(OverlayCanvas));

        var left = Math.Min(_dragStart.X, _dragCurrent.X);
        var top = Math.Min(_dragStart.Y, _dragCurrent.Y);
        var width = Math.Abs(_dragCurrent.X - _dragStart.X);
        var height = Math.Abs(_dragCurrent.Y - _dragStart.Y);

        var canvasW = Math.Max(1.0, Bounds.Width);
        var canvasH = Math.Max(1.0, Bounds.Height);
        var scaleX = _monitorBounds.Width / canvasW;
        var scaleY = _monitorBounds.Height / canvasH;

        var physX = _monitorBounds.X + (int)Math.Round(left * scaleX);
        var physY = _monitorBounds.Y + (int)Math.Round(top * scaleY);
        var physW = (int)Math.Round(width * scaleX);
        var physH = (int)Math.Round(height * scaleY);

        if (physW < 24 || physH < 24)
        {
            // Klik terlalu kecil: reset seleksi agar pengguna bisa drag ulang tanpa terputus
            FullScrim.IsVisible = true;
            TopScrim.IsVisible = false;
            BottomScrim.IsVisible = false;
            LeftScrim.IsVisible = false;
            RightScrim.IsVisible = false;
            SelectionFrame.IsVisible = false;
            SizeBadge.IsVisible = false;
            HintBar.IsVisible = true;
            return;
        }

        _onCompleted(new Rectangle(physX, physY, physW, physH));
        e.Handled = true;
    }

    private Avalonia.Point ClampToCanvas(Avalonia.Point pt)
    {
        var x = Math.Clamp(pt.X, 0, Math.Max(1, Bounds.Width));
        var y = Math.Clamp(pt.Y, 0, Math.Max(1, Bounds.Height));
        return new Avalonia.Point(x, y);
    }

    private void UpdateSelectionVisuals()
    {
        var canvasW = Math.Max(1.0, Bounds.Width);
        var canvasH = Math.Max(1.0, Bounds.Height);

        var left = Math.Min(_dragStart.X, _dragCurrent.X);
        var top = Math.Min(_dragStart.Y, _dragCurrent.Y);
        var width = Math.Abs(_dragCurrent.X - _dragStart.X);
        var height = Math.Abs(_dragCurrent.Y - _dragStart.Y);
        var right = left + width;
        var bottom = top + height;

        FullScrim.IsVisible = false;

        // Scrim 4 sisi mengelilingi area seleksi
        Canvas.SetLeft(TopScrim, 0);
        Canvas.SetTop(TopScrim, 0);
        TopScrim.Width = canvasW;
        TopScrim.Height = Math.Max(0, top);
        TopScrim.IsVisible = true;

        Canvas.SetLeft(BottomScrim, 0);
        Canvas.SetTop(BottomScrim, bottom);
        BottomScrim.Width = canvasW;
        BottomScrim.Height = Math.Max(0, canvasH - bottom);
        BottomScrim.IsVisible = true;

        Canvas.SetLeft(LeftScrim, 0);
        Canvas.SetTop(LeftScrim, top);
        LeftScrim.Width = Math.Max(0, left);
        LeftScrim.Height = Math.Max(0, height);
        LeftScrim.IsVisible = true;

        Canvas.SetLeft(RightScrim, right);
        Canvas.SetTop(RightScrim, top);
        RightScrim.Width = Math.Max(0, canvasW - right);
        RightScrim.Height = Math.Max(0, height);
        RightScrim.IsVisible = true;

        // Bingkai seleksi biru GitHub
        Canvas.SetLeft(SelectionFrame, left);
        Canvas.SetTop(SelectionFrame, top);
        SelectionFrame.Width = Math.Max(2, width);
        SelectionFrame.Height = Math.Max(2, height);
        SelectionFrame.IsVisible = true;

        // Label ukuran piksel fisik real-time
        var scaleX = _monitorBounds.Width / canvasW;
        var scaleY = _monitorBounds.Height / canvasH;
        var physW = (int)Math.Round(width * scaleX);
        var physH = (int)Math.Round(height * scaleY);
        SizeBadgeText.Text = $"{physW} × {physH} px";

        var badgeX = Math.Clamp(left, 8, Math.Max(8, canvasW - 120));
        var badgeY = top >= 32 ? top - 28 : Math.Min(canvasH - 32, bottom + 8);
        Canvas.SetLeft(SizeBadge, badgeX);
        Canvas.SetTop(SizeBadge, badgeY);
        SizeBadge.IsVisible = width >= 8 && height >= 8;
    }

    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint SwpShowWindow = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}
