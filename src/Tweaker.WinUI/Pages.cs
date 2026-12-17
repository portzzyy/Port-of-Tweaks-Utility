using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tweaker.Apply;
using Tweaker.Core;
using Tweaker.Core.Apps;
using Tweaker.Core.Health;
using Tweaker.Core.Hosts;
using Tweaker.Core.Model;
using Tweaker.Core.Parsing;
using Tweaker.Core.Presentation;
using Tweaker.Core.Reporting;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.WinUI;

/// <summary>The pages that aren't lists of catalog switches.</summary>
public sealed partial class MainWindow
{
    private HealthReport? _health;
    private int _pageVersion;
    private HashSet<string>? _installedApps;

    private readonly HashSet<string> _pickedStartup = [];
    private readonly HashSet<string> _pickedStore = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pickedApps = new(StringComparer.OrdinalIgnoreCase);
    private string _startupSource = "All", _startupStatus = "Any";

    private TweakDefinition Def(string id) => _engine.Catalog.Find(id)!;

    // ---------- building blocks ----------

    /// <summary>A spaced-out label with a thin line running off it, like the pipe in the icon.</summary>
    private void Heading2(string text)
    {
        var row = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 6, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Line(text.ToUpperInvariant(), "SectionText"));
        var rule = new Border { Style = (Style)Application.Current.Resources["Hairline"] };
        Grid.SetColumn(rule, 1);
        row.Children.Add(rule);
        List.Items.Add(row);
    }

    private void Note(string text) => List.Items.Add(Line(text, "BodyTextBlockStyle"));

    private static StackPanel Text(string title, params string[] lines)
    {
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(Line(title, "BodyStrongTextBlockStyle"));
        foreach (var line in lines.Where(l => l.Length > 0)) text.Children.Add(Line(line));
        return text;
    }

    /// <summary>A card the search box can hide: its Tag is the text searched.</summary>
    private Border Item(string search, UIElement text, FrameworkElement? control = null)
    {
        var card = Card(text, control);
        card.Tag = search;
        List.Items.Add(card);
        return card;
    }

    private static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var i in items) row.Children.Add(i);
        return row;
    }

    private static Button Btn(string text, Func<Task> click)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) => await click();
        return button;
    }

    /// <summary>At most two lines of small text; the rest is behind the info button.</summary>
    private static TextBlock Short(string text, string style)
    {
        var line = Line(text, style);
        line.MaxLines = 2;
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        return line;
    }

    private static TextBlock Trimmed(string text) => new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A small picture button for tiles; its name is on hover and read aloud.</summary>
    private static Button IconBtn(string glyph, string name, Func<Task> click)
    {
        var button = Btn("", click);
        button.Content = new FontIcon { Glyph = glyph, FontSize = 14 };
        button.Padding = new Thickness(8, 5, 8, 5);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    /// <summary>A framed group with its own heading, so neighbouring groups don't run together. Styles the panel itself: search walks its children.</summary>
    private static StackPanel Boxed(StackPanel block)
    {
        block.Style = (Style)Application.Current.Resources["GroupBox"];
        return block;
    }

    private static ToggleSwitch Switch(bool on, string name, Func<Task> flipped, string onText = "On", string offText = "Off")
    {
        var toggle = new ToggleSwitch { IsOn = on, MinWidth = 0, OnContent = onText, OffContent = offText };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, name);
        toggle.Toggled += async (_, _) => await flipped(); // added after IsOn, so only the user's flips are seen
        return toggle;
    }

    /// <summary>Confirm, offer a restore point once, then run the job. A "no" redraws the page so switches go back.</summary>
    private async Task ChangeAsync(string what, string detail, string yes, Func<Action<EngineStep>, bool> job)
    {
        if (_busy) return;
        if (!await AskAsync($"{what}?", detail, yes) || !await OfferRestorePointAsync()) { ShowPage(); return; }
        await RunAsync(what, job);
    }

    private static void Say(Action<EngineStep> report, StepKind kind, string text) => report(new EngineStep(kind, text, DateTimeOffset.Now));

    private void OnSearch(object sender, TextChangedEventArgs e) => ApplySearch();

    private readonly List<(FrameworkElement Line, Panel Tiles)> _appRows = [];

    private void ApplySearch()
    {
        var q = Search.Text.Trim();
        SearchTopics(q);
        foreach (var (line, tiles) in _appRows)
        {
            foreach (var tile in tiles.Children.OfType<FrameworkElement>())
                tile.Visibility = q.Length == 0 || ((string)tile.Tag).Contains(q, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
            line.Visibility = tiles.Children.Any(c => c.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        }
        var framed = List.Items.OfType<Border>().Select(b => b.Child).OfType<Panel>().Where(p => p is StackPanel or CardColumns);
        foreach (var card in List.Items.OfType<Border>().Concat(framed.Concat(List.Items.OfType<CardColumns>()).SelectMany(p => p.Children.OfType<Border>())).ToList())
            if (card.Tag is string s)
                card.Visibility = q.Length == 0 || s.Contains(q, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Dashboard and hardware ----------

    /// <summary>Only real problems. Notes (like memory slots) stay in the report, and a monitor below its top refresh rate is a switch on the Graphics page.</summary>
    private List<Finding> DashboardFindings() =>
        _health?.Ordered.Where(f => f.Severity <= Severity.Warning && !f.Id.StartsWith("display.below-max", StringComparison.Ordinal)).ToList() ?? [];

    private void ShowDashboard()
    {
        if (_inventory is null || _health is null) return;
        var worth = DashboardFindings();
        var serious = worth.Count;
        var (verdict, chip) = _health.StabilityGate ? ("Fix stability first", "ChipRecommended")
            : serious == 0 ? ("Healthy", "ChipGood") : ("Needs attention", "ChipOptional");

        var accent = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var hello = Line("Welcome, ", "TitleLargeTextBlockStyle");
        hello.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = Environment.UserName, Foreground = accent });
        var welcome = new StackPanel { Spacing = 4, Padding = new Thickness(6, 10, 6, 10) };
        welcome.Children.Add(hello);
        welcome.Children.Add(Line("Here is how your PC is doing. Nothing changes until you press a switch, and every change can be undone.", "BodyTextBlockStyle"));
        var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = accent, Margin = new Thickness(0, 4, 14, 4) };
        var banner = new Grid { Margin = new Thickness(0, 4, 0, 10) };
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        banner.Children.Add(bar);
        Grid.SetColumn(welcome, 1);
        banner.Children.Add(welcome);
        List.Items.Add(banner);
        Heading2("Health check");
        var summary = Text(_health.StabilityGate ? "Fix stability before tuning" : serious == 0 ? "No problems found" : $"{serious} thing{(serious == 1 ? "" : "s")} worth a look",
            _health.StabilityGate
                ? "This PC has crashes, hardware errors or a failing drive. Put any overclock or XMP/EXPO profile back to stock and work through the items below first."
                : $"Checked at {_inventory.CollectedAt:HH:mm}: crashes, hardware errors, drivers, devices, drives and RAM. Scanning only reads; nothing is changed.");
        summary.Children.Insert(0, Line(verdict, chip));
        Item("", summary, Row(Btn("Scan again", ScanAsync), Btn("Copy specs", () => { CopySpecs(); return Task.CompletedTask; })));
        foreach (var f in worth)
        {
            var text = Text(f.Title, f.Detail, f.Action ?? "");
            text.Children.Insert(0, Line(f.Severity.ToString(), f.Severity <= Severity.Critical ? "ChipRecommended" : "ChipOptional"));
            foreach (var link in f.Links ?? []) text.Children.Add(Link(link, link));
            Item(f.Title + " " + f.Detail, text);
        }

        var notes = _health.Ordered.Where(f => f.Severity > Severity.Warning).ToList();
        if (notes.Count > 0)
            List.Items.Add(Fold($"Good to know ({notes.Count})", notes.Select(f => Text(f.Title, f.Detail, f.Action ?? ""))));

        // Everything that was looked at, so "no problems" says what it covers.
        var inv = _inventory;
        var found = _health.Ordered.Select(f => f.Id).ToList();
        string Result(bool known, params string[] prefixes) =>
            !known ? "Couldn't be read" : found.Any(id => prefixes.Any(p => id.StartsWith(p, StringComparison.Ordinal))) ? "See above" : "OK";
        (string Area, string Result)[] checks =
        [
            ("Blue screens, hardware errors and unexpected shutdowns", Result(inv.Events is not null, "stability.whea", "stability.bugchecks", "stability.unexpected", "events.")),
            ("Graphics driver freezes", Result(inv.Events is not null, "stability.display-resets")),
            ("Programs that keep crashing", Result(inv.Events is not null, "stability.app-crashes")),
            ("Devices with errors", Result(inv.DeviceProblems is not null, "devices.")),
            ("Drive health, errors and free space", Result(inv.Disks.Count > 0 || inv.Volumes.Count > 0, "storage.")),
            ("Time since last restart", Result(inv.UptimeDays is not null, "system.")),
            ("Memory speed, channels and amount", Result(inv.Memory?.Modules.Count > 0, "memory.")),
            ("Processor and power plan", Result(inv.Cpu is not null, "cpu.", "power.")),
            ("Monitor refresh rate", Result(inv.Displays.Count > 0, "display.")),
            ("BIOS, Secure Boot and Resizable BAR", Result(inv.Board is not null || inv.Firmware is not null, "firmware.")),
            ("Graphics driver age", Result(inv.Gpus.Count > 0, "driver.")),
            ("Windows version and Game Mode", Result(inv.Os is not null, "os.", "windows.")),
            ("Network link", Result(inv.NetworkAdapters.Count > 0, "network.")),
            ("Startup and background programs", Result(true, "startup.", "software.")),
        ];
        var grid = new CardColumns { ThreeColumnsFrom = 900 };
        foreach (var c in checks) grid.Children.Add(Text(c.Area, c.Result));
        List.Items.Add(Fold($"What was checked ({checks.Length})", [grid]));
    }

    private static Expander Fold(string title, IEnumerable<UIElement> rows)
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (var row in rows) panel.Children.Add(row);
        return new Expander
        {
            Header = title, Content = panel,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
    }

    private void ShowHardware()
    {
        if (_inventory is null) return;
        // Sections side by side: most have only a card or two, so stacking them wastes the width.
        var columns = new GroupColumns();
        foreach (var section in InventoryView.Sections(_inventory))
        {
            var block = Boxed(new StackPanel());
            var heading = Line(section.Title, "GroupTitle");
            heading.Margin = new Thickness(2, 6, 0, 4);
            block.Children.Add(heading);
            if (section.Note is { Length: > 0 } note) block.Children.Add(Line(note));
            var cards = new StackPanel();
            foreach (var card in section.Cards)
            {
                var item = Card(Text(card.Title, [card.Subtitle ?? "", .. card.Rows.Select(r => $"{r.Key}: {r.Value}")]), null);
                item.Tag = $"{section.Title} {card.Title} {string.Join(" ", card.Rows.Select(r => r.Key + " " + r.Value))}";
                cards.Children.Add(item);
            }
            block.Children.Add(cards);
            columns.Children.Add(block);
        }
        List.Items.Add(columns);
    }

    // ---------- Running apps ----------

    private async Task ShowRunningAsync()
    {
        var version = _pageVersion;
        Note("Measuring processor and memory use…");
        var apps = await Task.Run(() => RunningApps.Snapshot(TimeSpan.FromSeconds(1)));
        if (version != _pageVersion) return;
        List.Items.Clear();
        List.Items.Add(Btn("Measure again", () => { ShowPage(); return Task.CompletedTask; }));
        var tiles = new CardColumns { ThreeColumnsFrom = 900, Uniform = true };
        List.Items.Add(Frame(tiles));
        foreach (var a in apps)
        {
            var memory = (a.MemoryBytes / 1024d / 1024).ToString("N0", CultureInfo.CurrentCulture);
            var buttons = new List<UIElement>();
            if (a.Path is { Length: > 0 } path) buttons.Add(IconBtn("\uE8B7", $"Open the folder of {a.Name}", () => { OpenFileLocation(path); return Task.CompletedTask; }));
            if (!a.IsProtected) buttons.Add(Btn("End", async () =>
                {
                    if (!await AskAsync($"End {a.Name}?", "Anything unsaved in that app is lost.", "End task")) return;
                    var (ended, failed) = await Task.Run(() => RunningApps.End(a));
                    using (var log = new FileLog()) log.Write($"END TASK {a.ProcessName}: ended {ended}, failed {failed}");
                    if (failed > 0) Show(InfoBarSeverity.Warning, a.Name, "Some of it couldn't be ended. It may need administrator rights.");
                    ShowPage();
                }));
            var startsWithWindows = a.Path is not null && (_inventory?.StartupEntries ?? [])
                .Any(e => string.Equals(StartupCommand.ExecutablePath(e.Command), a.Path, StringComparison.OrdinalIgnoreCase));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var label = string.IsNullOrWhiteSpace(a.Name) ? a.ProcessName : a.Name;
            var title = Trimmed(label);
            title.FontSize = 18;
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            text.Children.Add(title);
            var use = Trimmed($"{a.CpuPercent:0.0}% · {memory} MB{(startsWithWindows ? " · at startup" : "")}");
            use.Style = (Style)Application.Current.Resources["ChipOff"];
            use.FontSize = 14;
            use.TextWrapping = TextWrapping.NoWrap; // one line, so every tile is the same height
            text.Children.Add(use);
            var icon = FileIcon(a.Path);
            icon.Width = icon.Height = 28;
            icon.VerticalAlignment = VerticalAlignment.Center; // the tiles are tall enough for it to show
            var card = Card(WithIcon(icon, text), Row([.. buttons]));
            card.Tag = $"{a.Name} {a.ProcessName}";
            ToolTipService.SetToolTip(card, $"{a.ProcessName}.exe{(a.Note is { Length: > 0 } n ? "\n" + n : "")}");
            tiles.Children.Add(card);
        }
        ApplySearch();
        FillPage(tiles);
    }

    /// <summary>One card per line, stretched down the window so a short list doesn't leave it half empty.</summary>
    private void FillWithCards()
    {
        var cards = List.Items.OfType<Border>().Where(b => b.Child is Grid).ToList();
        if (cards.Count == 0) return;
        var lines = new CardColumns { OneColumn = true, MaxFilledRow = 140, Uniform = true };
        foreach (var card in cards)
        {
            List.Items.Remove(card);
            var content = (Grid)card.Child;
            content.VerticalAlignment = VerticalAlignment.Center;
            foreach (var icon in content.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Image>())) icon.VerticalAlignment = VerticalAlignment.Center;
            lines.Children.Add(card);
        }
        List.Items.Add(Frame(lines));
        FillPage(lines);
    }

    /// <summary>Stretches the tiles down to the bottom of the window, and again when the window is resized.</summary>
    private void FillPage(CardColumns tiles)
    {
        void Fill()
        {
            var top = tiles.TransformToVisual(List).TransformPoint(default).Y;
            var height = List.ActualHeight - top - 12; // the frame's bottom padding and border
            if (top < 0 || height <= 0 || Math.Abs(height - tiles.FillHeight) < 1) return; // scrolled, or nothing new
            tiles.FillHeight = height;
            tiles.InvalidateMeasure();
        }
        void Resized(object sender, SizeChangedEventArgs e) => Fill();
        tiles.Loaded += (_, _) => { List.SizeChanged += Resized; Fill(); };
        tiles.Unloaded += (_, _) => List.SizeChanged -= Resized;
    }

    // ---------- Startup ----------

    private void ShowStartup()
    {
        if (_inventory is null) return;
        var deleted = _engine.Changes().Where(c => c.IsActive && c.TweakId == "startup.delete-entry").ToList();
        if (deleted.Count > 0)
            List.Items.Add(Btn($"Restore {deleted.Count} deleted", () => ChangeAsync("Restore deleted startup entries", "They start with Windows again.", "Restore",
                report => deleted.OrderByDescending(c => c.StartedAt).Select(c => _engine.Undo(c, report)).ToList().All(r => r.Success))));

        List.Items.Add(Row(
            Selector(_startupSource, v => { _startupSource = v; ShowPage(); }, "All", "Just you", "All users", "Folder"),
            Selector(_startupStatus, v => { _startupStatus = v; ShowPage(); }, "Any", "Enabled", "Disabled")));
        var disable = Def("startup.disable-entry");
        var deletable = _inventory.StartupEntries
            .Where(e => !Conditions.IsProtectedStartup(e) && Conditions.StartupTarget(e) is not null)
            .ToDictionary(e => e.Location + "|" + e.Name, e => (e.Name, Target: Conditions.StartupTarget(e)!));
        List.Items.Add(Row(
            Btn("Select all", () => { _pickedStartup.UnionWith(deletable.Keys); ShowPage(); return Task.CompletedTask; }),
            Btn("Delete selected", () =>
            {
                var chosen = deletable.Where(d => _pickedStartup.Contains(d.Key)).Select(d => d.Value).ToList();
                if (chosen.Count == 0) { Show(InfoBarSeverity.Warning, "Nothing selected", "Tick the entries you want to delete first."); return Task.CompletedTask; }
                _pickedStartup.Clear();
                return ChangeAsync($"Delete {chosen.Count} from startup", string.Join("\n", chosen.Select(c => "• " + c.Name)) + "\n\nEach is backed up first and can be restored.", "Delete",
                    report => chosen.Select(c => _engine.Apply(Def("startup.delete-entry"), c.Target, _inventory!, report).Success).ToList().All(ok => ok));
            }),
            Btn("Back up list", () => { BackupStartup(); return Task.CompletedTask; }),
            Btn("Startup folder", () => { OpenFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup)); return Task.CompletedTask; })));
        foreach (var e in _inventory.StartupEntries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var target = Conditions.StartupTarget(e);
            var isProtected = Conditions.IsProtectedStartup(e);
            var enabled = true;
            if (target is not null && !isProtected)
            {
                try
                {
                    var p = _engine.ProviderFor(disable);
                    enabled = p.Describe(disable, p.Read(disable, target)) != "Disabled at startup";
                }
                catch { /* unknown: show as enabled */ }
            }
            var source = e.Location.StartsWith("Startup folder", StringComparison.Ordinal) ? "Folder"
                : e.Location.Contains("just you", StringComparison.Ordinal) ? "Just you" : "All users";
            if (_startupSource != "All" && source != _startupSource) continue;
            if (_startupStatus != "Any" && (_startupStatus == "Enabled") != (enabled && !isProtected)) continue;
            var path = StartupCommand.ExecutablePath(e.Command);
            var text = Text(e.Name, e.Command, e.Location + (isProtected ? " · protected" : ""));
            if (path is not null)
            {
                var where = new HyperlinkButton { Content = "Open file location", Padding = new Thickness(0) };
                where.Click += (_, _) => OpenFileLocation(path);
                text.Children.Add(where);
            }
            FrameworkElement? control = null;
            if (target is not null && !isProtected)
            {
                var toggle = Switch(enabled, e.Name, () =>
                {
                    if (!enabled)
                    {
                        var change = _engine.Changes().LastOrDefault(c => c.IsActive && c.TweakId == disable.Id && c.TargetId == target.Id);
                        return RunAsync($"Enabling at startup: {e.Name}", report => change is not null
                            ? _engine.Undo(change, report).Success
                            : _engine.Apply(Def("startup.enable-entry"), target, _inventory!, report).Success);
                    }
                    return RunAsync($"Disabling at startup: {e.Name}", report => _engine.Apply(disable, target, _inventory!, report).Success);
                }, "Starts", "Disabled");
                control = Row(Tick(e.Name, _pickedStartup, e.Location + "|" + e.Name), toggle, Btn("Delete", () => ChangeAsync($"Delete {e.Name} from startup", "The entry is backed up first, so you can restore it from this page.", "Delete",
                    report => _engine.Apply(Def("startup.delete-entry"), target, _inventory!, report).Success)));
            }
            Item($"{e.Name} {e.Command}", WithIcon(FileIcon(path), text), control);
        }
    }

    // ---------- Store apps and Revo ----------

    private void ShowStoreApps()
    {
        if (_inventory is null) return;
        var removed = _engine.Changes().Where(c => c.IsActive && c.TweakId == "debloat.remove-app").ToList();
        if (removed.Count > 0)
            List.Items.Add(Btn($"Restore {removed.Count} removed", () => ChangeAsync("Restore removed Store apps", "Each one is registered again if Windows kept its files.", "Restore",
                report => removed.OrderByDescending(c => c.StartedAt).Select(c => _engine.Undo(c, report)).ToList().All(r => r.Success))));
        Note("Windows parts, the Store, Game Bar and security apps are protected and not listed.");
        var preinstalled = TweakCatalog.LoadDebloatList();
        var removable = _inventory.InstalledApps.DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Where(TweakCatalog.IsRemovableApp).ToList();
        List.Items.Add(Row(
            Btn("Select all", () => { _pickedStore.UnionWith(removable.Select(a => a.Name)); ShowPage(); return Task.CompletedTask; }),
            Btn("Clear", () => { _pickedStore.Clear(); ShowPage(); return Task.CompletedTask; }),
            Btn("Remove selected", () =>
            {
                var chosen = removable.Where(a => _pickedStore.Contains(a.Name)).Select(a => (a.Name, Title: string.IsNullOrWhiteSpace(a.DisplayName) ? a.Name : a.DisplayName!)).ToList();
                if (chosen.Count == 0) { Show(InfoBarSeverity.Warning, "Nothing selected", "Tick the apps you want to remove first."); return Task.CompletedTask; }
                _pickedStore.Clear();
                return ChangeAsync($"Remove {chosen.Count} apps", string.Join("\n", chosen.Select(c => "• " + c.Title)) + "\n\nRemoved for your account only.", "Remove",
                    report => chosen.Select(c => _engine.Apply(Def("debloat.remove-app"), new TweakTarget(c.Name, c.Title), _inventory!, report).Success).ToList().All(ok => ok));
            })));
        // Four across, one line each; the package name and where it came from are on hover.
        var tiles = new CardColumns { ThreeColumnsFrom = 760, FourColumnsFrom = 1000 };
        List.Items.Add(Frame(tiles));
        foreach (var a in removable.OrderBy(a => a.DisplayName ?? a.Name, StringComparer.OrdinalIgnoreCase))
        {
            var title = string.IsNullOrWhiteSpace(a.DisplayName) ? a.Name : a.DisplayName!;
            // Without a friendly name, drop the maker's prefix so the part that differs fits.
            var shown = title != a.Name ? title : System.Text.RegularExpressions.Regex.Replace(
                a.Name.Replace("MicrosoftWindows.", "").Replace("Microsoft.", "").Replace('.', ' '),
                "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " "); // "AV1VideoExtension" reads "AV1 Video Extension"
            var card = Card(Trimmed(shown), Row(Tick(title, _pickedStore, a.Name), IconBtn("\uE74D", $"Remove {title}", () => ChangeAsync($"Remove {title}", "Removed for your account only.", "Remove",
                report => _engine.Apply(Def("debloat.remove-app"), new TweakTarget(a.Name, title), _inventory!, report).Success))));
            card.Tag = $"{title} {a.Name}";
            ToolTipService.SetToolTip(card, preinstalled.ContainsKey(a.Name) ? $"{a.Name}\nCame with Windows" : a.Name);
            tiles.Children.Add(card);
        }

        var kept = _inventory.InstalledApps.DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Where(a => !TweakCatalog.IsRemovableApp(a))
            .Select(a => string.IsNullOrWhiteSpace(a.DisplayName) ? a.Name : a.DisplayName!).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (kept.Count > 0)
            List.Items.Add(new Expander
            {
                Header = $"Protected, can't be removed here ({kept.Count})",
                Content = Line(string.Join("\n", kept)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            });
    }

    private const string RevoId = "RevoUninstaller.RevoUninstaller";

    private void AddRevoCard()
    {
        var exe = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "VS Revo Group", "Revo Uninstaller", "RevoUnin.exe"))
            .FirstOrDefault(File.Exists);
        Item("Revo Uninstaller", Text("Revo Uninstaller", "Removes programs along with the files and registry entries they leave behind."),
            exe is not null
                ? Btn("Open", () => { Open(exe); return Task.CompletedTask; })
                : Btn("Install", () => ChangeAsync("Install Revo Uninstaller", "Downloaded from its publisher with winget.", "Install",
                    report => new Winget(AppCatalog.Load()).Install(RevoId, line => Say(report, StepKind.Working, line)) == 0)));
    }

    // ---------- Install apps ----------

    /// <summary>One app: click to pick it. A tick at the end means it's already installed.</summary>
    private Microsoft.UI.Xaml.Controls.Primitives.ToggleButton AppTile(AppEntry a, bool has)
    {
        // A light plate, so dark logos show on the dark theme.
        var image = AppIcon(a.Id);
        image.Width = image.Height = 16;
        var plate = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 236, 236, 240)),
            Child = image,
        };
        // No logo for this one: show its first letter.
        if (image.Source is null)
            plate.Child = new TextBlock
            {
                Text = a.Name[..1].ToUpperInvariant(), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };

        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(plate);
        var name = Trimmed(a.Name);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        if (has)
        {
            var mark = new FontIcon { Glyph = "\uE73E", FontSize = 12 };
            Grid.SetColumn(mark, 2);
            grid.Children.Add(mark);
        }

        var tile = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
        {
            Content = grid, IsChecked = _pickedApps.Contains(a.Id), Padding = new Thickness(5, 1, 7, 2), Margin = new Thickness(0, 1, 0, 1), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Tag = $"{a.Name} {a.Description} {a.Category}",
        };
        tile.Checked += (_, _) => _pickedApps.Add(a.Id);
        tile.Unchecked += (_, _) => _pickedApps.Remove(a.Id);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile, has ? $"{a.Name}, installed" : a.Name);
        ToolTipService.SetToolTip(tile, $"{a.Name}{(has ? " (installed)" : "")}\n{a.Description}");
        return tile;
    }

    private async Task ShowAppsAsync()
    {
        var version = _pageVersion;
        if (!Winget.IsAvailable) { Note("winget (App Installer) isn't installed. Get 'App Installer' from the Microsoft Store."); return; }
        var catalog = AppCatalog.Load();
        var winget = new Winget(catalog);
        if (_installedApps is null)
        {
            Note("Checking which apps are already installed…");
            HashSet<string> found;
            try { found = await Task.Run(() => winget.InstalledIds()); }
            catch { found = new(StringComparer.OrdinalIgnoreCase); }
            _installedApps = found;
            if (version != _pageVersion) return;
            List.Items.Clear();
        }
        List.Items.Add(Row(
            Btn("Install selected", () => AppBatchAsync(winget, catalog.Where(a => _pickedApps.Contains(a.Id) && !_installedApps!.Contains(a.Id)).ToList(), install: true)),
            Btn("Uninstall selected", () => AppBatchAsync(winget, catalog.Where(a => _pickedApps.Contains(a.Id) && _installedApps!.Contains(a.Id)).ToList(), install: false)),
            Btn("Clear", () => { _pickedApps.Clear(); ShowPage(); return Task.CompletedTask; }),
            new TextBlock { Text = "Click apps to pick them. A tick means you have it.", VerticalAlignment = VerticalAlignment.Center }));
        // One row per category, so the whole list fits with little or no scrolling.
        _appRows.Clear();
        var rows = new StackPanel();
        foreach (var group in catalog.GroupBy(a => a.Category))
        {
            var all = new HyperlinkButton
            {
                Content = new TextBlock { Text = group.Key, TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"] },
                Padding = new Thickness(2), VerticalAlignment = VerticalAlignment.Center,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(all, $"Select all {group.Key}");
            ToolTipService.SetToolTip(all, $"Select all {group.Key}");
            all.Click += (_, _) => { _pickedApps.UnionWith(group.Select(a => a.Id)); ShowPage(); };

            var tiles = new CardColumns { MinColumnWidth = 150 };
            foreach (var a in group.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
                tiles.Children.Add(AppTile(a, _installedApps.Contains(a.Id)));

            var line = new Grid { ColumnSpacing = 10 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.Children.Add(all);
            Grid.SetColumn(tiles, 1);
            line.Children.Add(tiles);
            // A rule and some room between categories, so it's clear which apps go with which name.
            var section = new Border
            {
                Child = line, Padding = new Thickness(0, 9, 0, 9), BorderThickness = new Thickness(0, rows.Children.Count == 0 ? 0 : 1, 0, 0),
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            };
            rows.Children.Add(section);
            _appRows.Add((section, tiles));
        }
        List.Items.Add(Frame(rows));
        ApplySearch();
    }

    private async Task AppBatchAsync(Winget winget, IReadOnlyList<AppEntry> apps, bool install)
    {
        var verb = install ? "Install" : "Uninstall";
        if (apps.Count == 0) { Show(InfoBarSeverity.Warning, "Nothing to do", $"Tick the apps you want to {verb.ToLowerInvariant()} first."); return; }
        if (_busy || !await AskAsync($"{verb} {apps.Count} apps?", string.Join("\n", apps.Select(a => "• " + a.Name)) + "\n\nwinget gets each one from its publisher. Installing means you accept its licence.", verb)) return;
        _pickedApps.Clear();
        await RunAsync($"{verb}ing {apps.Count} apps", report =>
        {
            var ok = true;
            foreach (var a in apps)
            {
                void Out(string line) => Say(report, StepKind.Working, line);
                var code = install ? winget.Install(a.Id, Out) : winget.Uninstall(a.Id, Out);
                Say(report, code == 0 ? StepKind.Done : StepKind.Error, code == 0 ? $"{a.Name}: done." : $"{a.Name}: winget exit code {code}.");
                ok &= code == 0;
            }
            _installedApps = null;
            return ok;
        });
    }

    // ---------- Devices ----------

    private async Task ShowDevicesAsync()
    {
        var version = _pageVersion;
        Note("Reading devices…");
        var (pci, others) = await Task.Run(() => (PciDevices.List(), PciDevices.Disableable()));
        if (version != _pageVersion) return;
        List.Items.Clear();
        Note("Changes here need a restart and can be undone on the Changes page.");
        Heading2("Interrupts");
        Note("MSI mode changes how a device signals the processor. Priority and CPUs set how urgently its signals are handled, and on which cores. " +
             "Heads up: a wrong choice can stop the device working or add stutter, so change one thing at a time and test.");
        foreach (var d in pci)
        {
            var msi = d.MsiSupported == true;
            var warning = d.MsiSupported is null && d.MessageLimit is null ? "Its driver doesn't say it supports MSI mode. Turning it on may stop the device working." : "";
            var text = Text(d.Name, Core.Presentation.SettingHelp.ForDeviceClass(d.PnpClass) is { Length: > 0 } what ? what : d.PnpClass, warning);

            var priority = Choice($"Priority for {d.Name}", ["Default priority", "Low", "Normal", "High"], d.DevicePriority is int p and >= 1 and <= 3 ? p : 0,
                i => DeviceChange(d.InstanceId, d.Name, "device.interrupt-priority", i == 0 ? SettingValue.Absent : SettingValue.Of(i.ToString()), "Interrupt priority"));
            var core = CorePicker(d);
            text.Children.Add(Row(priority, core));

            Item($"{d.Name} {d.PnpClass}", text, Switch(msi, $"MSI mode for {d.Name}",
                () => DeviceChange(d.InstanceId, d.Name, "device.msi-mode", SettingValue.Of(msi ? "0" : "1"), "MSI mode"), "MSI on", "MSI off"));
        }
        Heading2("Turn devices off");
        foreach (var d in others)
            Item($"{d.Name} {d.PnpClass}", Text(d.Name, Core.Presentation.SettingHelp.ForDeviceClass(d.PnpClass) is { Length: > 0 } use ? use : d.PnpClass, d.Note), Switch(d.Enabled, d.Name,
                () => DeviceChange(d.InstanceId, d.Name, "device.enabled", SettingValue.Of(d.Enabled ? "Disabled" : "Enabled"), "Device")));
        CardsInColumns();
        ApplySearch();
    }

    /// <summary>Tick any mix of CPUs for a device's interrupts, or hand the choice back to Windows.</summary>
    private DropDownButton CorePicker(PciDevice d)
    {
        var count = Math.Min(Environment.ProcessorCount, 64);
        var current = d.DevicePolicy == 4 ? d.AffinityMask ?? 0 : 0;
        var grid = new Grid { ColumnSpacing = 8 };
        for (var c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var boxes = new List<CheckBox>();
        for (var i = 0; i < count; i++)
        {
            if (i % 4 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var box = new CheckBox { Content = $"CPU {i}", MinWidth = 80, IsChecked = (current & (1UL << i)) != 0 };
            Grid.SetRow(box, i / 4);
            Grid.SetColumn(box, i % 4);
            grid.Children.Add(box);
            boxes.Add(box);
        }

        var flyout = new Flyout();
        Task Set(SettingValue value)
        {
            flyout.Hide();
            return DeviceChange(d.InstanceId, d.Name, "device.interrupt-affinity", value, "Interrupt CPUs");
        }
        var apply = Btn("Apply", () =>
        {
            ulong mask = 0;
            for (var i = 0; i < boxes.Count; i++)
                if (boxes[i].IsChecked == true) mask |= 1UL << i;
            if (mask == 0) { flyout.Hide(); Show(InfoBarSeverity.Warning, "No CPU ticked", "Tick at least one, or press Windows picks."); return Task.CompletedTask; }
            return Set(SettingValue.Of($"4:{mask:x}"));
        });

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 320 });
        panel.Children.Add(Row(apply,
            Btn("All", () => { boxes.ForEach(b => b.IsChecked = true); return Task.CompletedTask; }),
            Btn("None", () => { boxes.ForEach(b => b.IsChecked = false); return Task.CompletedTask; }),
            Btn("Windows picks", () => Set(SettingValue.Absent))));
        flyout.Content = panel;
        // Without this the flyout is capped narrower than four columns of boxes.
        var wide = new Style(typeof(FlyoutPresenter));
        wide.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 520d));
        flyout.FlyoutPresenterStyle = wide;

        var cores = Enumerable.Range(0, count).Where(i => (current & (1UL << i)) != 0).ToList();
        var label = cores.Count == 0 ? "Windows picks the CPU" : cores.Count == count ? "All CPUs" : cores.Count <= 4 ? $"CPU {string.Join(", ", cores)}" : $"{cores.Count} CPUs";
        var button = new DropDownButton { Content = label, Flyout = flyout, MinWidth = 140 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"CPUs for {d.Name}: {label}");
        return button;
    }

    /// <summary>Puts each run of cards side by side, so a long page scrolls half as far.</summary>
    private void CardsInColumns()
    {
        CardColumns? columns = null;
        for (var i = 0; i < List.Items.Count; i++)
        {
            if (List.Items[i] is not Border card) { columns = null; continue; }
            List.Items.RemoveAt(i);
            if (columns is null) List.Items.Insert(i, columns = new CardColumns());
            else i--;
            columns.Children.Add(card);
        }
        for (var i = 0; i < List.Items.Count; i++)
            if (List.Items[i] is CardColumns run) { List.Items.RemoveAt(i); List.Items.Insert(i, Frame(run)); }
    }

    /// <summary>The same frame the named groups have, so every page looks alike.</summary>
    private static Border Frame(Panel content) => new() { Child = content, Style = (Style)Application.Current.Resources["GroupFrame"] };

    /// <summary>Frames each run of full-width cards, for lists that read better one per line.</summary>
    private void FrameCards()
    {
        StackPanel? stack = null;
        for (var i = 0; i < List.Items.Count; i++)
        {
            if (List.Items[i] is not Border { Child: Grid } card) { stack = null; continue; }
            List.Items.RemoveAt(i);
            if (stack is null) List.Items.Insert(i, Frame(stack = new StackPanel()));
            else i--;
            stack.Children.Add(card);
        }
    }

    private static ComboBox Choice(string name, IReadOnlyList<string> items, int selected, Func<int, Task> picked)
    {
        var box = new ComboBox { MinWidth = 140 };
        foreach (var i in items) box.Items.Add(i);
        box.SelectedIndex = selected < items.Count ? selected : 0;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, name);
        box.SelectionChanged += async (_, _) => await picked(box.SelectedIndex);
        return box;
    }

    private Task DeviceChange(string id, string name, string tweak, SettingValue value, string what) =>
        ChangeAsync($"Change {what.ToLowerInvariant()}: {name}", Def(tweak).Description, "Change",
            report => _engine.Apply(Def(tweak), new TweakTarget(id, name), _inventory!, report, value).Success);

    // ---------- Cleaner ----------

    private void ShowCleaner()
    {
        Note("Frees space from temporary files, error reports and caches. Deleted files can't be brought back.");
        var picks = new List<(CleanCategory Category, CheckBox Box, TextBlock Size)>();
        var analyze = new Button { Content = "Analyze" };
        var clean = new Button { Content = "Clean selected" };
        List.Items.Add(Row(analyze, clean));
        foreach (var c in Cleaner.Categories())
        {
            var box = new CheckBox { IsChecked = c.DefaultOn, MinWidth = 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, c.Title);
            var text = Text(c.Title, c.Description);
            var size = Line("Not analyzed yet");
            text.Children.Add(size);
            picks.Add((c, box, size));
            Item($"{c.Title} {c.Description}", text, box);
        }
        analyze.Click += async (_, _) =>
        {
            analyze.IsEnabled = false;
            foreach (var p in picks)
            {
                p.Size.Text = "Measuring…";
                var m = await Task.Run(() => { try { return Cleaner.Measure(p.Category); } catch { return new CleanMeasure(0, 0, true); } });
                p.Size.Text = m.Files == 0 ? m.Unreadable ? "Needs administrator to measure" : "Nothing to clean" : $"{Cleaner.Size(m.Bytes)} in {m.Files:N0} files";
            }
            analyze.IsEnabled = true;
        };
        clean.Click += async (_, _) =>
        {
            var chosen = picks.Where(p => p.Box.IsChecked == true).Select(p => p.Category).ToList();
            if (_busy || chosen.Count == 0 || !await AskAsync("Clean the selected items?", string.Join("\n", chosen.Select(c => "• " + c.Title)) + "\n\nDeleted files can't be brought back.", "Clean")) return;
            await RunAsync("Cleaning", report => Clean(chosen, report));
        };
    }

    private bool Clean(IReadOnlyList<CleanCategory> chosen, Action<EngineStep> report)
    {
        long freed = 0;
        var ok = true;
        foreach (var c in chosen)
            freed += Cleaner.Clean(c, includeAdminRoots: ProcessElevator.IsProcessElevated(), line => Say(report, StepKind.Working, line)).BytesFreed;
        var admin = chosen.Where(c => c.AnyAdmin && !c.IsRecycleBin).Select(c => c.Id).ToList();
        if (admin.Count > 0 && !ProcessElevator.IsProcessElevated())
        {
            try { freed += Cleaner.CleanElevated(Environment.ProcessPath!, admin).BytesFreed; }
            catch (Exception ex) { Say(report, StepKind.Error, ex.Message); ok = false; }
        }
        var summary = $"Freed {Cleaner.Size(freed)}.";
        _engine.RecordOneOff("cleaner.run", "Cleaner", string.Join(", ", chosen.Select(c => c.Title)), Cleaner.Size(freed) + " freed", summary);
        Say(report, StepKind.Done, summary);
        return ok;
    }

    // ---------- Hosts ----------

    private void ShowHosts()
    {
        string content;
        try { content = File.Exists(HostsFile.DefaultPath) ? File.ReadAllText(HostsFile.DefaultPath) : ""; }
        catch (Exception ex) { Note($"Couldn't read the hosts file: {ex.Message}"); return; }

        Task Edit(string title, Func<string, string> edit)
        {
            string updated;
            try { updated = edit(content); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Show(InfoBarSeverity.Error, title, ex.Message);
                ShowPage();
                return Task.CompletedTask;
            }
            return ChangeAsync(title, "The file is saved first, so you can undo this on the Changes page. Windows asks for administrator permission.", "Change",
                report => _engine.Apply(Def("hosts.edit"), TweakTarget.System with { Label = "hosts file" }, _inventory!, report, SettingValue.Of(updated)).Success);
        }

        var host = new TextBox { PlaceholderText = "Site to block, for example ads.example.com", Width = 320 };
        var address = new TextBox { Text = "0.0.0.0", Width = 140 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(address, "Address to send it to");
        List.Items.Add(Row(host, address, Btn("Add", () =>
        {
            var name = host.Text.Trim();
            var to = address.Text.Trim().Length == 0 ? "0.0.0.0" : address.Text.Trim();
            if (HostsFile.Problem(to, name) is { } problem) { Show(InfoBarSeverity.Error, "Can't add that", problem); return Task.CompletedTask; }
            var warning = HostsFile.Warning(name);
            return Edit(warning is null ? $"Block or redirect {name}" : $"{warning} Still change {name}", c => HostsFile.Add(c, to, name, "added by Port of Tweaks Util"));
        }), Btn("Block Windows telemetry", () => Edit("Block Windows telemetry servers", c => HostsPresets.Apply(c, HostsPresets.WindowsTelemetry).Content))));

        List.Items.Add(Row(Btn("Refresh", () => { ShowPage(); return Task.CompletedTask; }),
            Btn("Open folder", () => { OpenFileLocation(HostsFile.DefaultPath); return Task.CompletedTask; })));
        var entries = HostsFile.Parse(content)
            .Where(e => e.Enabled || !e.Hosts.All(h => h == "localhost" || h.EndsWith("acme.com", StringComparison.OrdinalIgnoreCase))).ToList();
        if (entries.Count == 0) Item("", Text("Nothing is blocked or redirected", "Add a site above and it is listed here, with a switch and a Remove button."));
        foreach (var entry in entries)
        {
            var names = string.Join(", ", entry.Hosts);
            Item($"{names} {entry.Address}", Text(names, $"{(entry.IsBlock ? "Blocked" : "Redirected")} · {entry.Address}", entry.Comment ?? ""),
                Row(Switch(entry.Enabled, names, () => Edit($"Turn {(entry.Enabled ? "off" : "on")} {names}", c => HostsFile.SetEnabled(c, entry.LineIndex, !entry.Enabled))),
                    Btn("Remove", () => Edit($"Remove {names}", c => HostsFile.Remove(c, entry.LineIndex)))));
        }
    }

    // ---------- Guides ----------

    private static HyperlinkButton Link(string text, string url)
    {
        var link = new HyperlinkButton { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Padding = new Thickness(0) };
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps) link.NavigateUri = uri;
        return link;
    }

    private void ShowGuides()
    {
        string[] levels = ["Windows settings", "Also BIOS settings", "Also overclocking", "Also firmware"];
        var level = Choice("Which guides to show", levels, Math.Clamp(_settings.RiskTolerance, 0, 3), i =>
        {
            _settings.RiskTolerance = i;
            _settings.Save();
            ShowPage();
            return Task.CompletedTask;
        });
        Item("", Text("How far to go", "Guides above this level are hidden."), level);
        if (_inventory is not null) List.Items.Add(DeviceSelector());

        if (_inventory is null) return;
        string[] groups = ["Start here: measure first", "Windows, privacy and apps", "Graphics cards and display", "BIOS, overclocking and firmware", "Special cases"];
        static int GroupOf(string category) => category switch
        {
            "Measuring" => 0,
            "Graphics" or "NVIDIA" or "AMD" or "Display" or "Drivers" => 2,
            "BIOS" or "Overclocking" or "Firmware" => 3,
            "Older PCs" or "Laptop" or "Devices" => 4,
            _ => 1,
        };
        var shown = _engine.Catalog.Guides.Where(g => g.Risk <= _settings.RiskTolerance && Conditions.Check(g, View, TweakTarget.System).Applies)
            .OrderBy(g => GroupOf(g.Category)).ThenBy(g => g.Category).ThenBy(g => g.Risk).ToList();
        // One collapsed section per group, and one collapsed row per guide, so the page is a short list instead of a long scroll.
        foreach (var group in shown.GroupBy(g => GroupOf(g.Category)))
        {
            var guides = new CardColumns { ExpandersSpanAll = false };
            foreach (var g in group)
            {
                var body = new StackPanel { Spacing = 6 };
                body.Children.Add(Line(g.Description, "BodyTextBlockStyle"));
                foreach (var (step, i) in g.Steps.Select((s, i) => (s, i))) body.Children.Add(Line($"{i + 1}. {step}", "BodyTextBlockStyle"));
                foreach (var link in g.Links) body.Children.Add(Link(link, link));
                if (g.Open.Length > 0 && CanOpen(g.Open))
                {
                    var open = new HyperlinkButton { Content = "Open in Windows", Padding = new Thickness(0) };
                    open.Click += (_, _) => Open(g.Open);
                    body.Children.Add(open);
                }
                guides.Children.Add(new Expander { Header = Line(g.Title, "BodyStrongTextBlockStyle"), Content = body, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left });
            }
            var section = new Expander
            {
                Header = $"{groups[group.Key]} ({group.Count()})",
                Content = guides,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            Item(string.Join(' ', group.Select(g => $"{g.Title} {g.Description}")), section);
        }

        // The "won't do" list is long, so it sits in one collapsed section.
        var myths = new StackPanel { Spacing = 10 };
        foreach (var myth in TweakCatalog.LoadMyths())
        {
            var text = Text(myth.Title, myth.Verdict, myth.Why);
            if (myth.Link is { Length: > 0 } url) text.Children.Add(Link("Source", url));
            myths.Children.Add(text);
        }
        Item("won't do myths verdict", new Expander
        {
            Header = "Tweaks this app won't do, and why",
            Content = myths,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        });
    }

    // ---------- Report ----------

    private void ShowReport()
    {
        if (_inventory is null || _health is null) return;
        var inventory = _inventory;
        var health = _health;

        Task Save(string extension, Func<string> render)
        {
            try
            {
                var file = Path.Combine(AppPaths.ReportFolder(), $"PoTU-report-{inventory.CollectedAt:yyyy-MM-dd_HHmm}.{extension}");
                File.WriteAllText(file, render(), new UTF8Encoding(false));
                Show(InfoBarSeverity.Success, "Report saved", file);
            }
            catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't save the report", ex.Message); }
            return Task.CompletedTask;
        }

        Item("", Text("Save a report", "Everything on these pages, as a file you can keep or share."), Row(
            Btn("HTML", () => Save("html", () => HtmlReport.FromMarkdown(MarkdownReport.Render(inventory, health, _engine.Changes())))),
            Btn("Markdown", () => Save("md", () => MarkdownReport.Render(inventory, health, _engine.Changes()))),
            Btn("JSON", () => Save("json", () => Json.Report(inventory, health))),
            Btn("Open folder", () =>
            {
                Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("explorer.exe"), $"\"{AppPaths.ReportFolder()}\"") { UseShellExecute = false })?.Dispose();
                return Task.CompletedTask;
            })));
    }
}
