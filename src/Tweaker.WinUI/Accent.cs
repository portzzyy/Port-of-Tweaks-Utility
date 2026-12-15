using Microsoft.UI.Xaml;
using Tweaker.Core;

namespace Tweaker.WinUI;

/// <summary>
/// WinUI builds its accent brushes from these colour keys the first time it needs them and then keeps them,
/// so they have to be set before the window exists. Changing the accent later means restarting the app.
/// </summary>
internal static class Accent
{
    public static Windows.UI.Color Parse(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length != 6 || !int.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out var n))
            n = int.Parse(UserSettings.DefaultAccent[1..], System.Globalization.NumberStyles.HexNumber);
        return Windows.UI.Color.FromArgb(255, (byte)(n >> 16), (byte)(n >> 8), (byte)n);
    }

    public static void Apply(string hex)
    {
        var accent = Parse(hex);
        var r = Application.Current.Resources;
        r["SystemAccentColor"] = accent;
        // The icon's off-white can't be seen on a light window, so light mode uses the icon's charcoal instead.
        var port = string.Equals(hex, UserSettings.PortAccent, StringComparison.OrdinalIgnoreCase);
        for (var i = 1; port && i <= 3; i++)
        {
            r[$"SystemAccentColorLight{i}"] = accent;
            r[$"SystemAccentColorDark{i}"] = Parse("#22252B");
        }
        for (var i = 1; !port && i <= 3; i++)
        {
            r[$"SystemAccentColorLight{i}"] = Mix(accent, 255, i * 0.2);
            r[$"SystemAccentColorDark{i}"] = Mix(accent, 0, i * 0.2);
        }
    }

    private static Windows.UI.Color Mix(Windows.UI.Color a, byte toward, double amount) => Windows.UI.Color.FromArgb(255,
        (byte)(a.R + (toward - a.R) * amount), (byte)(a.G + (toward - a.G) * amount), (byte)(a.B + (toward - a.B) * amount));
}
