using System.Drawing;
using System.Drawing.Imaging;
using AuthZ.Core.Models;
using AuthZ.Core.Otp;
using AuthZ.Core.Qr;
using QRCoder;
using Xunit;

namespace AuthZ.Core.Tests;

public sealed class QrCodeServiceTests
{
    [Fact]
    public void TryDecodeFromBitmap_DecodesSmallQrOnClutteredDarkDesktopScreenshot()
    {
        const string payload = "otpauth://totp/GitHub:aozora@botsec.dev?secret=JBSWY3DPEHPK3PXP&issuer=GitHub";
        using var desktop = CreateClutteredDarkDesktopBitmap(1920, 1080);

        // Gambar QR kecil 190x190 di posisi off-center (menyerupai modal 2FA browser)
        using var qrBmp = RenderQrBitmap(payload, pixelsPerModule: 5, quietZone: true);
        using (var g = Graphics.FromImage(desktop))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(qrBmp, new Rectangle(1160, 410, 190, 190));
        }

        var ok = QrCodeService.TryDecodeFromBitmap(desktop, out var decoded);
        Assert.True(ok, "Expected QrCodeService to detect 190x190 QR inside cluttered 1920x1080 dark desktop.");
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void TryDecodeFromBitmap_DecodesTightlyCroppedQrWithoutQuietZone()
    {
        const string payload = "otpauth://totp/Cloudflare:ops@botsec.dev?secret=MZXW6YTBOI5W433N&issuer=Cloudflare";
        using var qrBmp = RenderQrBitmap(payload, pixelsPerModule: 6, quietZone: false);

        var ok = QrCodeService.TryDecodeFromBitmap(qrBmp, out var decoded);
        Assert.True(ok, "Expected QrCodeService to decode QR code even without white quiet zone.");
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void TryDecodeFromBitmap_DecodesDenseGoogleMigrationQrOnDesktop()
    {
        var accounts = new List<OtpAccount>
        {
            new() { Issuer = "GitHub", AccountName = "dev1@botsec.dev", SecretBase32 = "JBSWY3DPEHPK3PXP" },
            new() { Issuer = "Cloudflare", AccountName = "ops@botsec.dev", SecretBase32 = "MZXW6YTBOI5W433N" },
            new() { Issuer = "AWS", AccountName = "root@akz.team", SecretBase32 = "KRSXG5CTMVRXEZLU" },
            new() { Issuer = "Stripe", AccountName = "billing@botsec.dev", SecretBase32 = "NB2HI4DTHIXS653X" }
        };
        var migrationUri = GoogleMigrationParser.EncodeMigrationUri(accounts);

        using var desktop = CreateClutteredDarkDesktopBitmap(1920, 1080);
        using var qrBmp = RenderQrBitmap(migrationUri, pixelsPerModule: 4, quietZone: true);
        using (var g = Graphics.FromImage(desktop))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(qrBmp, new Rectangle(840, 360, 240, 240));
        }

        var ok = QrCodeService.TryDecodeFromBitmap(desktop, out var decoded);
        Assert.True(ok, "Expected QrCodeService to detect dense Google Migration QR on 1920x1080 desktop.");
        Assert.Equal(migrationUri, decoded);
    }

    [Fact]
    public void TryDecodeFromBitmap_PrioritizesOtpQrWhenMultipleQrsExist()
    {
        const string decoy = "https://example.com/download-mobile-app";
        const string otpPayload = "otpauth://totp/Proton:user@proton.me?secret=ONXW2ZJAMRQXIYJ2&issuer=Proton";

        using var desktop = CreateClutteredDarkDesktopBitmap(1920, 1080);
        using var decoyBmp = RenderQrBitmap(decoy, pixelsPerModule: 6, quietZone: true);
        using var otpBmp = RenderQrBitmap(otpPayload, pixelsPerModule: 5, quietZone: true);

        using (var g = Graphics.FromImage(desktop))
        {
            // Decoy lebih besar dan di kiri atas agar pembaca tunggal cenderung menemukannya duluan
            g.DrawImage(decoyBmp, new Rectangle(120, 120, 260, 260));
            g.DrawImage(otpBmp, new Rectangle(1320, 620, 210, 210));
        }

        var ok = QrCodeService.TryDecodeFromBitmap(desktop, out var decoded);
        Assert.True(ok, "Expected QrCodeService to find OTP QR when multiple QR codes exist.");
        Assert.Equal(otpPayload, decoded);
    }

