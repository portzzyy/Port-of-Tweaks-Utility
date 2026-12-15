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
        Accent.Apply(UserSettings.Load().Accent); // before any control is built
        _window = new MainWindow();
        _window.Activate();
    }
}
