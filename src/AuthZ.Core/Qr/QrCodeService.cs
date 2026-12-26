using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using QRCoder;
using ZXing;
using ZXing.Common;
using ZXing.Multi.QrCode;

namespace AuthZ.Core.Qr;

// Hasil tangkapan layar virtual desktop lengkap beserta koordinat fisik Win32
public sealed class CapturedScreen : IDisposable
{
    public Bitmap Image { get; }
    public int VirtualLeft { get; }
    public int VirtualTop { get; }
    public int VirtualWidth { get; }
    public int VirtualHeight { get; }

    public CapturedScreen(Bitmap image, int virtualLeft, int virtualTop, int virtualWidth, int virtualHeight)
    {
        Image = image;
        VirtualLeft = virtualLeft;
        VirtualTop = virtualTop;
        VirtualWidth = virtualWidth;
        VirtualHeight = virtualHeight;
    }

    public Bitmap? CropRegion(int virtualX, int virtualY, int width, int height, int marginPx = 0)
    {
        var localX = virtualX - VirtualLeft - marginPx;
        var localY = virtualY - VirtualTop - marginPx;
        var w = width + (marginPx * 2);
        var h = height + (marginPx * 2);

        var rect = Rectangle.Intersect(
            new Rectangle(localX, localY, w, h),
            new Rectangle(0, 0, Image.Width, Image.Height));

        if (rect.Width < 8 || rect.Height < 8)
        {
            return null;
        }

        return Image.Clone(rect, PixelFormat.Format32bppArgb);
    }

    public byte[]? CropRegionAsPngBytes(int virtualX, int virtualY, int width, int height)
    {
        using var crop = CropRegion(virtualX, virtualY, width, height, marginPx: 0);
        if (crop is null)
        {
            return null;
        }

        using var ms = new MemoryStream();
        crop.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    public void Dispose()
    {
        Image.Dispose();
    }
}

// Generator dan pemindai QR Code lokal (tanpa koneksi internet / layanan pihak ketiga)
public static class QrCodeService
{
    public static bool IsOtpPayload(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        return trimmed.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase);
    }

