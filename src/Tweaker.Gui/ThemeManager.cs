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
    public static readonly string[] AccentPresets =
        ["#8B5CF6", "#3B82F6", "#06B6D4", "#14B8A6", "#22C55E", "#EAB308", "#F97316", "#EF4444", "#EC4899", "#6366F1"];

    public const string DefaultAccent = "#8B5CF6";

    public static event Action? Changed;

    public static bool IsDark { get; private set; } = true;

    public static void Apply(bool dark, string? accentHex)
    {
        IsDark = dark;
        var r = Application.Current.Resources;
        var accent = TryParse(accentHex) ?? TryParse(DefaultAccent)!.Value;

        void Set(string key, string hex) => r[key] = Frozen((Color)ColorConverter.ConvertFromString(hex));

        if (dark)
        {
            Set("Bg", "#0E1014"); Set("Sidebar", "#13161B"); Set("Card", "#191D24"); Set("CardHover", "#20252D");
            Set("Line", "#272C35"); Set("Text", "#E8EAF0"); Set("Muted", "#9AA2B1"); Set("Faint", "#6B7382");
            Set("Sev.Stop", "#F87171"); Set("Sev.Critical", "#FB923C"); Set("Sev.Warning", "#FACC15"); Set("Sev.Info", "#60A5FA"); Set("Sev.Ok", "#34D399");
        }
        else
        {
            // Darker severity colours so they stay readable on white.
            Set("Bg", "#F4F5F8"); Set("Sidebar", "#EBEDF2"); Set("Card", "#FFFFFF"); Set("CardHover", "#F0F1F5");
            Set("Line", "#D9DCE3"); Set("Text", "#1B1D23"); Set("Muted", "#555C69"); Set("Faint", "#848B98");
            Set("Sev.Stop", "#DC2626"); Set("Sev.Critical", "#EA580C"); Set("Sev.Warning", "#B45309"); Set("Sev.Info", "#2563EB"); Set("Sev.Ok", "#059669");
        }

        r["Accent"] = Frozen(accent);
        r["AccentHover"] = Frozen(Mix(accent, Colors.White, 0.18));
        r["AccentSoft"] = Frozen(dark ? Mix(accent, Color.FromRgb(0x0E, 0x10, 0x14), 0.78) : Mix(accent, Colors.White, 0.85));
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
