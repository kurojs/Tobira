using System.Runtime.InteropServices;

namespace Tobira.Services;

/// <summary>Every font family Windows knows, including ones the user installed. "" means default.</summary>
internal static class InstalledFonts
{
    [StructLayout(LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
    }

    private delegate int Callback(in LogFont font, nint metric, uint type, nint param);

    [DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int EnumFontFamiliesExW(nint hdc, ref LogFont font, Callback callback, nint param, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

    public static string[] All()
    {
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var filter = new LogFont { CharSet = 1, FaceName = string.Empty };
        var hdc = GetDC(0);
        EnumFontFamiliesExW(hdc, ref filter, (in LogFont f, nint _, uint _, nint _) =>
        {
            if (!f.FaceName.StartsWith('@')) names.Add(f.FaceName);
            return 1;
        }, 0, 0);
        ReleaseDC(0, hdc);
        return [string.Empty, .. names];
    }
}

