using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Tweaker.Core.Health;
using Tweaker.Core.Model;
using Tweaker.Core.Presentation;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed class FindingVm
{
    public required string SeverityText { get; init; }
    public required Brush SeverityBrush { get; init; }
    public required string Glyph { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public string? Action { get; init; }
    public IReadOnlyList<string> Links { get; init; } = [];
    public bool HasAction => Action is not null;
    public bool HasLinks => Links.Count > 0;
}

public sealed partial class MainViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // ---------- Navigation ----------

    private string _page = "Dashboard";
    public string Page
    {
        get => _page;
        set { Set(ref _page, value); Raise(nameof(PageTitle)); Raise(nameof(PageSubtitle)); Raise(nameof(ShowPages)); }
    }

    public string PageTitle => Page switch
    {
        "Dashboard" => "Dashboard",
        "Hardware" => "Hardware",
        "Background" => "Background apps",
        "Startup" => "Startup apps",
        "StoreApps" => "Store apps",
        "Tweaks" => "Tweaks",
        "Cleaner" => "Cleaner",
        "Hosts" => "Hosts file",
        "Changes" => "Changes",
        "Myths" => "Myths",
        "Guides" => "Guides",
        "Apps" => "Install apps",
        "Options" => "Options",
        "Report" => "Report",
        _ => Page,
    };

    public string PageSubtitle => Page switch
    {
        "Dashboard" => "Health check: crashes, hardware errors and problems worth fixing, most serious first.",
        "Hardware" => "Your PC's parts and how they're set up. Anything Windows can't read shows as unknown instead of a guess.",
        "Background" => "What's running right now and how much CPU and memory it uses. Close what you don't need before playing.",
        "Startup" => "Apps that start with Windows.",
        "StoreApps" => "Every Microsoft Store app on this PC. Remove the ones you don't use; Windows parts, the Store, Game Bar and security apps are protected.",
        "Tweaks" => "Every setting the app can change, sorted by where it lives in Windows. Each change is recorded, checked and can be undone.",
        "Cleaner" => "Free up space from temp files, error reports and caches. Analyze first; nothing is deleted until you press Clean.",
        "Hosts" => "Block or redirect sites for every app on this PC. The file is saved before each change, so any edit can be undone.",
        "Changes" => "Everything the app has changed on this PC, with your original values. Undo any of it.",
        "Guides" => "Step-by-step guides for measuring performance, GPU driver settings, BIOS and overclocking, for this PC.",
        "Myths" => "Why we don't do these: popular tweaks that are placebo or harmful.",
        "Options" => "How the app looks and starts. These change the app only, not Windows.",
        "Apps" => "Game launchers, chat, monitoring tools and runtimes, installed from their publishers with winget.",
        "Report" => "Save everything on these pages as a file you can keep or share.",
        _ => "",
    };

    // ---------- Intro ----------

    private bool _showIntro;
    public bool ShowIntro { get => _showIntro; set => Set(ref _showIntro, value); }

    public string VersionText { get; } =
        $"Version {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "dev"} · free and open source (MIT)";

    // ---------- Scan state ----------

    private bool _isScanning;
    public bool IsScanning { get => _isScanning; private set { Set(ref _isScanning, value); Raise(nameof(HasResults)); Raise(nameof(ShowPages)); } }

    private string _scanStatus = "Not scanned yet";
    public string ScanStatus { get => _scanStatus; private set => Set(ref _scanStatus, value); }

    public bool HasResults => !IsScanning && Inventory is not null;

    /// <summary>Install apps, Myths and Options work without a scan; the other pages wait for scan results.</summary>
    public bool ShowPages => HasResults || Page is "Apps" or "Myths" or "Options";

    public SystemInventory? Inventory { get; private set; }
    public HealthReport? Health { get; private set; }

    // ---------- Dashboard status ----------

    private string _statusTitle = "Ready to scan";
    public string StatusTitle { get => _statusTitle; private set => Set(ref _statusTitle, value); }

    private string _statusText = "Press Scan again (top right) to check your PC. Scanning only reads; nothing is changed.";
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    private string _statusGlyph = "";
    public string StatusGlyph { get => _statusGlyph; private set => Set(ref _statusGlyph, value); }

    private string _statusPill = "Not scanned";
    /// <summary>Short status shown in the header on every page.</summary>
    public string StatusPill { get => _statusPill; private set => Set(ref _statusPill, value); }

    private Brush _statusBrush = Brushes.Gray;
    public Brush StatusBrush { get => _statusBrush; private set => Set(ref _statusBrush, value); }

    public ObservableCollection<FindingVm> Findings { get; } = [];
    public ObservableCollection<Tile> Tiles { get; } = [];
    public ObservableCollection<InfoSection> Hardware { get; } = [];
    public ObservableCollection<DetectedSoftware> Software { get; } = [];
    public ObservableCollection<StartupEntry> StartupEntries { get; } = [];

    private string _skippedChecks = "";
    public string SkippedChecks { get => _skippedChecks; private set => Set(ref _skippedChecks, value); }

    /// <summary>Quiet = keep showing the current pages while rescanning (used after applying a tweak).</summary>
    public async Task ScanAsync(bool quiet = false)
    {
        if (IsScanning || _quietScanning) return;
        if (quiet)
        {
            await QuietRescanAsync();
            return;
        }
        IsScanning = true;
        ScanStatus = "Scanning…";
        StatusTitle = "Scanning your PC";
        StatusText = "Reading hardware, drivers, displays and recent crashes. Nothing is changed.";
        StatusGlyph = "";
        StatusBrush = GetBrush("Sev.Info");
        StatusPill = "Scanning";

        try
        {
            var (inv, health) = await Task.Run(() =>
            {
                using var log = new FileLog();
                log.Write("START gui-scan");
                var i = InventoryCollector.Collect(log.Write);
                var h = HealthEngine.Evaluate(i);
                log.Write($"END gui-scan stabilityGate={h.StabilityGate} findings={h.Findings.Count}");
                return (i, h);
            });

            Inventory = inv;
            Health = health;
            Populate(inv, health);
            RefreshTweaks();
            ScanStatus = $"Last scan {inv.CollectedAt:HH:mm}";
        }
        catch (Exception ex)
        {
            StatusTitle = "The scan didn't finish";
            StatusText = $"{ex.Message} Nothing on your PC was changed. Try again, or check the log.";
            StatusGlyph = "";
            StatusBrush = GetBrush("Sev.Critical");
            StatusPill = "Scan failed";
            ScanStatus = "Scan failed";
        }
        finally
        {
            IsScanning = false;
            Raise(nameof(HasResults)); Raise(nameof(ShowPages));
        }
    }

    private bool _quietScanning;

    private async Task QuietRescanAsync()
    {
        _quietScanning = true;
        ScanStatus = "Refreshing…";
        try
        {
            var (inv, health) = await Task.Run(() =>
            {
                using var log = new FileLog();
                var i = InventoryCollector.Collect(log.Write);
                return (i, HealthEngine.Evaluate(i));
            });
            Inventory = inv;
            Health = health;
            Populate(inv, health);
            RefreshTweaks();
            ScanStatus = $"Last scan {inv.CollectedAt:HH:mm}";
        }
        catch
        {
            ScanStatus = "Refresh failed";
        }
        finally
        {
            _quietScanning = false;
        }
    }

    private void Populate(SystemInventory inv, HealthReport health)
    {
        Findings.Clear();
        foreach (var f in health.Ordered) Findings.Add(ToVm(f));

        var serious = health.Findings.Count(f => f.Severity <= Severity.Warning);
        if (health.StabilityGate)
        {
            StatusTitle = "Fix stability before tuning";
            StatusText = "This PC has crashes, hardware errors or a failing drive. Tuning an unstable system hides the cause and can make it worse. " +
                         "Return any overclock, undervolt or XMP/EXPO profile to stock and work through the items below first.";
            StatusGlyph = "";
            StatusBrush = GetBrush("Sev.Stop");
            StatusPill = "Fix stability first";
        }
        else if (serious > 0)
        {
            StatusTitle = serious == 1 ? "1 thing worth a look" : $"{serious} things worth a look";
            StatusText = "No crashes or hardware errors found. The items below are worth fixing, most important first.";
            StatusGlyph = "";
            StatusBrush = GetBrush("Sev.Warning");
            StatusPill = "Worth a look";
        }
        else
        {
            StatusTitle = "No problems found";
            StatusText = "No crashes, hardware errors or misconfigurations were detected. That's a good result: nothing here needs changing.";
            StatusGlyph = "";
            StatusBrush = GetBrush("Sev.Ok");
            StatusPill = "Healthy";
        }

        Tiles.Clear();
        foreach (var t in InventoryView.Tiles(inv)) Tiles.Add(t);

        Hardware.Clear();
        foreach (var s in InventoryView.Sections(inv)) Hardware.Add(s);

        Software.Clear();
        foreach (var s in inv.BackgroundSoftware) Software.Add(s);

        StartupEntries.Clear();
        foreach (var s in inv.StartupEntries) StartupEntries.Add(s);

        var skipped = inv.Probes.Where(p => p.Status != ProbeStatus.Ok).Select(p => p.Status switch
        {
            ProbeStatus.NeedsAdmin => $"{p.Probe} (needs administrator rights)",
            ProbeStatus.Unavailable => $"{p.Probe} (not available on this PC without administrator rights or vendor support)",
            _ => $"{p.Probe} (the check failed; see the log)",
        }).ToList();
        SkippedChecks = skipped.Count == 0 ? "Every check completed." : "Not checked: " + string.Join("; ", skipped) + ".";
    }

    private static FindingVm ToVm(Finding f) => new()
    {
        SeverityText = f.Severity.ToString().ToUpperInvariant(),
        SeverityBrush = GetBrush(f.Severity switch
        {
            Severity.Stop => "Sev.Stop",
            Severity.Critical => "Sev.Critical",
            Severity.Warning => "Sev.Warning",
            _ => "Sev.Info",
        }),
        Glyph = f.Severity switch
        {
            Severity.Stop or Severity.Critical => "",
            Severity.Warning => "",
            _ => "",
        },
        Title = f.Title,
        Detail = f.Detail,
        Action = f.Action,
        Links = f.Links ?? [],
    };

    private static Brush GetBrush(string key) => (Brush)Application.Current.Resources[key];
}
