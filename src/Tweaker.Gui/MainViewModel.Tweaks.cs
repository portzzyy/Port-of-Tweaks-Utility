using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using Tweaker.Apply;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed class TweakRowVm
{
    public required TweakRow Row { get; init; }
    public required Brush EvidenceBrush { get; init; }
    public required Brush StateBrush { get; init; }
    public bool NeedsAdmin { get; init; }
    /// <summary>Shown for reference from the other device section; can't be applied on this machine.</summary>
    public bool ReadOnly { get; init; }

    private TweakDefinition Def => Row.Definition;
    public string Title => Def.Title;
    /// <summary>For a watched kernel value, its own note; otherwise the tweak's description.</summary>
    public string Description => Def.Target == "regvalues" && RegistryValueList.Find(Def, Row.Target.Id) is { } v
        ? $"{v.Note} Windows default: {(v.Default is int d ? d.ToString() : "not set")}."
        : Def.Target == "service" && ServiceList.Find(Def, Row.Target.Id) is { } sv
            ? $"{sv.Note} Service name: {sv.Name}."
            : Def.Description;
    public string Category => Def.Category.ToUpperInvariant();
    private WatchedValue? Watched => Def.Target == "regvalues" ? RegistryValueList.Find(Def, Row.Target.Id) : null;
    private static string HiveName(string h) => h == "HKCU" ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE";
    public string Where => Watched is { } w ? $"Registry: {w.Hive}" + "\\" + $"{w.Key} > {w.Name}" : Def.Where;
    public bool HasWhere => Where.Length > 0;
    public string OpenTarget => Watched is { } w ? $"regedit:{HiveName(w.Hive)}" + "\\" + w.Key : Def.Open;
    public bool HasOpen => OpenTarget.Length > 0;
    public string OpenLabel => Def.Open switch
    {
        "ms-settings:windowsdefender" => "Open Windows Security",
        var o when o.StartsWith("ms-settings:", StringComparison.Ordinal) => "Open in Settings",
        var o when o.StartsWith("regedit:", StringComparison.Ordinal) => "Open in Registry Editor",
        "devmgmt.msc" => "Open Device Manager",
        "services.msc" => "Open Services",
        "" => "",
        _ => "Open in Control Panel",
    };
    public string TargetLabel => Row.Target.Label.Length > 0 ? $"on {Row.Target.Label}" : "";
    public string EvidenceText => Def.Evidence switch
    {
        Evidence.Documented => "DOCUMENTED",
        Evidence.Measurable => "MEASURABLE",
        _ => "NOT RECOMMENDED",
    };
    public string RiskText => $"RISK {Def.Risk}";
    public bool NeedsReboot => Def.RequiresReboot;
    /// <summary>Plain text instead of badges: "Admin · Restart".</summary>
    public string Notes => string.Join(" · ", new[] { OsText, DriveText, NeedsAdmin ? "Admin" : null, NeedsReboot ? "Restart" : null }.Where(x => !string.IsNullOrEmpty(x)));

    /// <summary>Which Windows versions the tweak suits, read from its conditions.</summary>
    public string OsText =>
        Def.AppliesWhen.Contains("windows11") ? "Windows 11 only"
        : Def.AppliesWhen.Contains("windows10") ? "Windows 10 only"
        : "Windows 10 · 11";

    public string DriveText =>
        Def.AppliesWhen.Contains("storage.ssd") ? "SSD" : Def.AppliesWhen.Contains("storage.hdd") ? "Hard drive" : "";
    public bool IsAction => Def.Kind == TweakKind.Action;
    public bool IsSwitch => !IsAction;
    public bool IsOptional => !Def.Recommend;
    /// <summary>One switch for both directions: its position is what the PC is set to now.</summary>
    public bool TwoWay => Def.OffValue is not null;
    public bool IsOn => TwoWay ? Row.Current == Row.Desired : Row.State == RowState.Applied;
    public bool CanToggle => Row.State is RowState.Recommended or RowState.Optional or RowState.Applied
        || (TwoWay && Row.State == RowState.AlreadyGood);
    /// <summary>Boot settings can only be read by an administrator, so the switch offers an elevated restart.</summary>
    public bool NeedsRestartAsAdmin => !ReadOnly && Row.State == RowState.Unreadable && Row.Definition.Provider == "bcd.option"
        && !Tweaker.Apply.ProcessElevator.IsProcessElevated();
    public bool ShowSwitch => !ReadOnly && IsSwitch && (CanToggle || NeedsRestartAsAdmin);
    public bool ShowRun => !ReadOnly && IsAction && Row.State == RowState.Optional;
    public string Current => $"Now: {Row.Current}";
    public string? Reason => Row.Reason;
    public string CheckIt => $"Check it yourself: {Def.Test}";
    public string SideEffects => Def.SideEffects.Count == 0 ? "" : "Heads-up: " + string.Join(" ", Def.SideEffects);
    public string Glyph => Row.State == RowState.AlreadyGood ? "" : "";

    public string StateText => Row.State switch
    {
        RowState.Applied when TwoWay => "Changed by this app · undo it on the Changes page",
        RowState.Optional or RowState.AlreadyGood when TwoWay => IsOn ? "On" : "Off",
        RowState.Recommended => "Recommended for this PC",
        RowState.Optional when IsAction => "Run only if you need it",
        RowState.Optional => "Optional: try it with a before/after test",
        RowState.Applied => "Applied by this app · flip off to undo",
        RowState.AlreadyGood => "Already set",
        RowState.NotApplicable => Row.Reason ?? "Doesn't apply",
        _ => Row.Reason ?? "Couldn't read this setting",
    };

    public string HowItWorks =>
        $"Reads: {Def.Read}\nChanges: {Def.Apply}\nChecks: {Def.Verify}\nUndo: {Def.Revert}\nSource: {Def.Source}";

    // ---------- Compact tile (Optimizer-style grid) ----------

    /// <summary>For per-item tweaks (apps, monitors, adapters) the item is the title; otherwise the tweak's own title.</summary>
    public string TileTitle => Def.Target is "appx" or "regvalues" or "service" ? Row.Target.Label : Def.Title;

    public string TileSubtitle => Def.Target is "display" or "adapter" or "amdgpu" ? $"on {Row.Target.Label}" : "";

    /// <summary>What the switch will actually do on this PC, e.g. "Now: 60 Hz  →  Will set: 165 Hz".</summary>
    public string ChangeLine => Row.State switch
    {
        not (RowState.NotApplicable or RowState.Unreadable) when TwoWay => $"Now: {Row.Current}",
        RowState.NotApplicable or RowState.Unreadable => Row.Reason ?? "Doesn't apply to this PC.",
        RowState.AlreadyGood => $"Already set: {Row.Current}",
        RowState.Applied => $"Applied: {Row.Current}  ·  switch off to restore your original",
        _ when IsAction => $"Now: {Row.Current}",
        _ when Row.Desired is { } d && d != Row.Current => $"Now: {Row.Current}  →  Will set: {d}",
        _ => $"Now: {Row.Current}",
    };

    /// <summary>Left column label for the value line: "Now", "Applied" or "Already".</summary>
    public string NowLabel => Row.State switch
    {
        not (RowState.NotApplicable or RowState.Unreadable) when TwoWay => "Now",
        RowState.Applied => "Applied",
        RowState.AlreadyGood when Def.Target == "regvalues" => "Now",
        RowState.AlreadyGood => "Already",
        RowState.NotApplicable or RowState.Unreadable => "Skipped",
        _ => "Now",
    };

    public string NowValue => Row.State switch
    {
        RowState.NotApplicable or RowState.Unreadable => Row.Reason ?? "Doesn't apply to this PC.",
        _ => Row.Current,
    };

    /// <summary>What the switch sets, when it differs from now. Empty for applied, already-set and one-off jobs.</summary>
    public string AfterValue => !TwoWay && Row.State is RowState.Recommended or RowState.Optional && !IsAction && Row.Desired is { } d && d != Row.Current ? d : "";
    public bool HasAfter => AfterValue.Length > 0;
    public string Hint => TwoWay ? (CanToggle ? (IsOn ? "Switch off to change it back." : "Switch on to apply it.") : "")
        : Row.State == RowState.Applied ? "Switch off to put your original back." : "";
    public bool HasHint => Hint.Length > 0;

    /// <summary>Text the search box matches against.</summary>
    public bool Matches(string q) =>
        q.Length == 0 || TileTitle.Contains(q, StringComparison.OrdinalIgnoreCase) || Description.Contains(q, StringComparison.OrdinalIgnoreCase)
        || Def.Category.Contains(q, StringComparison.OrdinalIgnoreCase) || TileSubtitle.Contains(q, StringComparison.OrdinalIgnoreCase);

    public string Chip => Row.State switch
    {
        not (RowState.NotApplicable or RowState.Unreadable) when TwoWay => IsOn ? "ON" : "OFF",
        RowState.Recommended => "RECOMMENDED",
        RowState.Optional when IsAction => "RUN WHEN NEEDED",
        RowState.Optional => "OPTIONAL",
        RowState.Applied => "APPLIED",
        RowState.AlreadyGood when Def.Target == "regvalues" => "WINDOWS DEFAULT",
        RowState.AlreadyGood => "ALREADY SET",
        _ => "N/A",
    };

    public double TileOpacity => Row.State is RowState.NotApplicable or RowState.Unreadable ? 0.55 : 1.0;

    public string DetailChanges => Def.Apply;
    public string DetailChecks => Def.Verify;
    public string DetailUndo => Def.Revert;
    public string DetailTest => Def.Test;
    public string DetailSource => Def.Source;
    public bool HasSideEffects => Def.SideEffects.Count > 0;
}

