using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed class RunningAppVm
{
    public required RunningApp App { get; init; }
    public required ImageSource? Icon { get; init; }
    public required Brush CpuBrush { get; init; }
    public required bool StartsWithWindows { get; init; }

    public string Name => App.Name;
    public string Detail => $"{App.ProcessName}.exe{(App.Instances > 1 ? $" · {App.Instances} processes" : "")}";
    public string Cpu => App.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    public string Memory => App.MemoryBytes >= 1L << 30
        ? (App.MemoryBytes / 1024d / 1024 / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
        : (App.MemoryBytes / 1024d / 1024).ToString("0", CultureInfo.InvariantCulture) + " MB";
    public bool HasIcon => Icon is not null;
    public string Initial => App.Name.Length > 0 ? App.Name[..1].ToUpperInvariant() : "?";
    public string Category => App.Category switch
    {
        "overlay" => "OVERLAY",
        "capture" => "CAPTURE",
        "rgb-peripheral" => "RGB / PERIPHERAL",
        "monitoring" => "MONITORING",
        "background" => "BACKGROUND",
        _ => "",
    };
    public bool HasCategory => Category.Length > 0;
    public string Note => App.Note ?? "";
    public bool HasNote => Note.Length > 0;
    public bool CanEnd => !App.IsProtected;
    public string Path => App.Path ?? "";
}

public sealed partial class MainViewModel
{
    public ObservableCollection<RunningAppVm> RunningAppItems { get; } = [];

    private string _runningStatus = "";
    public string RunningStatus { get => _runningStatus; private set => Set(ref _runningStatus, value); }

    private bool _runningLoading;
    public bool RunningLoading { get => _runningLoading; private set => Set(ref _runningLoading, value); }

    private string _runningSearch = "";
    public string RunningSearch { get => _runningSearch; set { if (Set2(ref _runningSearch, value)) FillRunning(); } }

    private List<RunningApp> _running = [];

    /// <summary>Measures CPU over one second, like Task Manager, then lists apps heaviest first.</summary>
    public async Task LoadRunningAppsAsync()
    {
        if (RunningLoading) return;
        RunningLoading = true;
        RunningStatus = "Measuring CPU and memory use…";
        try
        {
            _running = await Task.Run(() => RunningApps.Snapshot(TimeSpan.FromSeconds(1)));
            var cpu = _running.Sum(a => a.CpuPercent);
            var mem = _running.Sum(a => a.MemoryBytes) / 1024d / 1024 / 1024;
            var known = _running.Count(a => a.Category is not null);
            RunningStatus = $"{_running.Count} apps running · together {cpu.ToString("0.0", CultureInfo.InvariantCulture)}% CPU and " +
                            $"{mem.ToString("0.0", CultureInfo.InvariantCulture)} GB memory" +
                            (known > 0 ? $" · {known} overlay/RGB/capture app{(known == 1 ? "" : "s")}" : "") +
                            $" · measured {DateTime.Now:HH:mm:ss}";
            FillRunning();
        }
        catch (Exception ex)
        {
            RunningStatus = $"Couldn't read running apps: {ex.Message}";
        }
        finally
        {
            RunningLoading = false;
        }
    }

    private void FillRunning()
    {
        RunningAppItems.Clear();
        var startup = (Inventory?.StartupEntries ?? []).Select(e => Tweaker.Core.Parsing.StartupCommand.ExecutablePath(e.Command))
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var q = RunningSearch.Trim();
        foreach (var a in _running.Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                              || a.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase)))
        {
            RunningAppItems.Add(new RunningAppVm
            {
                App = a,
                Icon = FileIcons.For(a.Path),
                CpuBrush = GetBrush(a.CpuPercent >= 10 ? "Sev.Warning" : a.CpuPercent >= 2 ? "Text" : "Muted"),
                StartsWithWindows = a.Path is not null && startup.Contains(a.Path),
            });
        }
    }

    public async Task EndRunningAppAsync(RunningAppVm vm)
    {
        var (ended, failed) = await Task.Run(() => RunningApps.End(vm.App));
        using (var log = new FileLog()) log.Write($"END TASK {vm.App.ProcessName}: ended {ended}, failed {failed}");
        await LoadRunningAppsAsync();
        if (failed > 0) RunningStatus = $"{vm.Name}: {failed} process{(failed == 1 ? "" : "es")} couldn't be ended (it may need admin rights). " + RunningStatus;
    }
}
