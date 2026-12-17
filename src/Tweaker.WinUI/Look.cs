using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tweaker.Core;
using Tweaker.Probes;
using Windows.Graphics.Imaging;

namespace Tweaker.WinUI;

/// <summary>Background picture and corner shape.</summary>
public sealed partial class MainWindow
{
    private const long LargestPicture = 25 * 1024 * 1024;

    private static async Task<BitmapImage> ReadPictureAsync(string path)
    {
        if (new FileInfo(path).Length > LargestPicture) throw new InvalidOperationException("Pick a picture under 25 MB.");
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(path)).AsRandomAccessStream();
        var image = new BitmapImage { DecodePixelWidth = 2560 };
        await image.SetSourceAsync(stream);
        return image;
    }

    private async Task ShowPictureAsync()
    {
        BitmapImage? image = null;
        if (_settings.BackgroundPicture)
            try { image = await ReadPictureAsync(UserSettings.PictureFile); }
            catch (Exception ex) { using var log = new FileLog(); log.Write($"ERROR winui background picture: {ex.Message}"); }
        Picture.Source = image;
        Picture.Visibility = Shade.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        Shade.Opacity = Math.Clamp(_settings.PictureDim, 30, 95) / 100.0;

        var art = image is null && _settings.IconArt;
        Art.Source = art ? await ArtAsync() : null;

        // The side menu and the frames round each group turn clear, or they would hide what is behind them.
        var theme = (ResourceDictionary)Application.Current.Resources.ThemeDictionaries[_settings.DarkMode ? "Dark" : "Light"];
        foreach (var key in new[] { "PortFrameBrush", "NavigationViewDefaultPaneBackground", "NavigationViewExpandedPaneBackground" })
        {
            var brush = (SolidColorBrush)theme[key];
            var colour = brush.Color;
            colour.A = image is null && !art ? (byte)255 : (byte)0;
            brush.Color = colour;
        }
    }

    /// <summary>The line art comes off-white; on a light window it is drawn charcoal instead.</summary>
    private async Task<ImageSource?> ArtAsync()
    {
        try
        {
            using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "art.png")).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input);
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var px = data.DetachPixelData();
            if (!_settings.DarkMode)
                for (var i = 0; i < px.Length; i += 4)
                    px[i] = px[i + 1] = px[i + 2] = (byte)(px[i + 3] * 36 / 255);
            var art = new WriteableBitmap((int)decoder.PixelWidth, (int)decoder.PixelHeight);
            px.CopyTo(art.PixelBuffer);
            return art;
        }
        catch (Exception ex)
        {
            using var log = new FileLog();
            log.Write($"ERROR winui background art: {ex.Message}");
            return null;
        }
    }

    private async Task ChoosePictureAsync()
    {
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
        foreach (var type in new[] { ".png", ".jpg", ".jpeg", ".bmp" }) picker.FileTypeFilter.Add(type);
        if (await picker.PickSingleFileAsync() is not { } file) return;
        try
        {
            await ReadPictureAsync(file.Path); // refuse anything that isn't a picture before keeping it
            Directory.CreateDirectory(Core.Product.DataFolder);
            File.Copy(file.Path, UserSettings.PictureFile, overwrite: true);
        }
        catch (Exception ex) { Show(InfoBarSeverity.Warning, "Couldn't use that picture", ex.Message); return; }
        _settings.BackgroundPicture = true;
        _settings.Save();
        await ShowPictureAsync();
        ShowPage();
    }

    private void AddLookOption()
    {
        var text = new StackPanel { Spacing = 8 };
        text.Children.Add(Line("Background picture", "BodyStrongTextBlockStyle"));
        text.Children.Add(Line("Your own picture behind the app."));
        var buttons = Row(new Button { Content = "Choose a picture" });
        ((Button)buttons.Children[0]).Click += async (_, _) => await ChoosePictureAsync();
        if (_settings.BackgroundPicture)
        {
            var remove = new Button { Content = "Remove" };
            remove.Click += async (_, _) =>
            {
                _settings.BackgroundPicture = false;
                _settings.Save();
                try { File.Delete(UserSettings.PictureFile); } catch (Exception) { /* left behind, but no longer shown */ }
                await ShowPictureAsync();
                ShowPage();
            };
            buttons.Children.Add(remove);
        }
        text.Children.Add(buttons);
        if (_settings.BackgroundPicture)
        {
            var dim = new Slider { Header = "Dim the picture", Minimum = 30, Maximum = 95, StepFrequency = 5, Value = _settings.PictureDim };
            dim.ValueChanged += (_, e) =>
            {
                _settings.PictureDim = (int)e.NewValue;
                Shade.Opacity = e.NewValue / 100;
                _settings.Save();
            };
            text.Children.Add(dim);
        }
        List.Items.Add(Card(text, null));
        AddOption("Port artwork", "The icon's line art, faint behind the pages.",
            Switch(_settings.IconArt, "Port artwork", async () => { _settings.IconArt = !_settings.IconArt; _settings.Save(); await ShowPictureAsync(); }));
        AddOption("Square corners", "Sharp edges instead of rounded ones. The app restarts to apply it.",
            Switch(_settings.SquareCorners, "Square corners", () =>
            {
                if (!_busy) { _settings.SquareCorners = !_settings.SquareCorners; SaveAccent(_settings.Accent); } // saves and restarts
                return Task.CompletedTask;
            }));
    }
}