public sealed record TweakGroupVm(string Title, IReadOnlyList<TweakRowVm> Rows)
{
    private int Recommended => Rows.Count(r => r.Row.State == RowState.Recommended);
    private int Applied => Rows.Count(r => r.Row.State == RowState.Applied);
    public string CountText => $"{Rows.Count} tweak{(Rows.Count == 1 ? "" : "s")}" +
                               (Recommended > 0 ? $" · {Recommended} recommended" : "") +
                               (Applied > 0 ? $" · {Applied} applied" : "");
}

public sealed class GuideVm
{
    public required TweakDefinition Def { get; init; }
    public required Brush RiskBrush { get; init; }
    public string Title => Def.Title;
    public string Description => Def.Description;
    public string RiskText => Def.Risk switch
    {
        0 => "RISK 0 · SETTINGS",
        1 => "RISK 1 · BIOS",
        2 => "RISK 2 · OVERCLOCKING",
        _ => "RISK 3 · FIRMWARE",
    };
    public IReadOnlyList<string> Steps => Def.Steps.Select((s, i) => $"{i + 1}. {s}").ToList();
    public IReadOnlyList<string> Links => Def.Links;
    public bool HasLinks => Def.Links.Count > 0;
    public string Source => $"Source: {Def.Source}";
}

