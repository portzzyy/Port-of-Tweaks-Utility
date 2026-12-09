using System.Diagnostics;
using System.Text.Json;
using Tweaker.Core.Tweaks;

namespace Tweaker.Probes;

/// <summary>One app (all its processes together) running in your session, with live CPU and memory use.</summary>
public sealed record RunningApp(
    string Name,
    string ProcessName,
    string? Path,
    int Instances,
    double CpuPercent,
    long MemoryBytes,
    string? Category,
    string? Note,
    bool IsProtected,
    IReadOnlyList<int> ProcessIds);

/// <summary>
/// Read-only snapshot of the apps running in the current user's session. Windows' own system processes are left out.
/// CPU is measured over a short sample, like Task Manager.
/// </summary>
public static class RunningApps
{
    // Windows shell and system processes that run in your session but aren't "apps".
    private static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "winlogon", "sihost", "taskhostw", "ctfmon", "fontdrvhost", "RuntimeBroker", "SearchHost",
        "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "smartscreen", "conhost", "dllhost", "svchost",
        "ApplicationFrameHost", "SystemSettings", "LockApp", "WidgetService", "Widgets", "backgroundTaskHost", "CompPkgSrv",
        "UserOOBEBroker", "SecurityHealthSystray", "PhoneExperienceHost", "CrossDeviceResume", "Idle", "System",
    };

    private sealed record Known(string Name, string Category, string? Note);

    private static readonly Lazy<Dictionary<string, Known>> KnownByProcess = new(LoadKnown);

    private static Dictionary<string, Known> LoadKnown()
    {
        var map = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
        using var stream = typeof(RunningApps).Assembly.GetManifestResourceStream("known-software.json");
        if (stream is null) return map;
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        foreach (var e in doc.RootElement.GetProperty("entries").EnumerateArray())
        {
            var k = new Known(e.GetProperty("name").GetString() ?? "", e.GetProperty("category").GetString() ?? "",
                e.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null);
            foreach (var p in e.GetProperty("processes").EnumerateArray())
                if (p.GetString() is { } name) map[name] = k;
        }
        return map;
    }

    public static List<RunningApp> Snapshot(TimeSpan sample)
    {
        var session = Process.GetCurrentProcess().SessionId;
        var self = Environment.ProcessId;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var procs = Process.GetProcesses().Where(p =>
        {
            try { return p.SessionId == session && p.Id != self && !SystemNames.Contains(p.ProcessName); }
            catch { return false; }
        }).ToList();

        TimeSpan Cpu(Process p) { try { return p.TotalProcessorTime; } catch { return TimeSpan.Zero; } }
        var before = procs.ToDictionary(p => p.Id, Cpu);
        var sw = Stopwatch.StartNew();
        Thread.Sleep(sample);
        var elapsed = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;

        var rows = new List<(Process P, string? Path, double Cpu, long Mem)>();
        foreach (var p in procs)
        {
            try
            {
                if (p.HasExited) continue;
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { /* elevated or protected process: no path */ }
                if (path is not null && path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) continue; // Windows component
                p.Refresh();
                var cpu = Math.Max(0, (Cpu(p) - before[p.Id]).TotalMilliseconds / elapsed * 100);
                rows.Add((p, path, cpu, p.WorkingSet64));
            }
            catch { /* exited while sampling */ }
        }

        var apps = rows
            .GroupBy(r => (r.P.ProcessName.ToLowerInvariant(), r.Path?.ToLowerInvariant()))
            .Select(g =>
            {
                var first = g.First();
                var path = first.Path;
                string name = first.P.ProcessName;
                try
                {
                    if (path is not null && FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } d) name = d;
                }
                catch { /* keep process name */ }
                KnownByProcess.Value.TryGetValue(first.P.ProcessName, out var known);
                return new RunningApp(
                    known?.Name ?? name, first.P.ProcessName, path, g.Count(),
                    Math.Round(g.Sum(x => x.Cpu), 1), g.Sum(x => x.Mem), known?.Category, known?.Note,
                    TweakCatalog.IsForbidden(first.P.ProcessName + " " + path), g.Select(x => x.P.Id).ToList());
            })
            .OrderByDescending(a => a.CpuPercent).ThenByDescending(a => a.MemoryBytes)
            .ToList();

        foreach (var p in procs) p.Dispose();
        return apps;
    }

    /// <summary>Ends every process of one app. Not undoable, but the app can simply be opened again.</summary>
    public static (int Ended, int Failed) End(RunningApp app)
    {
        if (app.IsProtected) throw new InvalidOperationException("Security and anti-cheat processes are never ended by this app.");
        int ended = 0, failed = 0;
        foreach (var id in app.ProcessIds)
        {
            try
            {
                using var p = Process.GetProcessById(id);
                if (!string.Equals(p.ProcessName, app.ProcessName, StringComparison.OrdinalIgnoreCase)) continue; // id was reused
                p.Kill();
                p.WaitForExit(3000);
                ended++;
            }
            catch (ArgumentException) { /* already gone */ }
            catch { failed++; }
        }
        return (ended, failed);
    }
}
