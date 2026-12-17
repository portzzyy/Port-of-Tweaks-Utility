using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tweaker.Core.Tweaks;

namespace Tweaker.WinUI;

/// <summary>Tweak pages sorted into topics, so everything about one thing (mouse, taskbar, search...) sits under one heading.</summary>
public sealed partial class MainWindow
{
    /// <summary>Topics the user opened, kept across redraws so applying a tweak doesn't close the section it is in.</summary>
    private readonly HashSet<string> _openTopics = [];
    private string _scrollPage = "";

    /// <summary>First match wins. The words are looked for in the tweak's id.</summary>
    private static readonly (string Topic, string[] Words)[] WindowsTopics =
    [
        ("Updates and security", ["update.", "security."]),
        ("Gaming and capture", ["game-mode", "gamebar", "recording", "capture-", "game-dvr"]),
        ("Mouse and keyboard", ["mouse", "keys-shortcut", "typing", "touch-keyboard", "keyboard-fast", "cursor-blink"]),
        ("Accessibility", ["narrator", "magnifier"]),
        ("File Explorer", ["explorer", "show-file", "show-hidden"]),
        ("Search", ["search"]),
        ("Taskbar and Start", ["taskbar", "start-no", "chat-icon", "task-view", "copilot-button", "ink-workspace"]),
        ("Notifications", ["notifications"]),
        ("App permissions", ["privacy."]),
        ("Looks and speed of the desktop", ["dark-mode", "transparency", "visual-effects", "background-solid", "menu-delay", "shake", "end-task"]),
    ];

    private static readonly (string Topic, string[] Words)[] PrivacyTopics =
    [
        ("AI features", ["copilot", "recall"]),
        ("Ads and suggestions", ["advertising", "suggestions", "spotlight", "consumer-features", "tailored", "feedback"]),
        ("Typing and speech", ["inking", "typing", "handwriting", "speech"]),
        ("Data sent to Microsoft", ["telemetry", "ceip", "error-reporting"]),
        ("History, sync and location", []),
    ];

    private static readonly (string Topic, string[] Words)[] PowerTopics =
    [
        ("Power plans", ["balanced", "port-plan"]),
        ("Processor", ["processor", "perf-check", "power-throttling", "profile-event"]),
        ("Devices and drives", ["usb", "pcie", "wifi", "disk"]),
        ("Sleep and startup", []),
    ];

    /// <summary>The Windows page has a dozen topics, so they sit under a few headings, in this order.</summary>
    private static readonly (string Heading, string[] Topics)[] WindowsHeadings =
    [
        ("Gaming and input", ["Gaming and capture", "Mouse and keyboard", "Accessibility"]),
        ("Desktop", ["Taskbar and Start", "File Explorer", "Search", "Notifications", "Looks and speed of the desktop"]),
        ("Privacy and security", ["App permissions", "Privacy", "Updates and security"]),
        ("Everything else", []),
    ];

    private int HeadingIndex(string topic)
    {
        if (Page != "windows") return 0;
        var i = Array.FindIndex(WindowsHeadings, h => h.Topics.Contains(topic));
        return i >= 0 ? i : WindowsHeadings.Length - 1;
    }

    /// <summary>The services list is long, so it is split by what each service is for. The words are service names.</summary>
    private static readonly (string Topic, string[] Names)[] ServiceTopics =
    [
        ("Xbox and Game Pass", ["XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc"]),
        ("Data collection and diagnostics", ["DiagTrack", "dmwappushservice", "WerSvc", "wisvc", "PcaSvc", "lfsvc"]),
        ("Speed and indexing", ["SysMain", "WSearch", "TrkWks"]),
        ("Remote access", ["TermService", "SessionEnv", "UmRdpService", "RemoteAccess", "WinRM", "RemoteRegistry"]),
        ("Network and sharing", ["WebClient", "SSDPSRV", "upnphost", "lltdsvc", "ALG", "AJRouter", "icssvc", "DusmSvc", "WFDSConMgrSvc", "CscService", "WMPNetworkSvc"]),
        ("Printing, phone and devices", ["Spooler", "Fax", "stisvc", "PhoneSvc", "SmsRouter", "TapiSrv", "bthserv", "WbioSrvc", "SCardSvr", "SEMgrSvc", "FrameServer", "MixedRealityOpenXRSvc", "TabletInputService"]),
        ("Other services", []),
    ];

    private static string Topic(TweakRow row)
    {
        if (row.Definition.Target != "service") return Topic(row.Definition);
        foreach (var (topic, names) in ServiceTopics)
            if (names.Length == 0 || names.Contains(row.Target.Id, StringComparer.OrdinalIgnoreCase)) return topic;
        return "Other services";
    }

    private static string Topic(TweakDefinition t)
    {
        var table = t.Section switch { "windows" => WindowsTopics, "privacy" => PrivacyTopics, "power" => PowerTopics, _ => null };
        if (table is not null)
            foreach (var (topic, words) in table)
                if (words.Length == 0 || words.Any(w => t.Id.Contains(w, StringComparison.OrdinalIgnoreCase))) return topic;
        return t.Category switch
        {
            "Network" => "Network adapter and protocols",
            "TCP/IP" => "Internet connection (TCP/IP)",
            "Repair" => "Fix connection problems",
            "Windows Settings" or "Control Panel" or "System" => "Other Windows settings",
            "" => "Other",
            var category => category,
        };
    }

    private CardColumns NewColumns()
    {
        var panel = new CardColumns();
        if (Page is "registry_kernel" or "services") panel.ThreeColumnsFrom = 900;
        return panel;
    }