public sealed record MythVm(string Title, string Verdict, string Why, string? Link, Brush Brush)
{
    public bool HasLink => !string.IsNullOrEmpty(Link);
}

public sealed record StepVm(string Glyph, Brush Brush, string Text, string Time);

public sealed class ChangeVm
{
    public required ChangeRecord Record { get; init; }
    public required string Before { get; init; }
    public required string After { get; init; }
    public required Brush StateBrush { get; init; }

    public string Title => Record.First.Title;
    public string Target => Record.First.TargetLabel.Length > 0 ? $"on {Record.First.TargetLabel}" : "";
    public string When => $"{Record.StartedAt.LocalDateTime:d MMM HH:mm}";
    public string Detail => Record.First.Reversible
        ? $"Before: {Before}   →   Changed to: {After}"
        : $"Before: {Before}   →   After: {After}{(Record.Latest.Note is { } n ? $"   ({n})" : "")}";
    public bool CanUndo => Record.CanUndo;

    public string StateText => (Record.State, Record.First.Reversible) switch
    {
        (ChangeState.Applied, false) => "DONE · ONE-OFF",
        (ChangeState.Applied, _) => "ACTIVE",
        (ChangeState.Reverted, _) => "UNDONE",
        (ChangeState.RolledBack, _) => "DIDN'T TAKE · RESTORED",
        (ChangeState.Pending, _) => "DIDN'T FINISH",
        _ => "NEEDS ATTENTION",
    };
}

public sealed partial class MainViewModel
{
    public UserSettings Settings { get; } = UserSettings.Load();

    private readonly ProcessElevator _elevator = new(Environment.ProcessPath ?? "PortOfTweaksUtil.exe");
    private readonly TweakEngine? _engine;
    private string? _engineError;

    public MainViewModel()
    {
        try
        {
            _engine = new TweakEngine(TweakCatalog.LoadEmbedded(), ProviderRegistry.Create(), new FileJournalStore(),
                _elevator, ProviderRegistry.CreateActions());
        }
        catch (Exception ex)
        {
            _engineError = ex.Message;
        }
        try
        {
            foreach (var m in TweakCatalog.LoadMyths())
                Myths.Add(new MythVm(m.Title, m.Verdict.ToUpperInvariant(), m.Why, m.Link,
                    GetBrush(m.Verdict.StartsWith("Harmful", StringComparison.OrdinalIgnoreCase) ? "Sev.Critical" : "Sev.Warning")));
        }
        catch
        {
            // the myths page is informational; a damaged file just leaves it empty
        }
    }

    public ObservableCollection<TweakRowVm> TweakRows { get; } = [];
    public ObservableCollection<TweakRowVm> OptionalRows { get; } = [];
    public ObservableCollection<TweakRowVm> StartupRows { get; } = [];
    public ObservableCollection<TweakRowVm> PrivacyRows { get; } = [];
    public ObservableCollection<TweakGroupVm> TweakGroups { get; } = [];
    public ObservableCollection<TweakRowVm> DebloatRows { get; } = [];
    public ObservableCollection<TweakRowVm> GoodRows { get; } = [];
    public ObservableCollection<TweakRowVm> NotApplicableRows { get; } = [];
    public ObservableCollection<GuideVm> Guides { get; } = [];
    public ObservableCollection<GuideVm> NvidiaGuides { get; } = [];
    public ObservableCollection<GuideVm> AmdGuides { get; } = [];
    public ObservableCollection<MythVm> Myths { get; } = [];
    public ObservableCollection<ChangeVm> ChangeItems { get; } = [];
    public ObservableCollection<StepVm> Activity { get; } = [];

    /// <summary>0-3. Guides above this level are hidden and counted.</summary>
    public int RiskTolerance
    {
        get => Settings.RiskTolerance;
        set
        {
            if (Settings.RiskTolerance == value) return;
            Settings.RiskTolerance = Math.Clamp(value, 0, 3);
            Settings.Save();
            Raise(nameof(RiskTolerance));
            RefreshGuides();
        }
    }

    private string _hiddenGuidesText = "";
    public string HiddenGuidesText { get => _hiddenGuidesText; private set => Set(ref _hiddenGuidesText, value); }

    private string _tweakBadge = "";
    public string TweakBadge { get => _tweakBadge; private set => Set(ref _tweakBadge, value); }

    private int _recommendedCount;
    public int RecommendedCount { get => _recommendedCount; private set => Set(ref _recommendedCount, value); }

