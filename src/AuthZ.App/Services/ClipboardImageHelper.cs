using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AuthZ.App.Services;

// Helper pembaca gambar/teks dari Windows Clipboard secara native tanpa ketergantungan WinForms
public static class ClipboardImageHelper
{
    private const uint CfDib = 8;
    private const uint CfBitmap = 2;
    private const uint CfUnicodeText = 13;

    public static bool TryGetClipboardImageBytes(out byte[] pngBytes)
    {
        pngBytes = [];
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!OpenClipboard(IntPtr.Zero))
        {
            return false;
        }

        try
        {
            // Coba format PNG terdaftar di Windows Clipboard dulu
            var pngFormat = RegisterClipboardFormatW("PNG");
            if (pngFormat != 0 && IsClipboardFormatAvailable(pngFormat))
            {
                var hPng = GetClipboardData(pngFormat);
                if (hPng != IntPtr.Zero)
                {
                    var bytes = CopyGlobalMemory(hPng);
                    if (bytes is { Length: > 0 })
                    {
                        pngBytes = bytes;
                        return true;
                    }
                }
            }

            // Fallback ke CF_BITMAP
            if (IsClipboardFormatAvailable(CfBitmap))
            {
                var hBmp = GetClipboardData(CfBitmap);
                if (hBmp != IntPtr.Zero)
                {
                    using var bmp = Image.FromHbitmap(hBmp);
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    pngBytes = ms.ToArray();
                    return pngBytes.Length > 0;
                }
            }

            // Fallback ke CF_DIB (header BITMAPINFOHEADER -> rakit BMP di memori)
            if (IsClipboardFormatAvailable(CfDib))
            {
                var hDib = GetClipboardData(CfDib);
                if (hDib != IntPtr.Zero)
                {
                    var dibBytes = CopyGlobalMemory(hDib);
                    if (dibBytes is { Length: > 40 })
                    {
                        var bmpBytes = WrapDibAsBmp(dibBytes);
                        using var msIn = new MemoryStream(bmpBytes);
                        using var bmp = new Bitmap(msIn);
                        using var msOut = new MemoryStream();
                        bmp.Save(msOut, ImageFormat.Png);
                        pngBytes = msOut.ToArray();
                        return pngBytes.Length > 0;
                    }
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseClipboard();
        }
    }

    public static string? TryGetClipboardText()
    {
        if (!OperatingSystem.IsWindows() || !IsClipboardFormatAvailable(CfUnicodeText))
        {
            return null;
        }

        if (!OpenClipboard(IntPtr.Zero))
        {
            return null;
        }

        try
        {
            var handle = GetClipboardData(CfUnicodeText);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            var ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return Marshal.PtrToStringUni(ptr);
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static byte[]? CopyGlobalMemory(IntPtr hGlobal)
    {
        var size = (int)GlobalSize(hGlobal);
        if (size <= 0)
        {
            return null;
        }

        var ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new byte[size];
            Marshal.Copy(ptr, buffer, 0, size);
            return buffer;
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }
    }

    private static byte[] WrapDibAsBmp(byte[] dibBytes)
    {
        var headerSize = BitConverter.ToInt32(dibBytes, 0);
        var bpp = BitConverter.ToInt16(dibBytes, 14);
        var colorsUsed = BitConverter.ToInt32(dibBytes, 32);
        var paletteSize = bpp <= 8 ? ((colorsUsed == 0 ? (1 << bpp) : colorsUsed) * 4) : 0;
        var pixelOffset = 14 + headerSize + paletteSize;
        var fileSize = 14 + dibBytes.Length;

        var bmp = new byte[fileSize];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(fileSize).CopyTo(bmp, 2);
        BitConverter.GetBytes(pixelOffset).CopyTo(bmp, 10);
        Buffer.BlockCopy(dibBytes, 0, bmp, 14, dibBytes.Length);
        return bmp;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr hMem);
}
