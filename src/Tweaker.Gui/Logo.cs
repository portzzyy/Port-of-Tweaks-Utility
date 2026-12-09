using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tweaker.Gui;

/// <summary>
/// The "Port" wordmark with a chimney and smoke rising from the "o" (the user's PortOS sketch, redrawn as vectors).
/// Built from real font outlines, so the chimney lands on the "o" exactly at any size.
/// </summary>
public static class Logo
{
    // Design space for the smoke: chimney cap spans x 61..83, its bottom edge is y = 78.
    private const string SmokeOutline =
        "M 78,70 L 78,52 C 78,42 72,36 66,38 C 64,27 53,21 45,26 C 38,19 26,22 25,32 " +
        "C 15,32 9,42 15,50 C 11,58 19,66 28,62 C 33,64 38,63 42,60 L 54,60 C 60,60 63,63 64,70";
    private const string SmokeSwirl = "M 33,47 C 29,40 36,34 44,37 C 50,32 59,36 60,43 C 65,41 71,45 71,52 L 71,70";
    private const string Cap = "M 60,69 L 84,69 L 84,79 L 60,79 Z";

    // Small-icon smoke: one solid puff on a short stem. Outlines and swirls turn to noise at 16-48 px.
    private const string SmokePuff =
        "M 66,38 C 64,27 53,21 45,26 C 38,19 26,22 25,32 C 15,32 9,42 15,50 C 11,58 19,66 28,62 " +
        "C 33,64 38,63 42,60 L 54,60 C 62,60 70,58 74,52 C 80,46 74,38 66,38 Z";
    private const string SmokeStem = "M 72,70 L 72,56";
    private const double CapCenterX = 72, CapBottomY = 79, CapWidth = 24;

    /// <summary>Full wordmark: "Port" with smoke rising from the "o".</summary>
    public static Drawing CreateDrawing(Brush ink, double fontSize = 100) => Build(ink, fontSize, markOnly: false);

    /// <summary>Small-size version: bold "Port" and a solid smoke puff, so it still reads in the taskbar.</summary>
    public static Drawing CreateMark(Brush ink, double fontSize = 100) => Build(ink, fontSize, markOnly: true);

    /// <summary>Icons at or below this size use the bold small-size version.</summary>
    public const int MarkMaxSize = 48;

    private static Drawing Build(Brush ink, double fontSize, bool markOnly)
    {
        // The small version is bold so the letters survive at 16 px.
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
            markOnly ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        FormattedText Text(string s) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, fontSize, ink, 1.0);

        var oLeft = Text("P").WidthIncludingTrailingWhitespace;
        var word = Text("Port").BuildGeometry(new Point(0, 0));
        var o = Text("o").BuildGeometry(new Point(oLeft, 0)).Bounds;

        // Chimney cap is about half as wide as the "o", centred on it, sunk slightly into its top.
        var scale = o.Width * 0.52 / CapWidth;
        var place = new TransformGroup();
        place.Children.Add(new TranslateTransform(-CapCenterX, -CapBottomY));
        place.Children.Add(new ScaleTransform(scale, scale));
        place.Children.Add(new TranslateTransform(o.Left + o.Width / 2, o.Top + o.Height * 0.07));

        var smoke = PathGeometry.CreateFromGeometry(Geometry.Parse(markOnly ? SmokeStem : SmokeOutline + " " + SmokeSwirl));
        smoke.Transform = place;
        var cap = PathGeometry.CreateFromGeometry(Geometry.Parse(Cap));
        cap.Transform = place;

        var pen = new Pen(ink, (markOnly ? 7.0 : 3.6) * scale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(ink, null, word));
        group.Children.Add(new GeometryDrawing(null, pen, smoke));
        if (markOnly)
        {
            var puff = PathGeometry.CreateFromGeometry(Geometry.Parse(SmokePuff));
            puff.Transform = place;
            group.Children.Add(new GeometryDrawing(ink, null, puff));
        }
        group.Children.Add(new GeometryDrawing(ink, null, cap));
        group.Freeze();
        return group;
    }

    public static DrawingImage CreateImage(Brush ink)
    {
        var img = new DrawingImage(CreateDrawing(ink));
        img.Freeze();
        return img;
    }

    /// <summary>Square icon: the logo centred on the app's dark background with rounded corners.</summary>
    public static BitmapSource RenderIcon(int size)
    {
        var bg = new SolidColorBrush(Color.FromRgb(0x13, 0x16, 0x1B));
        var ink = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF7));
        var logo = size <= MarkMaxSize ? CreateMark(ink) : CreateDrawing(ink);
        var b = logo.Bounds;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var radius = size * 0.2;
            dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, size, size), radius, radius);
            // The small version is a wide word in a square: use almost the full width so the letters stay legible.
            var padX = size <= MarkMaxSize ? size * 0.03 : size * 0.1;
            var padY = size <= MarkMaxSize ? size * 0.06 : size * 0.1;
            var fit = Math.Min((size - 2 * padX) / b.Width, (size - 2 * padY) / b.Height);
            dc.PushTransform(new TranslateTransform((size - b.Width * fit) / 2 - b.Left * fit, (size - b.Height * fit) / 2 - b.Top * fit));
            dc.PushTransform(new ScaleTransform(fit, fit));
            dc.DrawDrawing(logo);
            dc.Pop();
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Writes a multi-size .ico (PNG-compressed entries, supported since Windows Vista).</summary>
    public static void WriteIco(string path) => File.WriteAllBytes(path, BuildIco());

    /// <summary>Window/taskbar icon with every size, so Windows picks the simplified mark when it's small.</summary>
    public static BitmapFrame CreateWindowIcon() =>
        BitmapFrame.Create(new MemoryStream(BuildIco()), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    public static byte[] BuildIco()
    {
        int[] sizes = [16, 24, 32, 48, 64, 128, 256];
        var images = sizes.Select(s =>
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(RenderIcon(s)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }).ToList();

        using var ms2 = new MemoryStream();
        using var w = new BinaryWriter(ms2);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(images[i].Length);
            w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) w.Write(img);
        w.Flush();
        return ms2.ToArray();
    }
}
