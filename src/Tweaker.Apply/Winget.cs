using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Tweaker.Core.Apps;

namespace Tweaker.Apply;

/// <summary>
/// Installs and uninstalls apps from the curated list with winget (Microsoft's package manager), which downloads
/// from each publisher and checks the installer's hash. Every output line is streamed so the user sees what's happening.
/// </summary>
public sealed class Winget
{
    private readonly HashSet<string> _allowed;

    public Winget(IEnumerable<AppEntry> catalog) =>
        _allowed = catalog.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static string? ExePath()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(local) ? local : null;
    }

    public static bool IsAvailable => ExePath() is not null;

    /// <summary>Ids of installed packages that winget knows, from `winget export`.</summary>
    public HashSet<string> InstalledIds()
    {
        var exe = ExePath() ?? throw new InvalidOperationException("winget isn't installed. Get 'App Installer' from the Microsoft Store.");
        var file = Path.Combine(Path.GetTempPath(), $"potu-winget-{Guid.NewGuid():N}.json");
        try
        {
            Run(exe, ["export", "-o", file, "--accept-source-agreements", "--disable-interactivity"], _ => { }, TimeSpan.FromMinutes(2));
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(file)) return ids;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var src in doc.RootElement.GetProperty("Sources").EnumerateArray())
                foreach (var p in src.GetProperty("Packages").EnumerateArray())
                    if (p.GetProperty("PackageIdentifier").GetString() is { } id) ids.Add(id);
            return ids;
        }
        finally
        {
            try { File.Delete(file); } catch { /* temp file */ }
        }
    }

    /// <summary>Installer switches that replace the package's defaults. The Windows ADK would otherwise install every
    /// default tool; only the Performance Toolkit (xperf, WPR, WPA) is wanted.</summary>
    public static string? InstallerOverride(string id) =>
        id.Equals("Microsoft.WindowsADK", StringComparison.OrdinalIgnoreCase)
            ? "/quiet /norestart /features OptionId.WindowsPerformanceToolkit"
            : null;

    public int Install(string id, Action<string> output)
    {
        List<string> args = ["install", "--id", Check(id), "-e", "--source", "winget", "--silent",
            "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"];
        if (InstallerOverride(id) is { } custom) args.AddRange(["--override", custom]);
        return Run(ExePath()!, [.. args], output, TimeSpan.FromMinutes(30));
    }

    public int Uninstall(string id, Action<string> output) =>
        Run(ExePath()!, ["uninstall", "--id", Check(id), "-e", "--silent", "--accept-source-agreements", "--disable-interactivity"],
            output, TimeSpan.FromMinutes(15));

    private string Check(string id)
    {
        if (!AppCatalog.IsSafeId(id) || !_allowed.Contains(id)) throw new InvalidOperationException($"'{id}' isn't on the app list.");
        if (ExePath() is null) throw new InvalidOperationException("winget isn't installed. Get 'App Installer' from the Microsoft Store.");
        return id;
    }

    private static int Run(string exe, string[] args, Action<string> output, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start winget.");
        p.OutputDataReceived += (_, e) => { if (AppCatalog.CleanOutputLine(e.Data) is { } l) output(l); };
        p.ErrorDataReceived += (_, e) => { if (AppCatalog.CleanOutputLine(e.Data) is { } l) output(l); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(timeout)) { p.Kill(entireProcessTree: true); throw new TimeoutException("winget took too long and was stopped."); }
        p.WaitForExit();
        return p.ExitCode;
    }
}