    [Fact]
    public void TryDecodeFromBitmap_DecodesInvertedDarkModeQr()
    {
        const string payload = "otpauth://totp/Discord:player@example.com?secret=GEZDGNBVGY3TQOJQ&issuer=Discord";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var pngCode = new PngByteQRCode(data);
        // Modul putih di atas latar gelap (inverted)
        var png = pngCode.GetGraphic(6, [240, 246, 252, 255], [13, 17, 23, 255], drawQuietZones: true);

        using var ms = new MemoryStream(png);
        using var bmp = new Bitmap(ms);

        var ok = QrCodeService.TryDecodeFromBitmap(bmp, out var decoded);
        Assert.True(ok, "Expected QrCodeService to decode inverted (white-on-dark) QR code.");
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void TryDecodeFromBitmap_DecodesLowContrastQrOnDesktop()
    {
        const string payload = "otpauth://totp/Steam:gamer?secret=JBSWY3DPEHPK3PXP&issuer=Steam";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var pngCode = new PngByteQRCode(data);
        // Kontras rendah: abu-abu gelap di atas abu-abu terang
        var png = pngCode.GetGraphic(5, [75, 80, 90, 255], [200, 205, 210, 255], drawQuietZones: true);

        using var ms = new MemoryStream(png);
        using var qrBmp = new Bitmap(ms);
        using var desktop = CreateClutteredDarkDesktopBitmap(1920, 1080);
        using (var g = Graphics.FromImage(desktop))
        {
            g.DrawImage(qrBmp, new Rectangle(640, 520, 195, 195));
        }

        var ok = QrCodeService.TryDecodeFromBitmap(desktop, out var decoded);
        Assert.True(ok, "Expected QrCodeService to decode low-contrast QR on desktop.");
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void CapturedScreen_CropRegionHandlesNegativeVirtualMonitorOffsets()
    {
        const string payload = "otpauth://totp/MultiMon:left@botsec.dev?secret=KRSXG5CTMVRXEZLU&issuer=MultiMon";
        using var virtualBmp = CreateClutteredDarkDesktopBitmap(3840, 1080);
        using var qrBmp = RenderQrBitmap(payload, pixelsPerModule: 5, quietZone: true);
        using (var g = Graphics.FromImage(virtualBmp))
        {
            // Monitor kiri di koordinat lokal (400, 300) = koordinat virtual (-1520, 300)
            g.DrawImage(qrBmp, new Rectangle(400, 300, 200, 200));
        }

        using var captured = new CapturedScreen(new Bitmap(virtualBmp), virtualLeft: -1920, virtualTop: 0, virtualWidth: 3840, virtualHeight: 1080);
        using var crop = captured.CropRegion(-1520, 300, 200, 200, marginPx: 10);

        Assert.NotNull(crop);
        Assert.True(QrCodeService.TryDecodeFromBitmap(crop!, out var decoded));
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void TryCaptureVirtualScreen_SucceedsOnWindowsDesktop()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var ok = QrCodeService.TryCaptureVirtualScreen(out var captured, out var error);
        Assert.True(ok, $"Expected TryCaptureVirtualScreen to succeed on Windows, got error: {error}");
        Assert.NotNull(captured);
        using (captured!)
        {
            Assert.True(captured.VirtualWidth > 0);
            Assert.True(captured.VirtualHeight > 0);
            Assert.Equal(captured.VirtualWidth, captured.Image.Width);
            Assert.Equal(captured.VirtualHeight, captured.Image.Height);
        }
    }

    private static Bitmap RenderQrBitmap(string payload, int pixelsPerModule, bool quietZone)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var pngCode = new PngByteQRCode(data);
        var png = pngCode.GetGraphic(pixelsPerModule, [13, 17, 23, 255], [255, 255, 255, 255], drawQuietZones: quietZone);
        using var ms = new MemoryStream(png);
        using var tmp = new Bitmap(ms);
        return new Bitmap(tmp);
    }

    private static Bitmap CreateClutteredDarkDesktopBitmap(int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(13, 17, 23));

        using var panelBrush = new SolidBrush(Color.FromArgb(22, 27, 34));
        using var borderPen = new Pen(Color.FromArgb(48, 54, 61), 1);
        using var textBrush = new SolidBrush(Color.FromArgb(201, 209, 217));
        using var mutedBrush = new SolidBrush(Color.FromArgb(139, 148, 158));
        using var accentBrush = new SolidBrush(Color.FromArgb(88, 166, 255));
        using var font = new Font("Consolas", 12f);

        // Top browser chrome + sidebar + cards + dense UI text/stripes (creates realistic false finder patterns)
        g.FillRectangle(panelBrush, 0, 0, width, 64);
        g.FillRectangle(panelBrush, 0, 64, 280, height - 64);
        g.DrawLine(borderPen, 0, 64, width, 64);
        g.DrawLine(borderPen, 280, 64, 280, height);

        for (var y = 90; y < height - 60; y += 34)
        {
            g.DrawString("Two-Factor Authentication (2FA) Setup — Security & Account Recovery", font, textBrush, 320, y);
            g.DrawString("Settings > Security > Authenticator App [Enabled]", font, mutedBrush, 20, y);
            g.DrawRectangle(borderPen, 310, y - 4, 720, 26);
        }

        // Beberapa kotak ikon & tombol berkontras tinggi
        for (var i = 0; i < 12; i++)
        {
            var bx = 320 + (i * 120);
            g.FillRectangle(accentBrush, bx, 18, 92, 28);
            g.DrawRectangle(Pens.White, bx + 4, 22, 16, 16);
        }

        return bmp;
    }
}
