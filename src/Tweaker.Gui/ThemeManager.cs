using Tweaker.Core;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Tweaker.Gui;

/// <summary>
/// Dark/light mode and accent colour. Replaces the brush resources at the application level; every control
/// uses DynamicResource for them, so the whole window recolours instantly without a restart.
/// </summary>
public static class ThemeManager
{
    public static readonly string[] AccentPresets = Tweaker.Core.UserSettings.AccentPresets;

    public const string DefaultAccent = Tweaker.Core.UserSettings.DefaultAccent;

    public static event Action? Changed;

    public static bool IsDark { get; private set; } = true;

    public static void Apply(bool dark, string? accentHex)
    {
        IsDark = dark;
        var r = Application.Current.Resources;
        var accent = TryParse(accentHex) ?? TryParse(DefaultAccent)!.Value;

        void Set(string key, string hex) => r[key] = Frozen((Color)ColorConverter.ConvertFromString(hex));

        // Neutral surfaces and status colours from the Windows 11 (WinUI 3 / Fluent) palette, flattened to opaque colours.
        if (dark)
        {
            Set("Bg", "#202020"); Set("Sidebar", "#1C1C1C"); Set("Card", "#2B2B2B"); Set("CardHover", "#323232");
            Set("Line", "#393939"); Set("ControlStroke", "#9A9A9A"); Set("Text", "#FFFFFF"); Set("Muted", "#CCCCCC"); Set("Faint", "#9B9B9B");
            Set("Sev.Stop", "#FF99A4"); Set("Sev.Critical", "#FFA366"); Set("Sev.Warning", "#FCE100"); Set("Sev.Info", "#60CDFF"); Set("Sev.Ok", "#6CCB5F");
        }
        else
        {
            // Darker severity colours so they stay readable on white.
            Set("Bg", "#F3F3F3"); Set("Sidebar", "#EEEEEE"); Set("Card", "#FBFBFB"); Set("CardHover", "#F0F0F0");
            Set("Line", "#E5E5E5"); Set("ControlStroke", "#8A8A8A"); Set("Text", "#1B1B1B"); Set("Muted", "#5D5D5D"); Set("Faint", "#767676");
            Set("Sev.Stop", "#C42B1C"); Set("Sev.Critical", "#BC4B09"); Set("Sev.Warning", "#9D5D00"); Set("Sev.Info", "#005FB8"); Set("Sev.Ok", "#0F7B0F");
        }

        r["Accent"] = Frozen(accent);
        r["AccentHover"] = Frozen(Mix(accent, Colors.White, 0.18));
        r["AccentSoft"] = Frozen(dark ? Mix(accent, Color.FromRgb(0x20, 0x20, 0x20), 0.78) : Mix(accent, Colors.White, 0.85));
        r["LogoImage"] = Logo.CreateImage((Brush)r["Text"]);
        Changed?.Invoke();
    }

    public static Color? TryParse(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>Blends a toward b; amount 0 = a, 1 = b.</summary>
    public static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
