using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tweaker.Core.Tweaks;

namespace Tweaker.WinUI;

/// <summary>Tweak pages sorted into topics, so everything about one thing (mouse, taskbar, search...) sits under one heading.</summary>
public sealed partial class MainWindow
{
    /// <summary>Topics the user opened, kept across redraws so applying a tweak doesn't close the section it is in.</summary>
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

    /// <summary>A drop-down box per group, boxes side by side, one line per tweak.</summary>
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
        var columns = new GroupColumns { Fixed = true, MaxColumns = Page == "gpu" ? 2 : 3 };
        // A page showing a single group spreads that group's rows across the width instead.
        var single = groups.Count(g => _filter != "All" || g.Any(actionable)) == 1;
        if (single) columns.MaxColumns = 1;
        // A page with only a handful of switches opens every box, so it isn't mostly empty.
        _fewSwitches = rows.Count(r => _filter != "All" || actionable(r)) <= 8;

        foreach (var group in groups)
        {
            var block = new StackPanel();
            Panel lines = single ? new CardColumns() : new StackPanel();
            foreach (var row in group)
            {
                var card = TweakCard(row);
                // Already set, or not for this PC: left out of the All list so it only shows what can be changed.
                // The search box and the "Already set" list still find them.
                if (_filter == "All" && !actionable(row))
                {
                    card.Visibility = Visibility.Collapsed;
                    _quiet.Add(card);
                }
                lines.Children.Add(card);
            }
            if (lines.Children.All(c => c.Visibility == Visibility.Collapsed)) block.Visibility = Visibility.Collapsed;
            var key = $"{Page}/{group.Key}";
            var recommended = group.Count(r => r.State == RowState.Recommended);
            var count = group.Count(r => _filter != "All" || actionable(r));
            var box = new Expander
            {
                Header = Line(recommended > 0 ? $"{group.Key} ({recommended} recommended)" : $"{group.Key} ({count})", "BodyStrongTextBlockStyle"),
                Content = lines,
                Tag = key,
                IsExpanded = single || _fewSwitches || _openTopics.Contains(key) || _filter != "All",
                Margin = new Thickness(0, 0, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            box.Expanding += (_, _) =>
            {
                if (_searching) return;
                _openTopics.Add(key);
                if (_filter != "All") return;
                // One box open at a time, so the page stays short.
                foreach (var other in columns.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Expander>()))
                    if (other != box) other.IsExpanded = false;
            };
            box.Collapsed += (_, _) => { if (_searching) return; _openTopics.Remove(key); };
            block.Children.Add(box);
            columns.Children.Add(block);
        }
        List.Items.Add(columns);
    }

    private readonly HashSet<string> _openTopics = [];
    private bool _fewSwitches;

    /// <summary>Boxes a search opens are not remembered as opened by the user.</summary>
    private bool _searching;

    /// <summary>Cards shown only when a search matches them.</summary>
    private readonly HashSet<Border> _quiet = [];

    /// <summary>Searching hides the rows and groups without a match.</summary>
    private void SearchTopics(string q)
    {
        foreach (var columns in List.Items.OfType<GroupColumns>())
        {
            foreach (var block in columns.Children.OfType<StackPanel>())
            {
                var any = false;
                var box = block.Children.OfType<Expander>().FirstOrDefault();
                // Without a box the cards are in one of the block's panels; its heading is a panel too.
                var panels = box?.Content is Panel boxed ? [boxed] : block.Children.OfType<Panel>().ToArray();
                foreach (var card in panels.SelectMany(p => p.Children.OfType<Border>()).ToList())
                {
                    var match = q.Length == 0 ? !_quiet.Contains(card)
                        : card.Tag is string s && s.Contains(q, StringComparison.OrdinalIgnoreCase);
                    card.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                    any |= match;
                }
                block.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
                // Searching opens the boxes with a match; clearing the search puts them back.
                if (box is { Tag: string key })
                {
                    _searching = q.Length > 0;
                    box.IsExpanded = q.Length > 0 ? any : columns.MaxColumns == 1 || _fewSwitches || _openTopics.Contains(key) || _filter != "All";
                }
            }
            columns.InvalidateMeasure();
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
