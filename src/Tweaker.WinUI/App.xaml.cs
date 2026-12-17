using Microsoft.UI.Xaml;
using Tweaker.Core;
using Tweaker.Probes;

namespace Tweaker.WinUI;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            using var log = new FileLog();
            log.Write($"ERROR winui unhandled: {e.Exception}");
        };
    }

    /// <summary>Called before anything is drawn, so every card picks the square corners up.</summary>
    private void SquareCorners()
    {
        var square = new CornerRadius(0);
        Resources["ControlCornerRadius"] = Resources["OverlayCornerRadius"] = square;
        foreach (var name in new[] { "Dark", "Light" })
        {
            var theme = (ResourceDictionary)Resources.ThemeDictionaries[name];
            theme["PortCorner"] = theme["PortGroupCorner"] = square;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settings = UserSettings.Load(); // colours are set before any control is built
        Accent.Apply(settings.Accent);
        Palette.Apply(settings.Theme);
        if (settings.SquareCorners) SquareCorners();
        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception ex)
        {
            // A window that fails to build used to close with no explanation; leave the reason in the log.
            using var log = new FileLog();
            log.Write($"ERROR winui window failed to build: {ex}");
            throw;
        }
    }
}
