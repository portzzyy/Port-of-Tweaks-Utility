using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Tweaker.Apply;
using Tweaker.Core;
using Tweaker.Probes;

namespace Tweaker.WinUI;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Published as one file, the program runs from a temp folder. The app's own Data folder stays beside the exe,
        // and the Windows App SDK is told where its unpacked files are.
        UserSettings.StartingAccent = UserSettings.PortAccent;
        Product.AppFolder = Path.GetDirectoryName(Environment.ProcessPath)!;
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);

        // Admin helper mode: started by ProcessElevator with "runas" for exactly one job. No window.
        if (args is [ProcessElevator.Argument, var payload])
        {
            using var log = new FileLog();
            return ProcessElevator.RunElevatedWrite(payload, log.Write);
        }
        if (args is [Cleaner.HelperArgument, var ids, var resultFile])
        {
            using var log = new FileLog();
            return Cleaner.RunElevatedHelper(ids, resultFile, log.Write);
        }
        if (args is [ProcessElevator.RestorePointArgument, var description])
        {
            using var log = new FileLog();
            return ProcessElevator.RunRestorePoint(description, log.Write);
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
        return 0;
    }
}
