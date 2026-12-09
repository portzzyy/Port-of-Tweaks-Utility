using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Tweaker.Core;
using Tweaker.Core.Health;
using Tweaker.Core.Reporting;
using Tweaker.Probes;

namespace Tweaker.Cli;

/// <summary>
/// What happens when someone runs potu.exe with no arguments: no terminal knowledge needed.
/// Collects the read-only report, saves it as HTML in Documents\Port of Tweaks Util, opens it in the
/// default browser, and keeps the window open until a key is pressed.
/// </summary>
internal static class Interactive
{
#pragma warning disable SYSLIB1054 // DllImport keeps the project free of unsafe code
    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList([Out] uint[] processList, uint processCount);
#pragma warning restore SYSLIB1054

    /// <summary>True when this process owns its console window, i.e. it was started from Explorer, not a terminal.</summary>
    private static bool OwnsConsoleWindow()
    {
        try { return GetConsoleProcessList(new uint[2], 2) <= 1; }
        catch { return false; }
    }

    public static int Run()
    {
        var ownsWindow = OwnsConsoleWindow();
        try { Console.Title = $"{Product.Name} — PC health check"; } catch { /* no console title available */ }

        Console.WriteLine($"{Product.Name} — PC health check");
        Console.WriteLine("Read-only: this looks at your PC and changes nothing. No admin rights needed, nothing is sent online.");
        Console.WriteLine();
        Console.WriteLine("Checking hardware, drivers, displays and recent crashes. This usually takes 5–30 seconds...");

        int exit;
        using (var log = new FileLog())
        {
            log.Write("START interactive");
            var inv = InventoryCollector.Collect(log.Write);
            var health = HealthEngine.Evaluate(inv);

            var dir = AppPaths.ReportFolder();
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            var htmlPath = Path.Combine(dir, $"PoTU-report-{stamp}.html");
            File.WriteAllText(htmlPath, HtmlReport.Render(inv, health, Tweaker.Core.Tweaks.Journal.Changes(new Tweaker.Apply.FileJournalStore())), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, $"PoTU-report-{stamp}.json"), Json.Report(inv, health), new UTF8Encoding(false));
            log.Write($"WROTE {htmlPath}");

            Console.WriteLine();
            if (health.StabilityGate)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("Fix stability before tuning: crashes, hardware errors or a failing drive were found.");
                Console.ResetColor();
            }
            else
            {
                var count = health.Findings.Count(f => f.Severity <= Core.Model.Severity.Warning);
                Console.WriteLine(count == 0 ? "No problems found." : $"{count} thing(s) worth a look.");
            }
            Console.WriteLine($"Report saved to: {htmlPath}");

            // Opens a local file with the user's default browser. No URL, no network.
            try { Process.Start(new ProcessStartInfo(htmlPath) { UseShellExecute = true })?.Dispose(); }
            catch { Console.WriteLine("Couldn't open it automatically; open the file above in any browser."); }

            log.Write($"END interactive stabilityGate={health.StabilityGate}");
            exit = health.StabilityGate ? 3 : 0;
        }

        if (ownsWindow)
        {
            Console.WriteLine();
            Console.WriteLine("Press any key to close this window.");
            try { Console.ReadKey(intercept: true); } catch { /* input redirected */ }
        }
        return exit;
    }
}