    private readonly Dictionary<string, string> _tab = [];

    /// <summary>One button per group at the top, and only that group's tweaks below, so a page needs little or no scrolling.</summary>
    private void AddTopics(IReadOnlyList<TweakRow> rows, Func<TweakRow, bool> actionable)
    {
        var table = Page switch { "windows" => WindowsTopics, "privacy" => PrivacyTopics, "power" => PowerTopics, _ => [] };
        // Graphics reads NVIDIA then AMD, with the general groups under them.
        var order = Page == "services" ? ServiceTopics.Select(x => x.Topic).ToList()
            : Page == "gpu" ? ["NVIDIA", "AMD driver (test only)", "All GPUs", "Graphics scheduler"]
            : table.Select(x => x.Topic).ToList();
        var groups = rows.GroupBy(r => Topic(r))
            .OrderBy(g => HeadingIndex(g.Key))
            .ThenBy(g => order.IndexOf(g.Key) is var i && i >= 0 ? i : int.MaxValue)
            .ToList();

        var page = Page;
        if (!_tab.TryGetValue(page, out var current) || groups.All(g => g.Key != current)) current = groups[0].Key;
        // A few groups make two wide columns of buttons; many wrap across the page.
        var paired = groups.Count <= 4;
        Panel tabs = paired ? new Grid { ColumnSpacing = 10, RowSpacing = 6 } : new WrapRow();
        tabs.Tag = "tabs";
        tabs.Margin = new Thickness(0, 0, 0, 10);
        if (tabs is Grid pairs)
        {
            for (var i = 0; i < 2; i++) pairs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < (groups.Count + 1) / 2; i++) pairs.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        var blocks = new List<CardColumns>();

        foreach (var group in groups)
        {
            var block = NewColumns();
            block.Tag = group.Key;
            block.Visibility = group.Key == current ? Visibility.Visible : Visibility.Collapsed;
            foreach (var row in group.Where(actionable)) block.Children.Add(TweakCard(row));

            var rest = group.Where(r => !actionable(r)).ToList();
            if (rest.Count > 0)
            {
                // Already set, or not for this PC: kept out of the way until asked for.
                var restLines = NewColumns();
                foreach (var row in rest) restLines.Children.Add(TweakCard(row));
                block.Children.Add(new Expander
                {
                    Header = Line($"Nothing to change ({rest.Count}): already set, or not for this PC"),
                    Content = restLines,
                    Tag = "rest",
                    MinHeight = 34,
                    IsExpanded = _filter != "All",
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                });
            }
            blocks.Add(block);

            var recommended = ViewingOther ? 0 : group.Count(r => r.State == RowState.Recommended);
            var tab = new ToggleButton
            {
                Content = recommended > 0 ? $"{group.Key} ({recommended} recommended)" : $"{group.Key} ({group.Count()})",
                IsChecked = group.Key == current,
                Tag = group.Key,
            };
            tab.Click += (_, _) =>
            {
                _tab[page] = (string)tab.Tag;
                Search.Text = "";
                foreach (var other in tabs.Children.OfType<ToggleButton>()) other.IsChecked = other == tab;
                foreach (var b in blocks) b.Visibility = (string)b.Tag == (string)tab.Tag ? Visibility.Visible : Visibility.Collapsed;
            };
            if (paired)
            {
                tab.HorizontalAlignment = HorizontalAlignment.Stretch;
                Grid.SetColumn(tab, tabs.Children.Count % 2);
                Grid.SetRow(tab, tabs.Children.Count / 2);
            }
            tabs.Children.Add(tab);
        }

        if (groups.Count > 1) List.Items.Add(tabs);
        foreach (var block in blocks) List.Items.Add(block);
    }

    /// <summary>Searching looks through every group; clearing the box goes back to the chosen one.</summary>
    private void SearchTopics(string q)
    {
        bool Matches(FrameworkElement card)
        {
            var match = q.Length == 0 || (card.Tag is string s && s.Contains(q, StringComparison.OrdinalIgnoreCase));
            card.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            return match;
        }

        var tabs = List.Items.OfType<Panel>().Where(p => p.Tag as string == "tabs").SelectMany(p => p.Children.OfType<ToggleButton>()).ToList();
        var chosen = tabs.FirstOrDefault(b => b.IsChecked == true)?.Tag as string;
        foreach (var block in List.Items.OfType<CardColumns>())
        {
            if (block.Tag is not string key) continue;
            var any = false;
            foreach (var part in block.Children.OfType<FrameworkElement>())
            {
                if (part is Expander { Tag: "rest", Content: Panel restLines } rest)
                {
                    var found = false;
                    foreach (var card in restLines.Children.OfType<Border>()) found |= Matches(card);
                    rest.Visibility = found ? Visibility.Visible : Visibility.Collapsed;
                    rest.IsExpanded = found && (q.Length > 0 || _filter != "All");
                    any |= found;
                }
                else any |= Matches(part);
            }
            var visible = q.Length > 0 ? any : chosen is null || key == chosen;
            block.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private ScrollViewer? ListScroller(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is ScrollViewer found) return found;
            if (ListScroller(child) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>Redrawing the same page (after a switch or an undo) keeps you where you were.</summary>
    private void KeepScroll()
    {
        var samePage = _scrollPage == Page;
        _scrollPage = Page;
        if (ListScroller(List) is not { } scroller) return;
        var offset = samePage ? scroller.VerticalOffset : 0;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            scroller.UpdateLayout();
            scroller.ChangeView(null, offset, null, true);
        });
    }
}
