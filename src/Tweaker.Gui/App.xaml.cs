using System.Windows;
using System.Windows.Threading;
using Tweaker.Core;
using Tweaker.Probes;

namespace Tweaker.Gui;

public partial class App : Application
{
    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError("unhandled", e.ExceptionObject as Exception);
    }

    /// <summary>
    /// Converters are registered from code, before MainWindow.xaml loads, so the XAML references only
    /// resource keys and never this assembly's own types. That keeps WPF's second XAML compile pass
    /// out of the build (on SDK 10.0.404 it silently produced no MainWindow.baml).
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        // Admin helper mode: started by ProcessElevator with "runas" for exactly one catalog write. No window.
        if (e.Args is [Tweaker.Apply.ProcessElevator.Argument, var payload])
        {
            using var log = new FileLog();
            Environment.Exit(Tweaker.Apply.ProcessElevator.RunElevatedWrite(payload, log.Write));
        }
        if (e.Args is [Tweaker.Apply.Cleaner.HelperArgument, var ids, var resultFile])
        {
            using var log = new FileLog();
            Environment.Exit(Tweaker.Apply.Cleaner.RunElevatedHelper(ids, resultFile, log.Write));
        }
        if (e.Args is [Tweaker.Apply.ProcessElevator.RestorePointArgument, var desc])
        {
            using var log = new FileLog();
            Environment.Exit(Tweaker.Apply.ProcessElevator.RunRestorePoint(desc, log.Write));
        }

        Resources["PageVis"] = new PageVisibilityConverter();
        Resources["BoolVis"] = new BoolVisibilityConverter();
        Resources["CountVis"] = new CountVisibilityConverter();
        Resources["TextVis"] = new TextVisibilityConverter();
        Resources["InvertBool"] = InvertBool.Instance;
        Resources["EqualsConv"] = new EqualsConverter();
        Resources["LogoImage"] = Logo.CreateImage((System.Windows.Media.Brush)Resources["Text"]);
        var prefs = UserSettings.Load();
        ThemeManager.Apply(prefs.DarkMode, prefs.Accent);

        // Build helper: `PortOfTweaksUtil.exe --write-icon app.ico` regenerates the exe icon from the logo.
        if (e.Args is ["--write-icon", var icoPath])
        {
            Logo.WriteIco(icoPath);
            Environment.Exit(0);
        }
        base.OnStartup(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("dispatcher", e.Exception);
        var root = e.Exception;
        while (root.InnerException is not null) root = root.InnerException;

        // Read-only app: an unexpected error is reported, never silently swallowed, and nothing needs rolling back.
        MessageBox.Show(
            $"Something went wrong:\n\n{root.Message}\n\nNothing on your PC was changed. Details are in the log under %LOCALAPPDATA%\\{Product.FolderName}\\logs.",
            Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;

        // If the main window never opened, there's nothing left to show: exit instead of lingering invisibly.
        if (MainWindow is null || !MainWindow.IsLoaded) Shutdown(1);
    }

    private static void LogError(string kind, Exception? ex)
    {
        using var log = new FileLog();
        log.Write($"ERROR gui {kind}: {ex}");
    }
}