    public static byte[] GeneratePngBytes(string payload, int pixelsPerModule = 10)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new ArgumentException("QR payload cannot be empty.", nameof(payload));
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var pngCode = new PngByteQRCode(data);
        // Warna modul gelap #0d1117 di atas putih bersih #ffffff agar mudah dipindai kamera HP
        return pngCode.GetGraphic(pixelsPerModule, [13, 17, 23, 255], [255, 255, 255, 255], drawQuietZones: true);
    }

    public static bool TryDecodeFromFile(string imagePath, out string? decodedText, out string? error)
    {
        decodedText = null;
        error = null;

        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            error = "Selected image file does not exist.";
            return false;
        }

        try
        {
            using var bitmap = new Bitmap(imagePath);
            if (TryDecodeFromBitmap(bitmap, out decodedText))
            {
                return true;
            }

            error = "No readable QR code was found in the image.";
            return false;
        }
        catch (Exception ex)
        {
            error = $"Could not read image file: {ex.Message}";
            return false;
        }
    }

    public static bool TryDecodeFromImageBytes(byte[] imageBytes, out string? decodedText, out string? error)
    {
        decodedText = null;
        error = null;

        if (imageBytes.Length == 0)
        {
            error = "Image data is empty.";
            return false;
        }

        try
        {
            using var ms = new MemoryStream(imageBytes);
            using var bitmap = new Bitmap(ms);
            if (TryDecodeFromBitmap(bitmap, out decodedText))
            {
                return true;
            }

            error = "No readable QR code was found in the image.";
            return false;
        }
        catch (Exception ex)
        {
            error = $"Could not decode image bytes: {ex.Message}";
            return false;
        }
    }

    public static bool TryCaptureVirtualScreen(out CapturedScreen? captured, out string? error)
    {
        captured = null;
        error = null;

        if (!OperatingSystem.IsWindows())
        {
            error = "Screen capture QR scanning is only supported on Windows.";
            return false;
        }

        try
        {
            var left = GetSystemMetrics(SmXVirtualScreen);
            var top = GetSystemMetrics(SmYVirtualScreen);
            var width = GetSystemMetrics(SmCxVirtualScreen);
            var height = GetSystemMetrics(SmCyVirtualScreen);

            if (width <= 0 || height <= 0)
            {
                error = "Could not determine desktop screen bounds.";
                return false;
            }

            // Gunakan Format32bppRgb agar hasil BitBlt dari Desktop DC selalu opaque saat dirender/disimpan PNG
            var screenBmp = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            try
            {
                using var g = Graphics.FromImage(screenBmp);
                // Panggil Win32 BitBlt langsung dengan SRCCOPY | CAPTUREBLT karena Graphics.CopyFromScreen
                // menolak kombinasi enum CopyPixelOperation secara ketat (InvalidEnumArgumentException).
                if (!TryBitBltFromDesktop(g, left, top, width, height))
                {
                    g.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                }

                captured = new CapturedScreen(screenBmp, left, top, width, height);
                return true;
            }
            catch
            {
                screenBmp.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            error = $"Screen capture failed: {ex.Message}";
            return false;
        }
    }

    public static bool TryCaptureVirtualScreenAndDecode(out string? decodedText, out string? error)
    {
        decodedText = null;
        error = null;

        if (!TryCaptureVirtualScreen(out var captured, out error) || captured is null)
        {
            return false;
        }

        using (captured)
        {
            if (TryDecodeFromScreenBitmap(captured.Image, out decodedText, requireOtpPayload: false))
            {
                return true;
            }
        }

        error = "No QR code detected on screen. Make sure the QR code is clearly visible and unobstructed.";
        return false;
    }

    public static bool TryDecodeFromBitmap(Bitmap source, out string? decodedText)
    {
        return TryDecodeBitmapInternal(source, requireOtpPayload: false, out decodedText);
    }

    public static bool TryDecodeFromScreenBitmap(Bitmap screenBmp, out string? decodedText, bool requireOtpPayload = false)
    {
        return TryDecodeBitmapInternal(screenBmp, requireOtpPayload, out decodedText);
    }

    private static bool TryDecodeBitmapInternal(Bitmap source, bool requireOtpPayload, out string? decodedText)
    {
        decodedText = null;
        if (source.Width <= 0 || source.Height <= 0)
        {
            return false;
        }

        string? fallbackNonOtp = null;

        void ConsiderCandidates(IReadOnlyList<string> candidates, out string? otpMatch)
        {
            otpMatch = null;
            foreach (var c in candidates)
            {
                if (IsOtpPayload(c))
                {
                    otpMatch = c;
                    return;
                }
                fallbackNonOtp ??= c;
            }
        }

        var (bgra, width, height) = ExtractBgra32(source);
        var fullLuminance = new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);

        // 1. Coba deteksi langsung di seluruh gambar (multi-QR + Hybrid & GlobalHistogram + Inverted)
        var fullResults = DecodeAllFromLuminance(fullLuminance, tryInverted: true);
        ConsiderCandidates(fullResults, out var otpFound);
        if (otpFound is not null)
        {
            decodedText = otpFound;
            return true;
        }

        var isLargeImage = width >= 900 || height >= 700;

        // 2. Untuk gambar kecil/sedang (crop snip, file QR, clipboard crop):
        //    coba tambah quiet-zone putih dan upscale 2x/3x agar QR rapat/tanpa margin tetap terbaca
        if (!isLargeImage)
        {
            using var padded = CreateWhitePaddedBitmap(source, borderPx: 28);
            var paddedRes = DecodeAllFromBitmap(padded, tryInverted: true);
            ConsiderCandidates(paddedRes, out otpFound);
            if (otpFound is not null)
            {
                decodedText = otpFound;
                return true;
            }

            if (width <= 640 && height <= 640)
            {
                using var upscaledNearest = CreateScaledPaddedBitmap(source, scale: 2.0, borderPx: 24, InterpolationMode.NearestNeighbor);
                ConsiderCandidates(DecodeAllFromBitmap(upscaledNearest, tryInverted: true), out otpFound);
                if (otpFound is not null)
                {
                    decodedText = otpFound;
                    return true;
                }

                using var upscaledBicubic = CreateScaledPaddedBitmap(source, scale: 2.0, borderPx: 24, InterpolationMode.HighQualityBicubic);
                ConsiderCandidates(DecodeAllFromBitmap(upscaledBicubic, tryInverted: true), out otpFound);
                if (otpFound is not null)
                {
                    decodedText = otpFound;
                    return true;
                }
            }

            if (width < 260 && height < 260)
            {
                using var upscaled3x = CreateScaledPaddedBitmap(source, scale: 3.0, borderPx: 24, InterpolationMode.HighQualityBicubic);
                ConsiderCandidates(DecodeAllFromBitmap(upscaled3x, tryInverted: true), out otpFound);
                if (otpFound is not null)
                {
                    decodedText = otpFound;
                    return true;
                }
            }
        }
        else
        {
            // 3. Untuk screenshot penuh / gambar besar:
            //    pindai grid tile tumpang-tindih yang diurutkan berdasarkan kepadatan kontras/tepi (pola QR)
            if (TryScanOverlappingTiles(fullLuminance, bgra, width, height, tileSize: 580, step: 290, maxTiles: 48, out otpFound, ref fallbackNonOtp))
            {
                decodedText = otpFound;
                return true;
            }

            // Jika layar sangat besar (>1600px), coba tile lebih lebar untuk QR berukuran besar (~300-480px)
            if (width > 1600 || height > 1200)
            {
                if (TryScanOverlappingTiles(fullLuminance, bgra, width, height, tileSize: 960, step: 480, maxTiles: 16, out otpFound, ref fallbackNonOtp))
                {
                    decodedText = otpFound;
                    return true;
                }
            }

            // Tile rapat (360x360) + upscale 2x pada kandidat berkontras tertinggi untuk QR kecil/rapat (mis. migrasi Google Auth)
            if (TryScanSmallDenseCandidateTiles(source, bgra, width, height, out otpFound, ref fallbackNonOtp))
            {
                decodedText = otpFound;
                return true;
            }

            // 4. Fallback downscale untuk screenshot 4K dengan QR sangat besar
            if (width > 1600 || height > 1600)
            {
                var scale = Math.Min(1400.0 / width, 1400.0 / height);
                using var resized = CreateScaledPaddedBitmap(source, scale, borderPx: 0, InterpolationMode.HighQualityBicubic);
                ConsiderCandidates(DecodeAllFromBitmap(resized, tryInverted: true), out otpFound);
                if (otpFound is not null)
                {
                    decodedText = otpFound;
                    return true;
                }
            }
        }

        if (!requireOtpPayload && !string.IsNullOrWhiteSpace(fallbackNonOtp))
        {
            decodedText = fallbackNonOtp;
            return true;
        }

        return false;
    }

    private static bool TryScanOverlappingTiles(
        RGBLuminanceSource fullLuminance,
        byte[] bgra,
        int width,
        int height,
        int tileSize,
        int step,
        int maxTiles,
        out string? otpMatch,
        ref string? fallbackNonOtp)
    {
        otpMatch = null;
        var tiles = BuildScoredTiles(bgra, width, height, tileSize, step);

        var checkedCount = 0;
        foreach (var (rect, score) in tiles)
        {
            if (score <= 0)
            {
                break;
            }

            if (checkedCount++ >= maxTiles)
            {
                break;
            }

            var croppedLum = fullLuminance.crop(rect.X, rect.Y, rect.Width, rect.Height);
            var results = DecodeAllFromLuminance(croppedLum, tryInverted: true);
            foreach (var text in results)
            {
                if (IsOtpPayload(text))
                {
                    otpMatch = text;
                    return true;
                }
                fallbackNonOtp ??= text;
            }
        }

        return false;
    }

    private static bool TryScanSmallDenseCandidateTiles(
        Bitmap source,
        byte[] bgra,
        int width,
        int height,
        out string? otpMatch,
        ref string? fallbackNonOtp)
    {
        otpMatch = null;
        var tiles = BuildScoredTiles(bgra, width, height, tileSize: 360, step: 180);

        var checkedCount = 0;
        foreach (var (rect, score) in tiles)
        {
            if (score <= 0 || checkedCount++ >= 14)
            {
                break;
            }

            using var crop = source.Clone(rect, PixelFormat.Format32bppArgb);
            using var upscaled = CreateScaledPaddedBitmap(crop, scale: 2.0, borderPx: 16, InterpolationMode.HighQualityBicubic);
            var results = DecodeAllFromBitmap(upscaled, tryInverted: true);
            foreach (var text in results)
            {
                if (IsOtpPayload(text))
                {
                    otpMatch = text;
                    return true;
                }
                fallbackNonOtp ??= text;
            }
        }

        return false;
    }

    // Beri skor cepat per tile berdasarkan banyaknya transisi kontras tinggi hitam-putih (ciri khas pola QR)
    private static List<(Rectangle Rect, int Score)> BuildScoredTiles(
        byte[] bgra,
        int width,
        int height,
        int tileSize,
        int step)
    {
        var results = new List<(Rectangle Rect, int Score)>();
        var actualTileW = Math.Min(tileSize, width);
        var actualTileH = Math.Min(tileSize, height);

        var xs = BuildAxisStarts(width, actualTileW, step);
        var ys = BuildAxisStarts(height, actualTileH, step);

        foreach (var y in ys)
        {
            foreach (var x in xs)
            {
                var rect = new Rectangle(x, y, Math.Min(actualTileW, width - x), Math.Min(actualTileH, height - y));
                if (rect.Width < 96 || rect.Height < 96)
                {
                    continue;
                }

                var score = ScoreTileContrastTransitions(bgra, width, rect);
                results.Add((rect, score));
            }
        }

        results.Sort((a, b) => b.Score.CompareTo(a.Score));
        return results;
    }

    private static List<int> BuildAxisStarts(int totalLength, int tileLength, int step)
    {
        var starts = new List<int>();
        if (totalLength <= tileLength)
        {
            starts.Add(0);
            return starts;
        }

        for (var pos = 0; pos + tileLength < totalLength; pos += step)
        {
            starts.Add(pos);
        }

        var last = totalLength - tileLength;
        if (starts.Count == 0 || starts[^1] != last)
        {
            starts.Add(last);
        }

        return starts;
    }

    private static int ScoreTileContrastTransitions(byte[] bgra, int fullWidth, Rectangle rect)
    {
        const int sampleStep = 6;
        const int contrastThreshold = 48;
        var transitions = 0;
        var minLum = 255;
        var maxLum = 0;

        var maxY = rect.Bottom - sampleStep;
        var maxX = rect.Right - sampleStep;

        for (var y = rect.Top; y < maxY; y += sampleStep)
        {
            var rowOffset = y * fullWidth * 4;
            var prevLum = -1;
            for (var x = rect.Left; x < maxX; x += sampleStep)
            {
                var idx = rowOffset + (x * 4);
                var lum = (bgra[idx + 2] * 77 + bgra[idx + 1] * 150 + bgra[idx] * 29) >> 8;
                if (lum < minLum) minLum = lum;
                if (lum > maxLum) maxLum = lum;

                if (prevLum >= 0 && Math.Abs(lum - prevLum) >= contrastThreshold)
                {
                    transitions++;
                }
                prevLum = lum;
            }
        }

        // Tile yang datar (rentang kontras sangat rendah) dilewati
        if (transitions < 12 || (maxLum - minLum) < 50)
        {
            return 0;
        }

        return transitions;
    }

    private static List<string> DecodeAllFromBitmap(Bitmap bitmap, bool tryInverted)
    {
        var (bgra, w, h) = ExtractBgra32(bitmap);
        var luminance = new RGBLuminanceSource(bgra, w, h, RGBLuminanceSource.BitmapFormat.BGRA32);
        return DecodeAllFromLuminance(luminance, tryInverted);
    }

    private static List<string> DecodeAllFromLuminance(LuminanceSource luminance, bool tryInverted)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Collect(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var trimmed = text.Trim();
            if (seen.Add(trimmed))
            {
                found.Add(trimmed);
            }
        }

        var hints = new Dictionary<DecodeHintType, object>
        {
            [DecodeHintType.TRY_HARDER] = true,
            [DecodeHintType.ALSO_INVERTED] = true,
            [DecodeHintType.POSSIBLE_FORMATS] = new List<BarcodeFormat> { BarcodeFormat.QR_CODE }
        };

        var multiReader = new QRCodeMultiReader();

        // 1. Multi-QR dengan HybridBinarizer
        TryDecodeMultiWithBinarizer(multiReader, new HybridBinarizer(luminance), hints, Collect);
        if (found.Any(IsOtpPayload))
        {
            return found;
        }

        // 2. Multi-QR dengan GlobalHistogramBinarizer (efektif untuk QR di modal gelap / kontras rendah)
        TryDecodeMultiWithBinarizer(multiReader, new GlobalHistogramBinarizer(luminance), hints, Collect);
        if (found.Any(IsOtpPayload))
        {
            return found;
        }

        // 3. Fallback pembaca tunggal BarcodeReaderGeneric (mendukung AutoRotate)
        var singleReader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = tryInverted,
                PossibleFormats = [BarcodeFormat.QR_CODE]
            }
        };
        var singleRes = singleReader.Decode(luminance);
        Collect(singleRes?.Text);
        if (found.Any(IsOtpPayload))
        {
            return found;
        }

        // 4. Explicit inverted pass untuk QR mode gelap (modul putih di latar hitam) pada multi-reader
        if (tryInverted)
        {
            var invertedLum = luminance.invert();
            TryDecodeMultiWithBinarizer(multiReader, new HybridBinarizer(invertedLum), hints, Collect);
            if (!found.Any(IsOtpPayload))
            {
                TryDecodeMultiWithBinarizer(multiReader, new GlobalHistogramBinarizer(invertedLum), hints, Collect);
            }
        }

        return found;
    }

    private static void TryDecodeMultiWithBinarizer(
        QRCodeMultiReader reader,
        Binarizer binarizer,
        IDictionary<DecodeHintType, object> hints,
        Action<string?> collect)
    {
        try
        {
            var binaryBitmap = new BinaryBitmap(binarizer);
            var results = reader.decodeMultiple(binaryBitmap, hints);
            if (results is null)
            {
                return;
            }

            foreach (var res in results)
            {
                collect(res?.Text);
            }
        }
        catch
        {
            // ZXing dapat melempar exception internal pada citra ekstrem; abaikan agar strategi lain tetap dicoba
        }
    }

    private static (byte[] Bgra, int Width, int Height) ExtractBgra32(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        Bitmap? temp = null;
        var target = bitmap;

        if (bitmap.PixelFormat != PixelFormat.Format32bppArgb)
        {
            temp = bitmap.Clone(rect, PixelFormat.Format32bppArgb);
            target = temp;
        }

        try
        {
            var data = target.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var rowBytes = target.Width * 4;
                var bgra = new byte[rowBytes * target.Height];

                if (data.Stride == rowBytes)
                {
                    Marshal.Copy(data.Scan0, bgra, 0, bgra.Length);
                }
                else
                {
                    for (var y = 0; y < target.Height; y++)
                    {
                        var srcPtr = IntPtr.Add(data.Scan0, y * data.Stride);
                        Marshal.Copy(srcPtr, bgra, y * rowBytes, rowBytes);
                    }
                }

                return (bgra, target.Width, target.Height);
            }
            finally
            {
                target.UnlockBits(data);
            }
        }
        finally
        {
            temp?.Dispose();
        }
    }

    private static Bitmap CreateWhitePaddedBitmap(Bitmap source, int borderPx)
    {
        var w = source.Width + (borderPx * 2);
        var h = source.Height + (borderPx * 2);
        var padded = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(padded);
        g.Clear(Color.White);
        g.DrawImage(source, borderPx, borderPx, source.Width, source.Height);
        return padded;
    }

    private static Bitmap CreateScaledPaddedBitmap(Bitmap source, double scale, int borderPx, InterpolationMode mode)
    {
        var scaledW = Math.Max(32, (int)Math.Round(source.Width * scale));
        var scaledH = Math.Max(32, (int)Math.Round(source.Height * scale));
        var outBmp = new Bitmap(scaledW + (borderPx * 2), scaledH + (borderPx * 2), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.Clear(Color.White);
        g.InterpolationMode = mode;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(source, new Rectangle(borderPx, borderPx, scaledW, scaledH));
        return outBmp;
    }

    private static bool TryBitBltFromDesktop(Graphics destGraphics, int srcX, int srcY, int width, int height)
    {
        var desktopDc = GetDC(IntPtr.Zero);
        if (desktopDc == IntPtr.Zero)
        {
            return false;
        }

        var destHdc = IntPtr.Zero;
        try
        {
            destHdc = destGraphics.GetHdc();
            return BitBlt(destHdc, 0, 0, width, height, desktopDc, srcX, srcY, SrcCopy | CaptureBlt);
        }
        finally
        {
            if (destHdc != IntPtr.Zero)
            {
                destGraphics.ReleaseHdc(destHdc);
            }

            _ = ReleaseDC(IntPtr.Zero, desktopDc);
        }
    }

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const uint SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        IntPtr hdcSrc,
        int nXSrc,
        int nYSrc,
        uint dwRop);
}