    private string _engineMessage = "";
    public string EngineMessage { get => _engineMessage; private set => Set(ref _engineMessage, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set { Set(ref _isBusy, value); Raise(nameof(IsIdle)); } }
    public bool IsIdle => !IsBusy;

    private bool _showActivity;
    public bool ShowActivity { get => _showActivity; set => Set(ref _showActivity, value); }

    private string _activityTitle = "";
    public string ActivityTitle { get => _activityTitle; private set => Set(ref _activityTitle, value); }

    private Brush _activityBrush = Brushes.Gray;
    public Brush ActivityBrush { get => _activityBrush; private set => Set(ref _activityBrush, value); }

    private bool _hasIncomplete;
    public bool HasIncomplete { get => _hasIncomplete; private set => Set(ref _hasIncomplete, value); }

    private string _incompleteText = "";
    public string IncompleteText { get => _incompleteText; private set => Set(ref _incompleteText, value); }

    private bool _hasActiveChanges;
    public bool HasActiveChanges { get => _hasActiveChanges; private set => Set(ref _hasActiveChanges, value); }

    public bool IsLaptop => Inventory?.Chassis?.Kind == ChassisKind.Laptop;

    // ---------- PC / Laptop sections ----------

    private string? _deviceTab;
    /// <summary>"PC" or "Laptop". Defaults to what this machine is.</summary>
    public string DeviceTab
    {
        get => _deviceTab ?? (IsLaptop ? "Laptop" : "PC");
        set
        {
            if (DeviceTab == value) return;
            _deviceTab = value;
            Raise(nameof(DeviceTab));
            Raise(nameof(IsViewingOtherDevice));
            Raise(nameof(OtherDeviceText));
            RefreshTweaks();
        }
    }

    public string ThisDeviceLabel => IsLaptop ? "Laptop" : "PC";

    // ---------- Tabs (organised like WinUtil / Hellzerg: by what the tweak is for) ----------

    public static readonly string[] TweakTabs = ["Windows", "GPU", "Power", "Storage", "Network", "Devices", "Timers", "Services", "Registry & Kernel", "Privacy", "Repair", "Debloat", "Browser"];

    private string _tweakTab = "Windows";
    public string TweakTab
    {
        get => _tweakTab;
        set
        {
            if (_tweakTab == value || !TweakTabs.Contains(value)) return;
            _tweakTab = value;
            Raise(nameof(TweakTab));
            Raise(nameof(TweakTabIntro));
            Raise(nameof(IsDebloatTab));
            Raise(nameof(IsToolsTab));
            Raise(nameof(HasTweakList));
            Raise(nameof(IsDevicesTab));
            Raise(nameof(IsNetworkTab));
            if (value == "Devices") { _ = LoadDevicesAsync(); _ = LoadOtherDevicesAsync(); }
            if (value == "Network") _ = LoadNetAdaptersAsync();
            Raise(nameof(IsGpuTab));
            Raise(nameof(IsPowerTab));
            if (value == "GPU") RaiseTools();
            Raise(nameof(HasNvidia));
            Raise(nameof(HasAmd));
            RefreshTweaks();
        }
    }

    private string _tweakSearch = "";
    public string TweakSearch { get => _tweakSearch; set { if (Set2(ref _tweakSearch, value)) RefreshTweaks(); } }

    public static readonly string[] TweakFilters = ["All", "To do", "Applied", "Already set"];
    private string _tweakFilter = "All";
    /// <summary>All, To do (recommended + optional), Applied (by this app) or Already set.</summary>
    public string TweakFilter { get => _tweakFilter; set { if (TweakFilters.Contains(value) && Set2(ref _tweakFilter, value)) RefreshTweaks(); } }

    private readonly Dictionary<string, (int Total, int Recommended)> _tabCounts = [];
    private string TabLabel(string tab) => _tabCounts.TryGetValue(tab, out var c) && c.Total > 0
        ? c.Recommended > 0 ? $"{tab}  {c.Recommended}/{c.Total}" : $"{tab}  {c.Total}"
        : tab;
    public string WindowsTabLabel => TabLabel("Windows");
    public string GpuTabLabel => TabLabel("GPU");
    public string PowerTabLabel => TabLabel("Power");
    public string NetworkTabLabel => TabLabel("Network");
    public string StorageTabLabel => TabLabel("Storage");
    public string DevicesTabLabel => TabLabel("Devices");
    public string ServicesTabLabel => TabLabel("Services");
    public string TimersTabLabel => TabLabel("Timers");
    public string BrowserTabLabel => TabLabel("Browser");
    public string RegistryKernelTabLabel => TabLabel("Registry & Kernel");
    public string PrivacyTabLabel => TabLabel("Privacy");
    public string RepairTabLabel => TabLabel("Repair");
    public string DebloatTabLabel => TabLabel("Debloat");

    private string _tweakSummary = "";
    public string TweakSummary { get => _tweakSummary; private set => Set(ref _tweakSummary, value); }

    private bool PassesFilter(TweakRowVm r) => TweakFilter switch
    {
        "To do" => r.Row.State is RowState.Recommended or RowState.Optional,
        "Applied" => r.Row.State == RowState.Applied,
        "Already set" => r.Row.State == RowState.AlreadyGood,
        _ => true,
    };

    public bool IsDebloatTab => TweakTab == "Debloat";
    public bool IsToolsTab => TweakTab is "Debloat" or "Privacy";

    public bool IsDevicesTab => TweakTab == "Devices";
    public bool IsNetworkTab => TweakTab == "Network";
    /// <summary>Debloat has no switches (it hands off to Revo Uninstaller), so it has no search or filter.</summary>
    public bool HasTweakList => TweakTab is not ("Debloat" or "Devices");
    public bool IsGpuTab => TweakTab == "GPU";
    public bool IsPowerTab => TweakTab == "Power";
    public bool HasNvidia => Inventory?.Gpus.Any(g => g.Vendor == "NVIDIA") == true;
    public bool HasAmd => Inventory?.Gpus.Any(g => g.Vendor == "AMD" && g.IsPhysical) == true;

    public string TweakTabIntro => TweakTab switch
    {
        "Windows" => "Every Windows setting in one place: mouse, keyboard shortcuts, gaming, Settings app, File Explorer, taskbar, Windows Update & Security and services.",
        "GPU" => "Display and graphics settings. For driver settings, open your GPU's control panel from here.",
        "Power" => "Power plan and power-saving options that can add wake-up delays.",
        "Storage" => "SSD and hard drive settings: TRIM, file-system behaviour and drive care. Each tile shows whether it suits an SSD, a hard drive or both.",
        "Network" => "TCP/IP settings, network repair commands, and every option and DNS server for your Ethernet and Wi-Fi adapters.",
        "Devices" => "MSI mode, interrupt priority and CPU affinity, and devices you can turn off.",
        "Timers" => "Windows timer settings (bcdedit tick options and the system-wide timer resolution request). The Dashboard shows the live timer resolution. Microsoft documents these options but not an FPS gain, so measure before and after.",
        "Browser" => "Background processes, startup boost and usage reporting for Chrome, Edge, Brave and Firefox, set through each browser's own policy keys. Remove a switch to get the browser default back.",
        "Services" => "Windows services you can switch off, such as telemetry, remote access and Windows Update services. Each switch remembers the original startup type, so you can undo it. Anti-cheat and core services are never touched.",
        "Registry & Kernel" => "Registry and boot (bcdedit) values for the scheduler and timers. Microsoft documents what these do, not that they raise FPS, so each is an optional switch with Microsoft's own note. Values other tools changed can be put back to the Windows default.",
        "Privacy" => "Telemetry, ads, tracking and AI features. For privacy, not FPS.",
        "Repair" => "Unlock Windows tools that malware or an old tweak pack blocked with a policy: Task Manager, Command Prompt, Registry Editor, Control Panel, Folder Options, Run and the right-click menu.",
        _ => "Remove apps and leftovers with Revo Uninstaller.",
    };

    /// <summary>Tab a tweak shows on, from its catalog "section". Anything else is managed on its own page.</summary>
    /// <summary>Fixed group order inside a tab (Windows tab mostly); anything else sorts after, by what needs doing.</summary>
    private static readonly string[] GroupOrder =
    [
        "Windows Settings", "Control Panel", "Mouse", "File Explorer", "Startup",
        "Windows Update & Security", "Services", "Repair",
        "All GPUs", "NVIDIA", "Power", "SSD", "Hard drive", "All drives", "TCP/IP", "Network", "Repair", "Tools",
    ];

    private static int CategoryOrder(string key) => Array.IndexOf(GroupOrder, key) is var i and >= 0 ? i : GroupOrder.Length;

    public static string SectionOf(TweakDefinition t) => t.Section switch
    {
        "windows" => "Windows",
        "gpu" => "GPU",
        "power" => "Power",
        "network" => "Network",
        "storage" => "Storage",
        "devices" => "Devices",
        "services" => "Services",
        "timers" => "Timers",
        "browser" => "Browser",
        "registry_kernel" => "Registry & Kernel",
        "privacy" => "Privacy",
        "repair" => "Repair",
        "debloat" => "Debloat",
        _ => "OwnPage",
    };

    public string RecommendedHeading => IsViewingOtherDevice ? $"Recommended on a {DeviceTab.ToLowerInvariant()} (reference)" : $"Recommended for this {ThisDeviceLabel}";

    public bool IsViewingOtherDevice => Inventory is not null && DeviceTab != ThisDeviceLabel;

    public string OtherDeviceText => IsViewingOtherDevice
        ? $"This machine is a {(IsLaptop ? "laptop" : "desktop PC")}, so {DeviceTab.ToLowerInvariant()} tweaks are shown for reference only and can't be applied here. Switch to the {ThisDeviceLabel} section to make changes."
        : "";

    /// <summary>The inventory as seen from the selected section.</summary>
    private SystemInventory? ViewInventory => Inventory is null ? null
        : !IsViewingOtherDevice ? Inventory
        : Inventory.AsChassis(DeviceTab == "Laptop" ? ChassisKind.Laptop : ChassisKind.Desktop);

    public IReadOnlyList<ChangeRecord> ChangeLog => _engine?.Changes() ?? [];

    // ---------- Background evaluation ----------
    // Reading every tweak's current value starts PowerShell, netsh, NVAPI and WMI calls; doing that on the UI thread
    // on every tab switch made the window freeze. Values are read once per scan / change on a worker thread and cached.

    private IReadOnlyList<TweakRow>? _evalCache;
    private (SystemInventory? Inv, string Device) _evalKey;
    private bool _evaluating;

    /// <summary>Forget cached values so the next refresh reads them again (after a change, a scan or a device switch).</summary>
    public void InvalidateTweaks() => _evalCache = null;

    private IReadOnlyList<TweakRow>? CachedRows(SystemInventory view)
    {
        var key = (Inventory, DeviceTab);
        if (_evalCache is not null && _evalKey == key) return _evalCache;
        if (_evaluating) return null;
        _evaluating = true;
        TweakSummary = "Checking your current settings…";
        var engine = _engine!;
        _ = Task.Run(() => engine.Evaluate(view)).ContinueWith(t => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            _evaluating = false;
            _evalCache = t.IsCompletedSuccessfully ? t.Result : [];
            _evalKey = key;
            if (!t.IsCompletedSuccessfully) LogUiError("Evaluating tweaks failed", t.Exception?.GetBaseException());
            try { RefreshTweaks(); }
            catch (Exception ex)
            {
                LogUiError("Showing tweaks failed", ex);
                TweakSummary = $"Couldn't show the tweaks: {ex.Message}";
            }
        }));
        return null;
    }

    private static void LogUiError(string what, Exception? ex)
    {
        try
        {
            var dir = Tweaker.Probes.AppPaths.LogFolder;
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "ui-errors.log"), $"{DateTime.Now:s} {what}: {ex}\r\n");
        }
        catch { /* logging must never stop the app */ }
    }

    public void RefreshTweaks()
    {
        foreach (var c in new[] { TweakRows, OptionalRows, StartupRows, PrivacyRows, DebloatRows, GoodRows, NotApplicableRows }) c.Clear();
        ChangeItems.Clear();

        if (_engine is null)
        {
            EngineMessage = $"Tweaks are unavailable: the catalog couldn't be loaded ({_engineError}).";
            return;
        }

        Raise(nameof(ThisDeviceLabel));
        Raise(nameof(DeviceTab));
        Raise(nameof(IsViewingOtherDevice));
        Raise(nameof(OtherDeviceText));
        Raise(nameof(RecommendedHeading));
        var readOnly = IsViewingOtherDevice;
        var recommendedEverywhere = 0;
        var pending = false;
        if (ViewInventory is { } view)
        {
            var evaluated = CachedRows(view);
            pending = evaluated is null;
            _tabCounts.Clear();
            foreach (var row in evaluated ?? [])
            {
                if (row.State == RowState.Recommended) recommendedEverywhere++;
                var section = SectionOf(row.Definition);
                var (total, rec) = _tabCounts.GetValueOrDefault(section);
                if (row.State is not (RowState.NotApplicable or RowState.Unreadable))
                    _tabCounts[section] = (total + 1, rec + (row.State == RowState.Recommended ? 1 : 0));
                if (SectionOf(row.Definition) != TweakTab) continue;
                bool needsAdmin;
                try { needsAdmin = _engine.NeedsAdmin(row.Definition, row.Target); }
                catch { needsAdmin = row.Definition.RequiresAdmin; }
                var vm = new TweakRowVm
                {
                    Row = row,
                    NeedsAdmin = needsAdmin,
                    ReadOnly = readOnly,
                    EvidenceBrush = GetBrush(row.Definition.Evidence switch
                    {
                        Evidence.Documented => "Sev.Ok",
                        Evidence.Measurable => "Sev.Info",
                        _ => "Sev.Warning",
                    }),
                    StateBrush = GetBrush(row.State switch
                    {
                        RowState.Applied => "Accent",
                        RowState.Recommended => "Sev.Warning",
                        RowState.Optional => "Sev.Info",
                        RowState.AlreadyGood => "Sev.Ok",
                        _ => "Muted",
                    }),
                };
                var unusable = row.State is RowState.NotApplicable or RowState.Unreadable;
                var list = vm.NeedsRestartAsAdmin ? OptionalRows
                    : row.Definition.Target == "startup" ? (unusable ? NotApplicableRows : StartupRows)
                    : row.Definition.Target == "appx" ? (unusable ? NotApplicableRows : DebloatRows)
                    : row.Definition.Category == "Privacy" && !unusable ? PrivacyRows
                    : row.State switch
                    {
                        RowState.AlreadyGood => GoodRows,
                        RowState.NotApplicable or RowState.Unreadable => NotApplicableRows,
                        RowState.Optional => OptionalRows,
                        RowState.Applied when !row.Definition.Recommend => OptionalRows,
                        _ => TweakRows,
                    };
                list.Add(vm);
            }
        }

        RecommendedCount = readOnly ? 0 : TweakRows.Count(r => r.Row.State == RowState.Recommended);

        // Optimizer-style view: every tweak in this tab, grouped by category, most actionable first.
        TweakGroups.Clear();
        static int Rank(RowState s) => s switch
        {
            RowState.Recommended => 0, RowState.Applied => 1, RowState.Optional => 2, RowState.AlreadyGood => 3, _ => 4,
        };
        var inTab = TweakRows.Concat(OptionalRows).Concat(PrivacyRows).Concat(DebloatRows).Concat(GoodRows).Concat(NotApplicableRows)
            .Where(r => SectionOf(r.Row.Definition) == TweakTab).ToList();
        var q = TweakSearch.Trim();
        var all = inTab.Where(r => r.Matches(q) && PassesFilter(r)).ToList();
        int Count(RowState st) => inTab.Count(r => r.Row.State == st);
        TweakSummary = $"{inTab.Count} in {TweakTab}" +
                       (Count(RowState.Recommended) > 0 ? $" · {Count(RowState.Recommended)} recommended" : "") +
                       (Count(RowState.Applied) > 0 ? $" · {Count(RowState.Applied)} applied" : "") +
                       (Count(RowState.AlreadyGood) > 0 ? $" · {Count(RowState.AlreadyGood)} already set" : "") +
                       (all.Count != inTab.Count ? $" · showing {all.Count}" : "");
        if (pending) TweakSummary = "Checking your current settings…";
        foreach (var n in new[] { nameof(WindowsTabLabel), nameof(GpuTabLabel), nameof(PowerTabLabel), nameof(StorageTabLabel), nameof(NetworkTabLabel), nameof(DevicesTabLabel), nameof(ServicesTabLabel), nameof(TimersTabLabel), nameof(BrowserTabLabel), nameof(RegistryKernelTabLabel), nameof(PrivacyTabLabel), nameof(RepairTabLabel), nameof(DebloatTabLabel) }) Raise(n);
        foreach (var g in all
                     .GroupBy(r => r.Row.Definition.Target == "appx" ? "Preinstalled apps" : r.Row.Definition.Category)
                     .OrderBy(g => CategoryOrder(g.Key)).ThenBy(g => g.Min(r => Rank(r.Row.State))).ThenBy(g => g.Key))
            TweakGroups.Add(new TweakGroupVm(g.Key, g.OrderBy(r => Rank(r.Row.State)).ThenBy(r => r.TileTitle).ToList()));
        TweakBadge = readOnly || recommendedEverywhere == 0 ? "" : recommendedEverywhere.ToString();
        Raise(nameof(TweakTab));
        EngineMessage = "";
        RefreshGuides();
        RefreshStartup();
        RefreshStoreApps();
        RefreshHosts();
        EnsureCleanRows();

        var changes = _engine.Changes();
        foreach (var c in changes.OrderByDescending(c => c.StartedAt))
        {
            var def = _engine.Catalog.Find(c.TweakId);
            ChangeItems.Add(new ChangeVm
            {
                Record = c,
                Before = Describe(def, c.First.Original),
                After = Describe(def, c.Latest.State == ChangeState.Applied && !c.First.Reversible ? c.Latest.Desired : c.First.Desired),
                StateBrush = GetBrush(c.State switch
                {
                    ChangeState.Applied => "Accent",
                    ChangeState.Reverted => "Muted",
                    ChangeState.RolledBack => "Sev.Info",
                    _ => "Sev.Critical",
                }),
            });
        }

        var incomplete = changes.Where(c => c.IsIncomplete || (c.State == ChangeState.Failed && c.CanUndo)).ToList();
        HasIncomplete = incomplete.Count > 0;
        IncompleteText = incomplete.Count == 0 ? "" :
            $"{(incomplete.Count == 1 ? "A change" : $"{incomplete.Count} changes")} didn't finish ({string.Join(", ", incomplete.Select(c => c.First.Title))}). " +
            "Your original values were saved first, so they can be put back.";
        HasActiveChanges = changes.Any(c => c.CanUndo);
    }

    private void RefreshGuides()
    {
        Guides.Clear();
        NvidiaGuides.Clear();
        AmdGuides.Clear();
        if (_engine is null || ViewInventory is not { } view) return;
        var hidden = 0;
        foreach (var g in _engine.Catalog.Guides.OrderBy(g => g.Risk))
        {
            if (!Conditions.Check(g, view, TweakTarget.System).Applies) continue;
            var vm = new GuideVm
            {
                Def = g,
                RiskBrush = GetBrush(g.Risk switch { 0 => "Sev.Ok", 1 => "Sev.Info", 2 => "Sev.Warning", _ => "Sev.Critical" }),
            };
            Guides.Add(vm);
            if (g.Category == "NVIDIA") NvidiaGuides.Add(vm);
            if (g.Category == "AMD") AmdGuides.Add(vm);
        }
        HiddenGuidesText = hidden == 0 ? "" :
            $"{hidden} higher-risk guide{(hidden == 1 ? " is" : "s are")} hidden. Raise your risk level above to see {(hidden == 1 ? "it" : "them")}.";
    }

    private string Describe(TweakDefinition? def, SettingValue v)
    {
        if (def is null || _engine is null) return v.ToString();
        if (def.Kind == TweakKind.Action) return v.ToString();
        try { return _engine.ProviderFor(def).Describe(def, v); }
        catch { return v.ToString(); }
    }

    public Task ApplyAsync(TweakRowVm row) =>
        RunAsync($"{(row.IsAction ? "Running" : "Applying")}: {row.Title}{(row.TargetLabel.Length > 0 ? $" ({row.TargetLabel})" : "")}", report =>
            _engine!.Apply(row.Row.Definition, row.Row.Target, Inventory!, report).Success);

    public Task SetAsync(TweakRowVm row, bool on) =>
        RunAsync($"Turning {(on ? "on" : "off")}: {row.Title}", report => _engine!.Set(row.Row, on, Inventory!, report).Success);

    public Task UndoAsync(ChangeRecord change) =>
        RunAsync($"Undoing: {change.First.Title}", report => _engine!.Undo(change, report).Success);

    public Task UndoAllAsync() =>
        RunAsync("Undoing all changes", report => _engine!.UndoAll(report).All(r => r.Success));

    public Task UndoIncompleteAsync() =>
        RunAsync("Restoring unfinished changes", report =>
            _engine!.Changes().Where(c => c.IsIncomplete || (c.State == ChangeState.Failed && c.CanUndo))
                .Select(c => _engine.Undo(c, report)).ToList().All(r => r.Success));

    /// <summary>Creates a System Restore point on request (Dashboard / Options button).</summary>
    public Task CreateRestorePointAsync() =>
        RunAsync("Creating a System Restore point", report =>
        {
            report(new EngineStep(StepKind.Working, "Asking Windows for a restore point (it will ask for admin permission)", DateTimeOffset.Now));
            var rp = _elevator.CreateRestorePoint("Port of Tweaks Util: manual restore point");
            report(new EngineStep(rp == ProcessElevator.RestorePointResult.Created ? StepKind.Done : StepKind.Warning, rp switch
            {
                ProcessElevator.RestorePointResult.Created => "Restore point created.",
                ProcessElevator.RestorePointResult.Skipped => "Windows skipped it because a restore point was made in the last 24 hours.",
                ProcessElevator.RestorePointResult.Declined => "You declined the admin prompt, so no restore point was made.",
                _ => "System Restore isn't available. It may be turned off in System Protection settings.",
            }, DateTimeOffset.Now));
            return rp is ProcessElevator.RestorePointResult.Created or ProcessElevator.RestorePointResult.Skipped;
        });

    /// <summary>Applies the previewed recommended tweaks one at a time, optionally after a System Restore point.</summary>
    public Task ApplyAllAsync(IReadOnlyList<TweakRowVm> rows, bool restorePoint) =>
        RunAsync($"Applying {rows.Count} recommended tweak{(rows.Count == 1 ? "" : "s")}", report =>
        {
            void Step(StepKind k, string t) => report(new EngineStep(k, t, DateTimeOffset.Now));
            if (restorePoint)
            {
                Step(StepKind.Working, "Creating a System Restore point first (Windows will ask for admin permission)");
                var rp = _elevator.CreateRestorePoint("Port of Tweaks Util: before applying tweaks");
                Step(rp == ProcessElevator.RestorePointResult.Created ? StepKind.Done : StepKind.Warning, rp switch
                {
                    ProcessElevator.RestorePointResult.Created => "Restore point created.",
                    ProcessElevator.RestorePointResult.Skipped => "Windows skipped the restore point because one was made in the last 24 hours. Continuing: every change is still recorded in the change log and can be undone.",
                    ProcessElevator.RestorePointResult.Declined => "You declined the admin prompt, so no restore point. Continuing: every change is still recorded and can be undone.",
                    _ => "System Restore isn't available (it may be turned off). Continuing: every change is still recorded and can be undone.",
                });
            }
            var ok = true;
            foreach (var r in rows)
            {
                Step(StepKind.Working, $"— {r.Title}{(r.TargetLabel.Length > 0 ? $" ({r.TargetLabel})" : "")}");
                ok &= _engine!.Apply(r.Row.Definition, r.Row.Target, Inventory!, report).Success;
            }
            return ok;
        });

    /// <summary>Runs one engine action on a background thread and streams every step into the activity panel and the log.</summary>
    private async Task RunAsync(string title, Func<Action<EngineStep>, bool> action)
    {
        if (_engine is null || IsBusy || Inventory is null) return;
        IsBusy = true;
        ShowActivity = true;
        Activity.Clear();
        ActivityTitle = title;
        ActivityBrush = GetBrush("Accent");
        var dispatcher = Application.Current.Dispatcher;

        var ok = await Task.Run(() =>
        {
            using var log = new FileLog();
            log.Write($"ACTION {title}");
            void Report(EngineStep s)
            {
                log.Write($"  {s.Kind}: {s.Text}");
                dispatcher.Invoke(() => Activity.Add(ToStep(s)));
                Thread.Sleep(220); // keep each step on screen long enough to read
            }
            try { return action(Report); }
            catch (Exception ex)
            {
                Report(new EngineStep(StepKind.Error, $"Unexpected error: {ex.Message}", DateTimeOffset.Now));
                return false;
            }
        });

        ActivityTitle = ok ? $"{title} · done" : $"{title} · didn't complete";
        ActivityBrush = GetBrush(ok ? "Sev.Ok" : "Sev.Critical");
        InvalidateTweaks();
        RefreshTweaks();
        IsBusy = false;
        await ScanAsync(quiet: true);
    }

    private StepVm ToStep(EngineStep s) => new(
        s.Kind switch
        {
            StepKind.Done => "",
            StepKind.Warning => "",
            StepKind.Error => "",
            _ => "",
        },
        GetBrush(s.Kind switch
        {
            StepKind.Done => "Sev.Ok",
            StepKind.Warning => "Sev.Warning",
            StepKind.Error => "Sev.Critical",
            _ => "Sev.Info",
        }),
        s.Text,
        s.At.LocalDateTime.ToString("HH:mm:ss"));
}
