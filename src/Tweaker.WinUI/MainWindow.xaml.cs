using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tweaker.Core;
using Tweaker.Apply;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.WinUI;

public sealed partial class MainWindow : Window
{
    private const string ChangesPage = "changes";
    private const string OptionsPage = "options";
    private const string ReopenOptions = "--options";

    // In menu order. Sections not listed here (the startup entries) belong to pages that haven't moved yet.
    private static readonly (string Section, string Name, string Glyph)[] Sections =
    [
        ("windows", "Windows", "\uE770"), ("gpu", "Graphics", "\uE7F4"), ("power", "Power", "\uE945"), ("storage", "Storage", "\uEDA2"),
        ("network", "Network", "\uE968"), ("devices", "Devices", "\uE772"), ("timers", "Timers", "\uE916"), ("services", "Services", "\uE713"),
        ("registry_kernel", "Registry & Kernel", "\uE943"), ("privacy", "Privacy", "\uE72E"), ("repair", "Repair", "\uE90F"),
        ("debloat", "Debloat", "\uE74D"), ("browser", "Browser", "\uE774"),
    ];

    private readonly UserSettings _settings = UserSettings.Load();

    private readonly ProcessElevator _elevator = new(Environment.ProcessPath!);
    private readonly TweakEngine _engine;
    private SystemInventory? _inventory;
    private IReadOnlyList<TweakRow> _rows = [];
    private bool _busy;
    private bool _offeredRestorePoint;
    private NavigationViewItem? _help;
    private readonly Image _brandIcon = new() { Width = 32, Height = 32 };
    private string _iconPath = Path.Combine(AppContext.BaseDirectory, "port.png");

