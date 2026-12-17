using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace Tweaker.WinUI;

/// <summary>
/// A theme is one background colour: boxes, lines, menu, title bar and icon are all shades of it, so they always match.
/// </summary>
internal static class Palette
{
    public static readonly (string Name, string Back)[] Presets =
    [
        ("Slate", "#2B2D31"), ("Midnight", "#172033"), ("Deep teal", "#10262B"),
        ("Plum", "#241C2E"), ("Charcoal", "#15171B"), ("Light", "#F3F3F5"),
    ];

    /// <summary>The current theme's box and line colours, for pop-ups that ignore the shared resources.</summary>
    public static SolidColorBrush Card { get; private set; } = new();
    public static SolidColorBrush Stroke { get; private set; } = new();

    public static bool IsLight(Color c) => Luma(c) >= 0.5;

    private static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

    /// <summary>Text must stay readable, so a middling colour is pushed darker or lighter.</summary>
    public static string Readable(string hex)
    {
        var c = Accent.Parse(hex);
        var luma = Luma(c);
        if (luma is > 0.24 and < 0.5) c = Mix(c, 0, 1 - 0.24 / luma);
        else if (luma is >= 0.5 and < 0.85) c = Mix(c, 255, (0.85 - luma) / (1 - luma));
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    public static Color CardOf(Color back) => IsLight(back) ? Mix(back, 255, 0.8) : Mix(back, 255, 0.045);

    /// <summary>Recolours the shared brushes. Call before any control is built.</summary>
    public static void Apply(string hex)
    {
        var back = Accent.Parse(hex);
        var light = IsLight(back);
        var card = CardOf(back);
        var line = light ? Mix(back, 0, 0.12) : Mix(back, 255, 0.13);
        var theme = (ResourceDictionary)Application.Current.Resources.ThemeDictionaries[light ? "Light" : "Dark"];
        void Set(string key, Color color) => ((SolidColorBrush)theme[key]).Color = color;
        Set("PortBackBrush", back);
        Set("PortFrameBrush", back);
        Set("PortCardBrush", card);
        Set("PortStrokeBrush", line);
        Card = (SolidColorBrush)theme["PortCardBrush"];
        Stroke = (SolidColorBrush)theme["PortStrokeBrush"];
        // Put these straight into the app's resources: as entries in the theme dictionaries, the built-in
        // controls ignored them and drop-down lists stayed dark grey.
        var shared = Application.Current.Resources;
        foreach (var key in new[] { "ExpanderHeaderBackground", "FlyoutPresenterBackground", "ComboBoxDropDownBackground",
                                    "ContentDialogBackground", "ContentDialogTopOverlay", "MenuFlyoutPresenterBackground", "ToolTipBackground" })
            shared[key] = Card;
        shared["ExpanderContentBackground"] = theme["PortBackBrush"];
        shared["ExpanderHeaderBorderBrush"] = shared["ExpanderContentBorderBrush"] = Stroke;
        Set("NavigationViewDefaultPaneBackground", back);
        Set("NavigationViewExpandedPaneBackground", back);
        Set("NavigationViewContentGridBorderBrush", line);
    }

    /// <summary>The app icon redrawn in the theme's colours, saved as a PNG and an ICO in the app's data folder.</summary>
    public static async Task<(string Png, string Ico)> IconAsync(string source, string hex, string folder)
    {
        var back = Accent.Parse(hex);
        var art = Accent.Parse(IsLight(back) ? "#22252B" : "#F2F3F7");
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(File.ReadAllBytes(source).AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var px = data.DetachPixelData();
        for (var i = 0; i < px.Length; i += 4)
        {
            // The original is off-white art (243) on charcoal (22); how bright a pixel is says how much of it is art.
            var t = Math.Clamp((px[i + 1] - 22) / 221.0, 0, 1);
            px[i] = (byte)(back.B + (art.B - back.B) * t);
            px[i + 1] = (byte)(back.G + (art.G - back.G) * t);
            px[i + 2] = (byte)(back.R + (art.R - back.R) * t);
        }
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            decoder.PixelWidth, decoder.PixelHeight, 96, 96, px);
        await encoder.FlushAsync();
        var png = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(png.AsBuffer(), (uint)png.Length, InputStreamOptions.None);

        Directory.CreateDirectory(folder);
        // A new name per colour: Windows caches an icon by its path.
        // Named from the parsed colour, never from the settings text, so it can't point outside the folder.
        var name = Path.Combine(folder, $"icon-{back.R:X2}{back.G:X2}{back.B:X2}");
        File.WriteAllBytes(name + ".png", png);
        using (var ico = new BinaryWriter(File.Create(name + ".ico")))
        {
            ico.Write((short)0); ico.Write((short)1); ico.Write((short)1);
            ico.Write((byte)decoder.PixelWidth); ico.Write((byte)decoder.PixelHeight);
            ico.Write((byte)0); ico.Write((byte)0); ico.Write((short)1); ico.Write((short)32);
            ico.Write(png.Length); ico.Write(22);
            ico.Write(png);
        }
        return (name + ".png", name + ".ico");
    }

    private static Color Mix(Color a, byte toward, double amount) => Color.FromArgb(255,
        (byte)(a.R + (toward - a.R) * amount), (byte)(a.G + (toward - a.G) * amount), (byte)(a.B + (toward - a.B) * amount));
}
