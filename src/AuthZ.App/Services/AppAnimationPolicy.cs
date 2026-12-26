using System.Runtime.InteropServices;

namespace AuthZ.App.Services;

// Kebijakan animasi: ForceSmoothAnimations (default true) meng-override flag Animation Effects Windows
public static class AppAnimationPolicy
{
    private const uint SpiGetClientAreaAnimation = 0x1042;

    public static volatile bool ForceSmoothAnimations = true;
    public static volatile bool ReducedMotion = false;

    public static event Action? PolicyChanged;

    public static void Apply(bool forceSmoothAnimations, bool reducedMotion)
    {
        ForceSmoothAnimations = forceSmoothAnimations && !reducedMotion;
        ReducedMotion = reducedMotion;
        PolicyChanged?.Invoke();
    }

    public static bool ShouldAnimate()
    {
        if (ReducedMotion)
        {
            return false;
        }

        if (ForceSmoothAnimations)
        {
            return true;
        }

        return IsOsClientAreaAnimationEnabled();
    }

    private static bool IsOsClientAreaAnimationEnabled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            var enabled = true;
            if (SystemParametersInfoW(SpiGetClientAreaAnimation, 0, ref enabled, 0))
            {
                return enabled;
            }
        }
        catch
        {
            // Fallback aman jika P/Invoke dibatasi
        }

        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint uiAction,
        uint uiParam,
        [MarshalAs(UnmanagedType.Bool)] ref bool pvParam,
        uint fWinIni);
}