    public MainWindow()
    {
        InitializeComponent();
        Title = "Port of Tweaks Util";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "app.ico"));
        _engine = new TweakEngine(TweakCatalog.LoadEmbedded(), ProviderRegistry.Create(), new FileJournalStore(),
            _elevator, ProviderRegistry.CreateActions());
        Nav.PaneTitle = "";
        Nav.PaneHeader = Brand();
        ApplyTheme();
        Root.Loaded += async (_, _) =>
        {
            await ShowPictureAsync();
            await ThemeIconAsync();
            RemoveContentLayer(Nav);
            PlaySplash();
            if (_settings.ScanOnLaunch) await ScanAsync();
            else { BuildNavigation(); ShowPage(); }
        };
    }

    private StackPanel Brand()
    {
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        _brandIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(_iconPath));
        brand.Children.Add(_brandIcon);
        var name = Line("Port of Tweaks", "BodyStrongTextBlockStyle");
        name.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(name);
        return brand;
    }

    private async Task ThemeIconAsync()
    {
        try
        {
            var (png, ico) = await Palette.IconAsync(_iconPath, _settings.Theme, Core.Product.DataFolder);
            _iconPath = png;
            _brandIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(png));
            AppWindow.SetIcon(ico);
        }
        catch (Exception ex)
        {
            using var log = new FileLog(); // the built-in icon stays
            log.Write($"WARN theme icon: {ex.Message}");
        }
    }

    /// <summary>The menu control draws a see-through white sheet behind each page, which made it a different shade.</summary>
    private static void RemoveContentLayer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Grid { Name: "ContentGrid" } grid) grid.Background = null;
            else RemoveContentLayer(child);
        }
    }

    private string Page => (Nav.SelectedItem as NavigationViewItem)?.Tag as string ?? "";

    private async Task ScanAsync()
    {
        SetBusy(true);
        Show(InfoBarSeverity.Informational, "Scanning your PC", "Reading hardware and current settings. Nothing is changed.");
        try
        {
            (_inventory, _health) = await Task.Run(() =>
            {
                using var log = new FileLog();
                var inventory = InventoryCollector.Collect(log.Write);
                return (inventory, Tweaker.Core.Health.HealthEngine.Evaluate(inventory));
            });
            // The health check is ready now, so show it while the current settings are still being read.
            BuildNavigation();
            UpdateBadges();
            ShowPage();
            Show(InfoBarSeverity.Informational, "Reading your current settings", "The Dashboard is ready. The tweak pages fill in in a moment.");
            await ReadRowsAsync();
            Status.IsOpen = false;
            if (_engine.Incomplete().Count is var cut and > 0)
                Show(InfoBarSeverity.Warning, "A change was interrupted",
                    $"{cut} change{(cut == 1 ? " was" : "s were")} still in progress when the app last closed. Undo on the Changes page.");
        }
        catch (Exception ex)
        {
            Show(InfoBarSeverity.Error, "The scan didn't finish", $"{ex.Message} Nothing on your PC was changed.");
        }
        finally { SetBusy(false); }
    }

    /// <summary>Reading current values starts PowerShell, netsh and WMI calls, so it runs off the UI thread.</summary>
    private async Task ReadRowsAsync()
    {
        var inventory = _inventory!;
        _rows = await Task.Run(() => _engine.Evaluate(inventory));
        _otherRows = null;
        BuildNavigation();
        UpdateBadges();
        ShowPage();
    }

    /// <summary>Counts in the menu: recommended switches per tweak page, and health findings on the Dashboard.</summary>
    private void UpdateBadges()
    {
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            var tag = item.Tag as string;
            var count = tag == "dashboard"
                ? DashboardFindings().Count
                : _rows.Count(r => r.Definition.Section == tag && r.Definition.Kind != TweakKind.Guide && r.State == RowState.Recommended);
            item.InfoBadge = count > 0 ? new InfoBadge { Value = count } : null;
        }
        // The Changes entry shows how many changes this app has made that can still be undone.
        var undoable = _engine.Changes().Count(c => c.State == ChangeState.Applied && c.CanUndo);
        foreach (var item in Nav.FooterMenuItems.OfType<NavigationViewItem>().Where(i => i.Tag as string == ChangesPage))
            item.InfoBadge = undoable > 0 ? new InfoBadge { Value = undoable } : null;
    }

    private void BuildNavigation()
    {
        if (Nav.MenuItems.Count > 0) return;

        void Group(string name, params (string Name, string Tag, string Glyph)[] pages)
        {
            Nav.MenuItems.Add(new NavigationViewItemHeader { Content = name });
            foreach (var p in pages) Nav.MenuItems.Add(NavItem(p.Name, p.Tag, p.Glyph));
        }
        Group("Overview", ("Dashboard", "dashboard", "\uE80F"), ("Hardware", "hardware", "\uE950"));
        Group("Apps", ("Running apps", "running", "\uE9D9"), ("Startup", "startup", "\uE7E8"), ("Store apps", "store", "\uE719"), ("Install apps", "install", "\uE896"));
        Group("Tweaks", [.. Sections.Select(s => (s.Name, s.Section, s.Glyph))]);
        Group("Tools", ("Cleaner", "cleaner", "\uEA99"), ("Hosts file", "hosts", "\uE774"));
        Nav.FooterMenuItems.Add(NavItem("Changes", ChangesPage, "\uE7A7"));
        // Help sits between Changes and Options and drops down a small menu, so those two never get pushed out of view.
        _help = NavItem("Help", "help", "\uE897");
        _help.SelectsOnInvoked = false; // clicking Help only drops the menu down; the page changes when one is picked
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Right };
        // The menu's own see-through backdrop looks black on top of a theme, so give it the theme's colours.
        menu.SystemBackdrop = null;
        var presenter = new Style(typeof(MenuFlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Card));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, Palette.Stroke));
        menu.MenuFlyoutPresenterStyle = presenter;
        foreach (var (name, tag) in new[] { ("Guides", "guides"), ("Report", "report") })
        {
            var entry = new MenuFlyoutItem { Text = name };
            entry.Click += (_, _) => OpenHelp(tag);
            menu.Items.Add(entry);
        }
        Nav.ItemInvoked += (_, e) => { if (ReferenceEquals(e.InvokedItemContainer, _help)) menu.ShowAt(_help); };
        Nav.FooterMenuItems.Add(_help);
        Nav.FooterMenuItems.Add(NavItem("Options", OptionsPage, "\uE790"));
        Nav.SelectedItem = Environment.GetCommandLineArgs().Contains(ReopenOptions)
            ? Nav.FooterMenuItems[^1]
            : Nav.MenuItems.OfType<NavigationViewItem>().First();
    }

    private void OpenHelp(string page)
    {
        _help!.Tag = page;
        if (ReferenceEquals(Nav.SelectedItem, _help)) ShowPage();
        else
        {
            // The menu refuses to select an item that can't be clicked into, so allow it just for this.
            _help.SelectsOnInvoked = true;
            Nav.SelectedItem = _help; // selecting it shows the page
            _help.SelectsOnInvoked = false;
        }
    }

    private void OnNavigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args) => ShowPage();

    private void ShowPage()
    {
        _pageVersion++;
        KeepScroll();
        Heading.Text = Page switch
        {
            "guides" => "Guides",
            "report" => "Report",
            _ => (Nav.SelectedItem as NavigationViewItem)?.Content as string ?? "",
        };
        List.Items.Clear();
        var changes = _engine.Changes();
        UndoAllButton.IsEnabled = !_busy && changes.Any(c => c.CanUndo);
        if (_inventory is null && Page is not (OptionsPage or ChangesPage or "hosts" or "cleaner"))
        {
            Item("", Text("Health first", "Crashes, hardware errors, drives, RAM speed and refresh rate are checked before any tuning."));
            Item("", Text("Evidence, not placebo", "Only changes that are documented or measured on your PC. There is no 'optimize everything' button."));
            Item("", Text("Safe to run", "The scan only reads: no administrator rights, nothing sent online, nothing changed."));
            Item("", Text("Nothing scanned yet", "Scanning reads your hardware and settings. It changes nothing."), Btn("Scan my PC", ScanAsync));
            return;
        }
        switch (Page)
        {
            case OptionsPage: ShowOptions(); break;
            case ChangesPage:
                var unfinished = changes.Where(c => c.IsIncomplete || (c.State == ChangeState.Failed && c.CanUndo)).ToList();
                if (unfinished.Count > 0)
                    List.Items.Add(Btn($"Put back {unfinished.Count} unfinished", () => RunAsync("Restoring unfinished changes",
                        report => unfinished.Select(c => _engine.Undo(c, report)).ToList().All(r => r.Success))));
                List.Items.Add(Btn("Open change log folder", () => { OpenFolder(FileJournalStore.DefaultPath); return Task.CompletedTask; }));
                foreach (var change in changes.OrderByDescending(c => c.StartedAt)) List.Items.Add(ChangeCard(change));
                if (changes.Count == 0) Item("", Text("Nothing has been changed yet", "Every change you make is listed here with an Undo button."));
                FrameCards();
                break;
            case "dashboard": ShowDashboard(); FrameCards(); break;
            case "hardware": ShowHardware(); break;
            case "running": Load(ShowRunningAsync); break;
            case "startup": ShowStartup(); FillWithCards(); break;
            case "store": ShowStoreApps(); break;
            case "install": Load(ShowAppsAsync); break;
            case "devices": ShowSwitches(); Load(ShowDevicesAsync); return;
            case "network": ShowSwitches(); Load(ShowAdaptersAsync); return;
            case "cleaner": ShowCleaner(); CardsInColumns(); break;
            case "hosts": ShowHosts(); FrameCards(); break;
            case "guides": ShowGuides(); break;
            case "report": ShowReport(); break;
            default: ShowSwitches(); break;
        }
        ApplySearch();
    }

    /// <summary>Pages that have to ask Windows something first. A failure shows on the page instead of ending the app.</summary>
    private async void Load(Func<Task> page)
    {
        try { await page(); }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't load this page", ex.Message); }
    }

    /// <summary>Catalog switches, one section per topic (see Topics.cs).</summary>
    private void ShowSwitches()
    {
        if (PageIntros.TryGetValue(Page, out var intro)) Note(intro);
        List.Items.Add(DeviceSelector());
        AddPageTools();
        if (Page == "gpu" && _inventory is { } inv)
        {
            // Say plainly which card this PC has, so the NVIDIA / AMD / Intel labels on the cards make sense.
            var cards = inv.Gpus.Where(g => g.IsPhysical).Select(g => g.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            Note(cards.Count > 0
                ? $"Your graphics card: {string.Join(" and ", cards)}. Only tweaks for this card are shown, and each one says which brand it is for."
                : "No graphics card was detected, so only the tweaks that work on any card are shown.");
        }

        if (ViewingOther && _otherRows is null) { Load(ReadOtherRowsAsync); Note("Reading…"); return; }
        var source = ViewingOther ? _otherRows! : _rows;
        var rows = source.Where(r => r.Definition.Section == Page && r.Definition.Kind != TweakKind.Guide && r.Definition.Target != "startup").ToList();
        if (rows.Count == 0) { if (_busy && _rows.Count == 0) Note("Still reading your settings. This page fills in by itself."); return; }
        if (ViewingOther)
            Note($"This PC is a {(IsLaptop ? "laptop" : "desktop")}, so the {(ViewingLaptop ? "laptop" : "desktop")} list is for looking only. Switch back to make changes.");
        List.Items.Add(Selector(_filter, v => { _filter = v; ShowPage(); }, "All", "To do", "Applied", "Already set"));

        var recommended = rows.Where(r => !ViewingOther && r.State == RowState.Recommended).ToList();
        if (recommended.Count > 0) List.Items.Add(Btn($"Apply recommended ({recommended.Count})", () => ApplyRecommendedAsync(recommended)));

        bool Actionable(TweakRow r) => r.Definition.Kind == TweakKind.Action ? r.State == RowState.Optional : r.CanToggle || NeedsAdminRestart(r);
        var shown = rows.Where(PassesFilter).ToList();
        if (shown.Count == 0) Note("Nothing matches this filter.");
        else AddTopics(shown, Actionable);
    }

    private async Task ReadOtherRowsAsync()
    {
        var view = View;
        _otherRows = await Task.Run(() => _engine.Evaluate(view));
        ShowPage();
    }

    private static Border Card(UIElement text, FrameworkElement? control)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
        return new Border { Child = grid, Style = (Style)Application.Current.Resources["CardStyle"] };
    }

    private static TextBlock Line(string text, string style = "CaptionTextBlockStyle") =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources[style] };

    /// <summary>What to call one row: the service or value itself, or the tweak and the device it's for.</summary>
    private static string Name(TweakRow row) =>
        row.ItemTitle == row.Definition.Title && row.Target.Label.Length > 0 ? $"{row.ItemTitle} ({row.Target.Label})" : row.ItemTitle;

    /// <summary>A tweak's name and switch, what it does and what it could break. The full text is on hover and behind the info button.</summary>
    private Border TweakCard(TweakRow row)
    {
        var t = row.Definition;
        var vendor = t.AppliesWhen.Contains("gpu.nvidia") ? "NVIDIA" : t.AppliesWhen.Contains("gpu.amd") ? "AMD" : t.AppliesWhen.Contains("gpu.intel") ? "Intel" : "";

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // A graphics-card tweak says which cards it is for, so nobody has to guess from the title.
        if (vendor.Length > 0 && !Name(row).Contains(vendor, StringComparison.OrdinalIgnoreCase))
            text.Children.Add(Line($"{vendor} only", "ChipOff"));
        text.Children.Add(Line(Name(row), "BodyTextBlockStyle"));
        var (label, style) = State(row);
        if (row.State is RowState.Recommended or RowState.Unreadable) text.Children.Add(Line(label, style));
        if (row.ItemDescription.Length > 0) text.Children.Add(Short(row.ItemDescription, "ChipOff"));
        // The note every service shares says nothing about what could break, so it stays behind the info button.
        var risks = t.SideEffects.Where(e => !e.StartsWith("Disabling services frees", StringComparison.Ordinal)).ToList();
        if (risks.Count > 0) text.Children.Add(Short("Heads up: " + string.Join(" ", risks), "ChipRecommended"));

        FrameworkElement? control = null;
        if (ViewingOther) { }
        else if (NeedsAdminRestart(row)) control = Btn("Restart as admin", RestartAsAdminAsync);
        else if (t.Kind == TweakKind.Action)
        {
            if (row.State == RowState.Optional)
            {
                var run = new Button { Content = "Run" };
                run.Click += async (_, _) => await OnRunAsync(row);
                control = run;
            }
        }
        else if (row.CanToggle)
        {
            // On a service the switch means "turn this service off", so say that rather than On/Off.
            var toggle = new ToggleSwitch
            {
                IsOn = row.IsOn, MinWidth = 0, MinHeight = 0, Height = 32,
                OnContent = t.Target == "service" ? "Disabled" : "", OffContent = "",
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, Name(row));
            toggle.Toggled += async (_, _) => await OnToggleAsync(row); // added after IsOn is set, so it only sees the user
            control = toggle;
        }
        else control = Line(label, style);

        var more = new Button
        {
            Content = new FontIcon { Glyph = "\uE946", FontSize = 13 }, Padding = new Thickness(6, 4, 6, 4),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, $"Details: {Name(row)}");
        more.Click += async (_, _) => await DetailsAsync(row);
        var right = Row(more);
        right.Spacing = 4;
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(control);
        }

        var card = Card(text, right);
        if (control is ToggleSwitch { IsOn: true }) card.Style = (Style)Application.Current.Resources["CardOnStyle"];
        card.Tag = $"{Name(row)} {row.ItemDescription} {t.Category}";
        ToolTipService.SetToolTip(card, new ToolTip
        {
            Content = new TextBlock { Text = $"{row.ItemDescription}\n\n{label} · {ValueText(row)}", TextWrapping = TextWrapping.Wrap, MaxWidth = 340 },
        });
        return card;
    }

    private async Task DetailsAsync(TweakRow row)
    {
        var t = row.Definition;
        var lines = new[]
        {
            row.ItemDescription,
            t.Where.Length > 0 ? $"Where: {t.Where}" : "",
            t.Apply.Length > 0 ? $"Changes: {t.Apply}" : "",
            t.Revert.Length > 0 ? $"Undo: {t.Revert}" : "",
            t.Test.Length > 0 ? $"Check it yourself: {t.Test}" : "",
            t.SideEffects.Count > 0 ? "Heads up: " + string.Join(" ", t.SideEffects) : "",
            t.RequiresReboot ? "Needs a restart." : "",
            t.Source.Length > 0 ? $"Source: {t.Source}" : "",
            $"{State(row).Label} · {ValueText(row)}",
        };
        var canOpen = t.Open.Length > 0 && CanOpen(t.Open);
        var answer = await new ContentDialog
        {
            PrimaryButtonText = !canOpen ? "" : t.Open == "windowsdefender://threatsettings" ? "Open Tamper Protection setting" : "Open in Windows",
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = Name(row), CloseButtonText = "Close",
            Content = new ScrollViewer { Content = new TextBlock { Text = string.Join("\n\n", lines.Where(l => l.Length > 0)), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } },
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary) Open(t.Open);
    }

    /// <summary>What state a tweak is in, and the text colour that goes with it.</summary>
    private static (string Label, string Style) State(TweakRow row) => row.State switch
    {
        RowState.Recommended => ("Recommended", "ChipRecommended"),
        RowState.Applied => ("Changed by this app", "ChipApplied"),
        RowState.AlreadyGood => ("Already set", "ChipGood"),
        RowState.Optional => ("Optional", "ChipOptional"),
        RowState.Unreadable => ("Couldn't read", "ChipOff"),
        _ => ("Not for this PC", "ChipOff"),
    };

    private static string ValueText(TweakRow row)
    {
        var value = row.State is RowState.NotApplicable or RowState.Unreadable ? row.Reason ?? "Doesn't apply to this PC." : $"Now: {row.Current}";
        var only = row.Definition.AppliesWhen;
        if (only.Contains("windows11")) value += " · Windows 11 only";
        else if (only.Contains("windows10")) value += " · Windows 10 only";
        if (only.Contains("storage.ssd")) value += " · for SSDs";
        else if (only.Contains("storage.hdd")) value += " · for hard drives";
        return value;
    }

    private static NavigationViewItem NavItem(string name, string tag, string glyph)
    {
        var icon = new FontIcon { Glyph = glyph, Style = (Style)Application.Current.Resources["AccentIcon"] };
        return new NavigationViewItem { Content = name, Tag = tag, Icon = icon };
    }

    private void ShowOptions()
    {
        AddThemeOption();
        AddLookOption();

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var hex in UserSettings.AccentPresets.Prepend(UserSettings.PortAccent))
        {
            var chosen = string.Equals(hex, _settings.Accent, StringComparison.OrdinalIgnoreCase);
            var dot = new Button
            {
                Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16),
                Content = chosen ? new FontIcon { Glyph = "\uE73E", FontSize = 14, Foreground = new SolidColorBrush(hex == UserSettings.PortAccent ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White) } : null,
            };
            var fill = new SolidColorBrush(Accent.Parse(hex));
            dot.Background = fill;
            foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) dot.Resources[key] = fill;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dot, $"Accent colour {hex}");
            dot.Click += (_, _) => SaveAccent(hex);
            swatches.Children.Add(dot);
        }
        var accentText = new StackPanel();
        accentText.Children.Add(Line("Accent colour", "BodyStrongTextBlockStyle"));
        accentText.Children.Add(Line("Used for switches, buttons and the menu icons. The app restarts to apply it."));
        accentText.Children.Add(swatches);

        // Any colour at all, not only the presets.
        var picker = new ColorPicker { Color = Accent.Parse(_settings.Accent), IsAlphaEnabled = false, IsMoreButtonVisible = false };
        var use = new Button { Content = "Use this colour", HorizontalAlignment = HorizontalAlignment.Stretch };
        var flyout = new Flyout();
        var choose = new StackPanel { Spacing = 12 };
        choose.Children.Add(picker);
        choose.Children.Add(use);
        flyout.Content = new ScrollViewer { Content = choose };
        use.Click += (_, _) =>
        {
            var c = picker.Color;
            flyout.Hide();
            SaveAccent($"#{c.R:X2}{c.G:X2}{c.B:X2}");
        };
        accentText.Children.Add(new Button { Content = "Custom colour", Flyout = flyout, Margin = new Thickness(0, 12, 0, 0) });
        List.Items.Add(Card(accentText, null));
        AddMoreOptions();
        // Each card keeps its own height, packed under the shorter column, so none is stretched to match a tall neighbour.
        var columns = new GroupColumns { MaxColumns = 2 };
        foreach (var card in List.Items.OfType<Border>().ToList())
        {
            List.Items.Remove(card);
            card.Margin = new Thickness(0, 0, 0, 8);
            columns.Children.Add(card);
        }
        List.Items.Add(Frame(columns));
    }

    private void AddThemeOption()
    {
        var text = new StackPanel();
        text.Children.Add(Line("Theme", "BodyStrongTextBlockStyle"));
        text.Children.Add(Line("Colours the whole app and its icon. The app restarts to apply it."));
        var presets = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        var line = new StackPanel();
        foreach (var (name, hex) in Palette.Presets)
        {
            var chosen = string.Equals(hex, _settings.Theme, StringComparison.OrdinalIgnoreCase);
            var back = Accent.Parse(hex);
            var fill = new SolidColorBrush(back);
            var ink = new SolidColorBrush(Palette.IsLight(back) ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
            var button = new Button { Content = chosen ? $"\u2713 {name}" : name, Background = fill, Foreground = ink };
            foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) button.Resources[key] = fill;
            foreach (var key in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) button.Resources[key] = ink;
            button.Click += (_, _) => SaveTheme(hex, _settings.Accent);
            if (presets.Children.Count == 0 || line.Children.Count == 3)
                presets.Children.Add(line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 });
            button.Width = 130;
            line.Children.Add(button);
        }
        text.Children.Add(presets);

        // A theme is two colours, so it can be shared as a short code.
        var code = new TextBox { Text = $"{_settings.Theme} {_settings.Accent}", Width = 200 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(code, "Theme code");
        var apply = new Button { Content = "Use this code" };
        apply.Click += (_, _) =>
        {
            var parts = code.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts.All(p => System.Text.RegularExpressions.Regex.IsMatch(p, "^#[0-9A-Fa-f]{6}$")))
                SaveTheme(parts[0], parts[1]);
            else Show(InfoBarSeverity.Warning, "Theme code", "It looks like #172033 #3B82F6: background first, then accent.");
        };
        var share = new Button { Content = "Share or paste", Flyout = new Flyout { Content = Row(code, apply) } };
        var custom = Row(new Button { Content = "Make your own", Flyout = ThemeMaker() }, share);
        custom.Margin = new Thickness(0, 12, 0, 0);
        text.Children.Add(custom);
        List.Items.Add(Card(text, null));
    }

    /// <summary>Two taps and a preview: pick a background, pick a highlight, then use it.</summary>
    private Flyout ThemeMaker()
    {
        var back = _settings.Theme;
        var accent = _settings.Accent;

        var sample = new TextBlock { Text = "Preview of your theme" };
        var dot = new Border { Width = 40, Height = 20, CornerRadius = new CornerRadius(10) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        row.Children.Add(sample);
        row.Children.Add(dot);
        var card = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 10, 16, 10), Child = row };
        var preview = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = card };
        void Refresh()
        {
            var colour = Accent.Parse(Palette.Readable(back));
            preview.Background = new SolidColorBrush(colour);
            card.Background = new SolidColorBrush(Palette.CardOf(colour));
            sample.Foreground = new SolidColorBrush(Palette.IsLight(colour) ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
            // The icon's off-white highlight turns charcoal on a light window, so the preview does too.
            var hidden = Palette.IsLight(colour) && accent == UserSettings.PortAccent;
            dot.Background = new SolidColorBrush(Accent.Parse(hidden ? "#22252B" : accent));
        }

        StackPanel Swatches(IEnumerable<string> colours, string kind, Action<string> pick)
        {
            var rows = new StackPanel { Spacing = 6 };
            var line = new StackPanel();
            foreach (var hex in colours)
            {
                if (rows.Children.Count == 0 || line.Children.Count == 6)
                    rows.Children.Add(line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 });
                var fill = new SolidColorBrush(Accent.Parse(hex));
                var swatch = new Button { Width = 34, Height = 34, Padding = new Thickness(0), Background = fill };
                foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) swatch.Resources[key] = fill;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(swatch, $"{kind} {hex}");
                swatch.Click += (_, _) => { pick(hex); Refresh(); };
                line.Children.Add(swatch);
            }
            return rows;
        }

        // Any colour at all. The picker opens beside the box, so the preview and "Use this theme" stay on screen.
        Button Custom(string name, Func<string> current, Action<string> pick)
        {
            var picker = new ColorPicker { IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false };
            var beside = new Flyout
            {
                Content = new ScrollViewer { Content = picker },
                Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Right,
            };
            beside.Opening += (_, _) => picker.Color = Accent.Parse(current()); // start from the colour already chosen
            picker.ColorChanged += (_, e) => { pick($"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}"); Refresh(); };
            return new Button { Content = name, Flyout = beside };
        }

        var use = new Button { Content = "Use this theme", HorizontalAlignment = HorizontalAlignment.Stretch };
        var maker = new StackPanel { Spacing = 8 };
        maker.Children.Add(Line("1. Pick a background", "BodyStrongTextBlockStyle"));
        maker.Children.Add(Swatches(
            ["#0E0F12", "#1E2430", "#122A45", "#0F2E22", "#2E1A1A", "#2D1B36",
             "#33261A", "#1A1F3A", "#F3F3F5", "#EAF1FB", "#EDF7F0", "#FBF0F3"], "Background", hex => back = hex));
        maker.Children.Add(Custom("Any background colour", () => back, hex => back = hex));
        maker.Children.Add(Line("2. Pick a highlight", "BodyStrongTextBlockStyle"));
        maker.Children.Add(Swatches(UserSettings.AccentPresets.Prepend(UserSettings.PortAccent), "Highlight", hex => accent = hex));
        maker.Children.Add(Custom("Any highlight colour", () => accent, hex => accent = hex));
        maker.Children.Add(preview);
        maker.Children.Add(use);
        Refresh();

        var flyout = new Flyout { Content = new ScrollViewer { Content = maker } };
        use.Click += (_, _) => { flyout.Hide(); SaveTheme(back, accent); };
        return flyout;
    }

    private void SaveTheme(string background, string accent)
    {
        if (_busy) return; // never restart in the middle of a change
        _settings.Background = Palette.Readable(background);
        _settings.DarkMode = !Palette.IsLight(Accent.Parse(_settings.Background));
        // The off-white and charcoal accents can't be seen on the opposite kind of window.
        SaveAccent(accent);
    }

    /// <summary>A new accent only shows after a restart, so restart straight away and come back to this page.</summary>
    private void SaveAccent(string hex)
    {
        if (_busy) return; // never restart in the middle of a change
        _settings.Accent = hex;
        _settings.Save();
        var failed = Microsoft.Windows.AppLifecycle.AppInstance.Restart(ReopenOptions);
        Show(InfoBarSeverity.Warning, "Colours saved", $"Close the app and open it again to see it. ({failed})");
    }

    private void ApplyTheme()
    {
        var theme = _settings.DarkMode ? ElementTheme.Dark : ElementTheme.Light;
        Root.RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = _settings.DarkMode
            ? Microsoft.UI.Windowing.TitleBarTheme.Dark : Microsoft.UI.Windowing.TitleBarTheme.Light;
        // The title bar takes the same flat colour as the window.
        var back = Accent.Parse(_settings.Theme);
        var fore = Accent.Parse(_settings.DarkMode ? "#EDEEF2" : "#22252B");
        var bar = AppWindow.TitleBar;
        bar.BackgroundColor = bar.ButtonBackgroundColor = bar.InactiveBackgroundColor = bar.ButtonInactiveBackgroundColor = back;
        bar.ForegroundColor = bar.ButtonForegroundColor = fore;
    }

    private Border ChangeCard(ChangeRecord change)
    {
        var text = new StackPanel { Spacing = 2 };
        var target = change.First.TargetLabel;
        text.Children.Add(Line(target.Length > 0 ? $"{change.First.Title}: {target}" : change.First.Title, "BodyStrongTextBlockStyle"));
        var state = change.State switch
        {
            ChangeState.Applied => "Changed",
            ChangeState.Reverted => "Undone",
            ChangeState.RolledBack => "Didn't take, original put back",
            ChangeState.Failed => "Failed, undo to be safe",
            _ => "Interrupted, undo to be safe",
        };
        text.Children.Add(Line($"{change.StartedAt.LocalDateTime:g} · {state}"));
        Button? undo = null;
        if (change.CanUndo)
        {
            undo = new Button { Content = "Undo" };
            undo.Click += async (_, _) => await RunAsync($"Undoing: {change.First.Title}", report => _engine.Undo(change, report).Success);
        }
        return Card(text, undo);
    }

    private async Task<bool> AskAsync(string title, string text, string yes) =>
        await new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = title, PrimaryButtonText = yes, CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } },
        }.ShowAsync() == ContentDialogResult.Primary;

    /// <summary>Once, before the first change this app makes: offer a System Restore point. False means the user cancelled.</summary>
    private async Task<bool> OfferRestorePointAsync()
    {
        if (_offeredRestorePoint || _engine.Changes().Any(c => c.CanUndo)) return true;
        var answer = await new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = "Restore point", PrimaryButtonText = "Create one", SecondaryButtonText = "Skip",
            CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Create a System Restore point before your first change? It needs one administrator prompt. " +
                       "Every change is also saved on the Changes page, so you can undo it there either way.",
            },
        }.ShowAsync();
        if (answer == ContentDialogResult.None) return false;
        if (answer == ContentDialogResult.Primary)
        {
            var made = false;
            SetBusy(true);
            try { made = await CreateRestorePointAsync(); }
            finally { SetBusy(false); }
            if (!made && !await AskAsync("No restore point was made",
                    $"{Status.Message}\n\nMake the change anyway? You can still undo it on the Changes page.", "Make the change"))
                return false;
        }
        _offeredRestorePoint = true;
        return true;
    }

    private async Task OnToggleAsync(TweakRow row)
    {
        if (_busy) return;
        var t = row.Definition;
        var on = !row.IsOn;
        // Switching a one-way tweak off is an undo of what this app recorded.
        if (!row.TwoWay && !on && row.Change is { } change)
        {
            await RunAsync($"Undoing: {Name(row)}", report => _engine.Undo(change, report).Success);
            return;
        }
        var heads = on && t.SideEffects is { Count: > 0 } ? "Heads up:\n• " + string.Join("\n• ", t.SideEffects) + "\n\n" : "";
        var ok = await AskAsync($"Switch {(on ? "on" : "off")}: {Name(row)}?",
            $"{row.ItemDescription}\n\n{heads}Your current value is saved first, and you can undo it on the Changes page.", on ? "Switch on" : "Switch off")
            && await OfferRestorePointAsync();
        if (!ok) { ShowPage(); return; } // redraws the switch where it was
        await RunAsync($"Switching {(on ? "on" : "off")}: {Name(row)}", report => row.TwoWay
            ? _engine.Set(row, on, _inventory!, report).Success
            : _engine.Apply(t, row.Target, _inventory!, report).Success);
    }

    private async Task OnRunAsync(TweakRow row)
    {
        if (_busy || !await AskAsync(Name(row), row.ItemDescription, "Run") || !await OfferRestorePointAsync()) return;
        await RunAsync($"Running: {Name(row)}", report => _engine.Apply(row.Definition, row.Target, _inventory!, report).Success);
    }

    // After the engine has changed the setting, read it back and (on failure) rolled it back, say so in plain words.
    private static string Outcome(string what, bool success)
    {
        (string From, string Ok, string Bad)[] map =
        [
            ("Switching on: ", "You switched on: ", "Couldn't switch on: "),
            ("Switching off: ", "You switched off: ", "Couldn't switch off: "),
            ("Running: ", "Done: ", "Didn't work: "),
            ("Undoing: ", "Undone: ", "Couldn't undo: "),
            ("Enabling at startup: ", "Enabled at startup: ", "Couldn't enable: "),
            ("Disabling at startup: ", "Disabled at startup: ", "Couldn't disable: "),
        ];
        foreach (var (from, ok, bad) in map)
            if (what.StartsWith(from, StringComparison.Ordinal)) return (success ? ok : bad) + what[from.Length..];
        return success ? what + ": done" : what + ": failed";
    }

    private async Task RunAsync(string what, Func<Action<EngineStep>, bool> job)
    {
        SetBusy(true);
        Show(InfoBarSeverity.Informational, what, "Working…");
        ActivityText.Text = "";
        ActivityBox.Visibility = Visibility.Visible;
        var steps = new List<EngineStep>();
        var success = false;
        try
        {
            success = await Task.Run(() =>
            {
                using var log = new FileLog();
                log.Write($"ACTION {what}");
                return job(step =>
                {
                    steps.Add(step);
                    log.Write($"  {step.Kind}: {step.Text}");
                    DispatcherQueue.TryEnqueue(() => ActivityText.Text += $"{step.At:HH:mm:ss}  {step.Text}\n");
                });
            });
        }
        catch (Exception ex) { steps.Add(new EngineStep(StepKind.Error, ex.Message, DateTimeOffset.Now)); }

        var notes = steps.Where(s => s.Kind is StepKind.Error or StepKind.Warning).Select(s => s.Text).ToList();
        if (notes.Count == 0 && steps.Count > 0) notes.Add(steps[^1].Text);
        Show(success ? InfoBarSeverity.Success : InfoBarSeverity.Error, Outcome(what, success), string.Join("\n", notes));
        // A tweak that only takes full effect after a reboot gets a Restart button right on the result banner.
        if (success && steps.Any(x => x.Kind == StepKind.Warning && x.Text.StartsWith("Restart Windows", StringComparison.Ordinal)))
        {
            var restart = new Button { Content = "Restart now" };
            restart.Click += async (_, _) =>
            {
                if (_busy || !await AskAsync("Restart Windows?", "Windows restarts in 15 seconds. Save your work first. You can cancel by running shutdown /a.", "Restart")) return;
                Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("shutdown.exe"), "/r /t 15 /c \"Port of Tweaks Util: restarting to finish your changes\"") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            };
            Status.ActionButton = restart;
        }
        try { await ReadRowsAsync(); }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't re-read your settings", ex.Message); }
        finally { SetBusy(false); }
    }

    private async void OnUndoAll(object sender, RoutedEventArgs e)
    {
        if (_busy || !await AskAsync("Undo all changes?", "Each setting goes back to the value it had before this app changed it.", "Undo all")) return;
        await RunAsync("Undoing all changes", report => _engine.UndoAll(report).All(r => r.Success));
    }

    private async void OnRestorePoint(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        try { await CreateRestorePointAsync(); }
        finally { SetBusy(false); ShowPage(); }
    }

    private async Task<bool> CreateRestorePointAsync()
    {
        Show(InfoBarSeverity.Informational, "Creating a System Restore point", "Windows will ask for administrator permission.");
        var result = await Task.Run(() => _elevator.CreateRestorePoint("Port of Tweaks Util: restore point"));
        Show(result == ProcessElevator.RestorePointResult.Created ? InfoBarSeverity.Success : InfoBarSeverity.Warning, "Restore point", result switch
        {
            ProcessElevator.RestorePointResult.Created => "Restore point created.",
            ProcessElevator.RestorePointResult.Skipped => "Windows skipped it because one was made in the last 24 hours.",
            ProcessElevator.RestorePointResult.Declined => "You declined the admin prompt, so no restore point was made.",
            _ => "Windows couldn't make one. System Protection may be turned off.",
        });
        // Skipped means Windows already has one from the last 24 hours.
        return result is ProcessElevator.RestorePointResult.Created or ProcessElevator.RestorePointResult.Skipped;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RestoreButton.IsEnabled = !busy;
        UndoAllButton.IsEnabled = !busy && _engine.Changes().Any(c => c.CanUndo);
        List.IsEnabled = !busy;
    }

    private void Show(InfoBarSeverity severity, string title, string message)
    {
        Status.ActionButton = null;
        Status.Severity = severity;
        Status.Title = title;
        Status.Message = message;
        Status.IsOpen = true;
    }

    // Only fixed kinds of targets from the built-in catalog.
    private static bool CanOpen(string target) =>
        target.StartsWith("ms-settings:", StringComparison.Ordinal) || target.EndsWith(".cpl", StringComparison.Ordinal)
        || target.StartsWith("regedit:", StringComparison.Ordinal) || target == "control.exe folders"
        || target is "devmgmt.msc" or "services.msc" or "windowsdefender://threatsettings";

    private static void Open(string target)
    {
        try
        {
            if (target.StartsWith("regedit:", StringComparison.Ordinal))
            {
                // Registry Editor opens at the key it remembers; set that first (its own preference, nothing else).
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                    k.SetValue("LastKey", @"Computer\" + target["regedit:".Length..]);
                Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("regedit.exe"), "-m") { UseShellExecute = true })?.Dispose();
            }
            // As administrator, hand web links to Explorer so the browser doesn't run as administrator too.
            else if (target.StartsWith("https://", StringComparison.Ordinal) && ProcessElevator.IsProcessElevated())
                Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("explorer.exe"), $"\"{target}\"") { UseShellExecute = false })?.Dispose();
            else if (target == "control.exe folders") Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("control.exe"), "folders") { UseShellExecute = true })?.Dispose();
            else Process.Start(new ProcessStartInfo(target.EndsWith(".cpl", StringComparison.Ordinal) ? Core.SystemTool.At(target) : target) { UseShellExecute = true })?.Dispose();
        }
        catch { /* the page may not exist on this Windows version, or the admin prompt was declined */ }
    }
}
