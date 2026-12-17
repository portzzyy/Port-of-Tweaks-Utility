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

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settings = UserSettings.Load(); // colours are set before any control is built
        Accent.Apply(settings.Accent);
        Palette.Apply(settings.Theme);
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
