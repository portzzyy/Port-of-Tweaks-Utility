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

    /// <summary>One heading per topic. Inside: what you can change first, then what is already set or not for this PC.</summary>
    private void AddTopics(IReadOnlyList<TweakRow> rows, Func<TweakRow, bool> actionable)
    {
        var table = Page switch { "windows" => WindowsTopics, "privacy" => PrivacyTopics, "power" => PowerTopics, _ => [] };
        var order = Page == "services" ? ServiceTopics.Select(x => x.Topic).ToList() : table.Select(x => x.Topic).ToList();
        var groups = rows.GroupBy(r => Topic(r))
            .OrderBy(g => HeadingIndex(g.Key))
            .ThenBy(g => order.IndexOf(g.Key) is var i && i >= 0 ? i : int.MaxValue)
            .ToList();
        var sections = new List<Expander>();

        foreach (var group in groups)
        {
            var key = $"{Page}/{group.Key}";
            var panel = NewColumns();
            foreach (var row in group.Where(actionable)) panel.Children.Add(TweakCard(row));
            var rest = group.Where(r => !actionable(r)).ToList();
            if (rest.Count > 0)
            {
                // Already set, or not for this PC: kept out of the way until asked for.
                var restPanel = NewColumns();
                foreach (var row in rest) restPanel.Children.Add(TweakCard(row));
                panel.Children.Add(new Expander
                {
                    Header = $"Nothing to change ({rest.Count}): already set, or not for this PC",
                    Content = restPanel,
                    Tag = "rest",
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                });
            }

            var recommended = ViewingOther ? 0 : group.Count(r => r.State == RowState.Recommended);
            var applied = ViewingOther ? 0 : group.Count(r => r.State == RowState.Applied);
            var counts = $"{group.Count()} tweak{(group.Count() == 1 ? "" : "s")}";
            if (recommended > 0) counts += $" · {recommended} recommended";
            if (applied > 0) counts += $" · {applied} changed";
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(0, 0, 0, 0) };
            header.Children.Add(Line(group.Key, "BodyStrongTextBlockStyle"));
            header.Children.Add(Line(counts));

            var section = new Expander
            {
                Header = header,
                Content = panel,
                Tag = key,
                // A page with one topic, or a picked filter, has nothing to hide.
                IsExpanded = groups.Count == 1 || _filter != "All" || _openTopics.Contains(key),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            section.Expanding += (_, _) => { if (Search.Text.Length == 0) _openTopics.Add(key); };
            section.Collapsed += (_, _) => { if (Search.Text.Length == 0) _openTopics.Remove(key); };
            sections.Add(section);
        }

        if (sections.Count > 1)
            List.Items.Add(Row(
                Btn("Open all", () => { foreach (var s in sections) { s.IsExpanded = true; _openTopics.Add((string)s.Tag); } return Task.CompletedTask; }),
                Btn("Close all", () => { foreach (var s in sections) { s.IsExpanded = false; _openTopics.Remove((string)s.Tag); } return Task.CompletedTask; })));
        // Closed topics sit side by side, so the whole page fits without scrolling.
        var heading = -1;
        CardColumns? grid = null;
        foreach (var section in sections)
        {
            var next = HeadingIndex(((string)section.Tag)[(Page.Length + 1)..]);
            if (Page == "windows" && next != heading) { Heading2(WindowsHeadings[heading = next].Heading); grid = null; }
            if (grid is null) List.Items.Add(grid = new CardColumns { ExpandersSpanAll = false, OpenSectionsSpanAll = true });
            var owner = grid;
            section.Expanding += (_, _) => owner.InvalidateMeasure();
            section.Collapsed += (_, _) => owner.InvalidateMeasure();
            grid.Children.Add(section);
        }
    }

    private IEnumerable<Expander> TopicSections =>
        List.Items.OfType<CardColumns>().SelectMany(c => c.Children.OfType<Expander>()).Where(e => e.Tag is string);

    /// <summary>Searching opens the topics that have a match and hides the rest.</summary>
    private void SearchTopics(string q)
    {
        foreach (var section in TopicSections)
        {
            if (section.Tag is not string key || section.Content is not Panel panel) continue;
            var any = false;
            foreach (var child in panel.Children.OfType<FrameworkElement>())
            {
                if (child is Expander { Tag: "rest", Content: Panel restPanel } rest)
                {
                    var restAny = false;
                    foreach (var card in restPanel.Children.OfType<Border>())
                    {
                        var m = q.Length == 0 || (card.Tag is string t && t.Contains(q, StringComparison.OrdinalIgnoreCase));
                        card.Visibility = m ? Visibility.Visible : Visibility.Collapsed;
                        restAny |= m;
                    }
                    rest.Visibility = restAny ? Visibility.Visible : Visibility.Collapsed;
                    if (q.Length > 0) rest.IsExpanded = restAny;
                    any |= restAny;
                    continue;
                }
                var match = q.Length == 0 || (child is Border { Tag: string s } && s.Contains(q, StringComparison.OrdinalIgnoreCase));
                child.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                any |= match;
            }
            section.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (q.Length > 0) section.IsExpanded = any;
            else section.IsExpanded = _filter != "All" || _openTopics.Contains(key) || TopicSections.Count() == 1;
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
