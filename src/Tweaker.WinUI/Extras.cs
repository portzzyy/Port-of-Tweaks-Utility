using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using Tweaker.Apply;
using Tweaker.Core;
using Tweaker.Core.Model;
using Tweaker.Core.Presentation;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.WinUI;

/// <summary>Everything the first window had around its lists: the launch animation, filters and per-page tools.</summary>
public sealed partial class MainWindow
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private bool? _viewLaptop;
    private string _filter = "All";
    private IReadOnlyList<TweakRow>? _otherRows;

    private bool IsLaptop => _inventory?.Chassis?.Kind == ChassisKind.Laptop;
    private bool ViewingLaptop => _viewLaptop ?? IsLaptop;
    private bool ViewingOther => _inventory is not null && ViewingLaptop != IsLaptop;
    private SystemInventory View => ViewingOther ? _inventory!.AsChassis(ViewingLaptop ? ChassisKind.Laptop : ChassisKind.Desktop) : _inventory!;

    // ---------- Launch animation: the boat sails in on the waves, then the name (about 2.7 seconds) ----------

    private void PlaySplash()
    {
        if (_settings.SkipIntro || Environment.GetCommandLineArgs().Contains(ReopenOptions)) { Splash.Visibility = Visibility.Collapsed; return; }
        SplashLogo.Source = new BitmapImage(new Uri(_iconPath));

        var accent = ((SolidColorBrush)Application.Current.Resources["AccentFillColorDefaultBrush"]).Color;
        // The glow behind the boat takes the accent colour, faded out toward the edge. It is gone before the name appears.
        SplashGlow.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop { Color = Windows.UI.Color.FromArgb(70, accent.R, accent.G, accent.B), Offset = 0 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 1 },
            },
        };

        // The water: the accent at the top of each wave, fading to nothing below it.
        foreach (var water in new[] { SplashWaterBack, SplashWaterMid, SplashWaterFront })
            water.Fill = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = accent, Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 0.2 },
                },
            };

        // A faint wash of the accent rising from the bottom, so the backdrop is not flat.
        SplashSky.Fill = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1),
            GradientStops =
            {
                new GradientStop { Color = Windows.UI.Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 0.3 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(34, accent.R, accent.G, accent.B), Offset = 1 },
            },
        };

        var story = new Storyboard();
        DoubleAnimation Animate(DependencyObject target, string property, double from, double to, double seconds, double begin = 0,
            EasingFunctionBase? ease = null)
        {
            var a = new DoubleAnimation
            {
                From = from, To = to,
                Duration = new Duration(TimeSpan.FromSeconds(seconds)), BeginTime = TimeSpan.FromSeconds(begin),
                EasingFunction = ease,
            };
            Storyboard.SetTarget(a, target);
            Storyboard.SetTargetProperty(a, property);
            story.Children.Add(a);
            return a;
        }
        static EasingFunctionBase Out() => new CubicEase { EasingMode = EasingMode.EaseOut };
        static EasingFunctionBase Back() => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };

        // 0.0 - 1.2 s: glow rises, the boat sails in and unfurls its sails over three waves moving at different speeds.
        Animate(SplashGlow, "Opacity", 0, 1, 0.7);
        Animate(SplashGlowScale, "ScaleX", 0.7, 1, 1.8, ease: Out());
        Animate(SplashGlowScale, "ScaleY", 0.7, 1, 1.8, ease: Out());
        Animate(SplashWaveBackShift, "X", 0, 300, 2.4);
        Animate(SplashWaveMidShift, "X", 0, -300, 2.0);
        Animate(SplashWaveFrontShift, "X", 0, 300, 1.6);
        Animate(SplashBoatShift, "X", -260, 245, 1.1, ease: Out());
        Animate(SplashSailBig, "ScaleY", 0, 1, 0.45, 0.55, Back());
        Animate(SplashSailSmall, "ScaleY", 0, 1, 0.45, 0.7, Back());
        var bob = Animate(SplashBoatTilt, "Angle", -4, 4, 0.4);
        bob.AutoReverse = true;
        bob.RepeatBehavior = new RepeatBehavior(2);
        var heave = Animate(SplashBoatShift, "Y", 7, -7, 0.5);
        heave.AutoReverse = true;
        heave.RepeatBehavior = new RepeatBehavior(1.25);

        // 1.3 - 2.4 s: the boat fades, the logo pops in, the name rises, a bar fills while the PC is checked.
        Animate(SplashScene, "Opacity", 1, 0, 0.3, 1.25);
        Animate(SplashTitle, "Opacity", 0, 1, 0.4, 1.4);
        Animate(SplashTitleShift, "Y", 14, 0, 0.5, 1.4, Out());
        Animate(SplashLogoScale, "ScaleX", 0.8, 1, 0.55, 1.4, Back());
        Animate(SplashLogoScale, "ScaleY", 0.8, 1, 0.55, 1.4, Back());
        Animate(SplashSub, "Opacity", 0, 0.7, 0.3, 1.75);
        Animate(SplashBarScale, "ScaleX", 0, 1, 0.6, 1.75, Out());

        // 2.4 - 2.7 s: everything fades into the app.
        Animate(Splash, "Opacity", 1, 0, 0.3, 2.4);
        story.Completed += (_, _) => Splash.Visibility = Visibility.Collapsed;
        story.Begin();

        // The glow fades before the name appears. It has its own storyboard because one storyboard can't animate the same property twice.
        var fade = new Storyboard();
        var fadeOut = new DoubleAnimation { From = 1, To = 0, Duration = new Duration(TimeSpan.FromSeconds(0.3)), BeginTime = TimeSpan.FromSeconds(1.2) };
        Storyboard.SetTarget(fadeOut, SplashGlow);
        Storyboard.SetTargetProperty(fadeOut, "Opacity");
        fade.Children.Add(fadeOut);
        fade.Begin();
    }

    // ---------- Desktop / Laptop and the list filter ----------

    private static SelectorBar Selector(string current, Action<string> picked, params string[] options)
    {
        var bar = new SelectorBar();
        foreach (var option in options)
        {
            var item = new SelectorBarItem { Text = option };
            bar.Items.Add(item);
            if (option == current) bar.SelectedItem = item;
        }
        bar.SelectionChanged += (s, _) =>
        {
            if (s.SelectedItem is { } item && item.Text != current) { current = item.Text; picked(item.Text); }
        };
        return bar;
    }

    private SelectorBar DeviceSelector() => Selector(ViewingLaptop ? "Laptop" : "Desktop PC", choice =>
    {
        _viewLaptop = choice == "Laptop";
        _otherRows = null;
        ShowPage();
    }, "Desktop PC", "Laptop");

    private bool PassesFilter(TweakRow r) => _filter switch
    {
        "To do" => r.State is RowState.Recommended or RowState.Optional,
        "Applied" => r.State == RowState.Applied,
        "Already set" => r.State == RowState.AlreadyGood,
        _ => true,
    };

    private bool NeedsAdminRestart(TweakRow r) =>
        r.State == RowState.Unreadable && r.Definition.Provider == "bcd.option" && !ProcessElevator.IsProcessElevated();

    private async Task RestartAsAdminAsync()
    {
        if (!await AskAsync("Restart as administrator?", "Windows only lets administrators read and change boot settings. The app restarts, then click the switch again.", "Restart")) return;
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { return; } // the administrator prompt was declined
        Application.Current.Exit();
    }

    /// <summary>Applying several at once is only allowed after the list has been reviewed.</summary>
    private async Task ApplyRecommendedAsync(IReadOnlyList<TweakRow> rows)
    {
        if (_busy) return;
        var list = string.Join("\n", rows.Select(r => "• " + Name(r)));
        if (!await AskAsync("Review before applying", $"These are applied one at a time. Each saves your original value first and can be undone on the Changes page:\n\n{list}", "Apply them")) return;
        if (!await OfferRestorePointAsync()) return;
        await RunAsync($"Applying {rows.Count} recommended", report =>
            rows.Select(r => _engine.Apply(r.Definition, r.Target, _inventory!, report).Success).ToList().All(ok => ok));
    }

    // ---------- Tools that belong to one tweak page ----------

    private static readonly Dictionary<string, string> PageIntros = new()
    {
        ["windows"] = "Windows settings: mouse, keyboard shortcuts, gaming, File Explorer, taskbar, updates and security.",
        ["gpu"] = "Display and graphics settings, plus your graphics card's own tools.",
        ["power"] = "Power plans and power saving that can make your PC slow to wake up.",
        ["storage"] = "Settings for your SSDs and hard drives.",
        ["network"] = "Network settings, repair commands, and every option of your Ethernet and Wi-Fi adapters.",
        ["devices"] = "How devices talk to the processor, and devices you can turn off.",
        ["timers"] = "Windows timer settings. No frame-rate gain is promised, so measure before and after.",
        ["services"] = "Background services you can switch off. Each switch remembers how it was.",
        ["registry_kernel"] = "Deeper Windows settings for the scheduler and timers. Try one at a time and measure.",
        ["privacy"] = "Ads, tracking and AI features. This is for privacy, not frame rate.",
        ["repair"] = "Unblock Windows tools that malware or an old tweak pack locked.",
        ["debloat"] = "Remove apps you don't use, and what they leave behind.",
        ["browser"] = "Stop browsers running in the background and sending usage reports.",
    };

    private void GoTo(string tag) => Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(i => i.Tag as string == tag);

    private void AddPageTools()
    {
        var buttons = new List<UIElement>();
        if (Page == "debloat")
        {
            AddRevoCard();
            Item("Store apps", Text("Store apps", "Remove the built-in and Microsoft Store apps you don't use."), Btn("Open", () => { GoTo("store"); return Task.CompletedTask; }));
            Item("Cleaner", Text("Cleaner", "Frees space from temporary files, error reports and caches."), Btn("Open", () => { GoTo("cleaner"); return Task.CompletedTask; }));
            FrameCards();
        }
        if (Page is "debloat" or "privacy")
        {
            buttons.Add(CompanionButton("WPD", "WPD.WPD"));
            buttons.Add(CompanionButton("Winaero Tweaker", "winaero.tweaker"));
            buttons.Add(CompanionButton("O&O ShutUp10++", "OO-Software.ShutUp10"));
        }
        if (Page == "gpu" && _inventory is not null)
        {
            var nvidia = _inventory.Gpus.Any(g => g.Vendor == "NVIDIA");
            if (nvidia)
            {
                buttons.Add(Btn("NVIDIA Control Panel", () => { OpenGpuPanel(nvidia: true); return Task.CompletedTask; }));
                buttons.Add(ToolButton("NVIDIA Profile Inspector", "Orbmu2k.nvidiaProfileInspector", "nvidiaProfileInspector.exe"));
                buttons.Add(Btn("Save low-latency profile", () => { SaveNvidiaProfile(); return Task.CompletedTask; }));
            }
            if (_inventory.Gpus.Any(g => g.Vendor == "AMD" && g.IsPhysical))
                buttons.Add(Btn("AMD Software", () => { OpenGpuPanel(nvidia: false); return Task.CompletedTask; }));
            buttons.Add(ToolButton("Display Driver Uninstaller", "Wagnardsoft.DisplayDriverUninstaller", "Display Driver Uninstaller.exe"));
        }
        if (Page == "gpu")
        {
            buttons.Add(Btn("NVIDIA drivers", () => { Open("https://www.nvidia.com/drivers"); return Task.CompletedTask; }));
            buttons.Add(Btn("AMD drivers", () => { Open("https://www.amd.com/en/support"); return Task.CompletedTask; }));
        }
        if (Page == "gpu")
            buttons.Add(Btn("Clean install and driver guides", () =>
            {
                OpenHelp("guides");
                return Task.CompletedTask;
            }));
        if (Page == "power")
        {
            buttons.Add(Btn("Import a power plan", ImportPowerPlanAsync));
            buttons.Add(Btn("Back to Balanced", () => ChangeAsync("Switch to the Balanced plan", "Makes Windows' own Balanced plan the active one.", "Switch",
                report =>
                {
                    var (code, output) = PowerCfg("/setactive", "381b4222-f694-41f0-9685-ff5bb260df2e");
                    Say(report, code == 0 ? StepKind.Done : StepKind.Error, code == 0 ? "Balanced is the active plan." : output);
                    return code == 0;
                })));
        }
        if (buttons.Count == 0) return;
        var tools = new WrapRow();
        foreach (var b in buttons) tools.Children.Add(b);
        List.Items.Add(tools);
    }

    private Task InstallAsync(string name, string id) =>
        ChangeAsync($"Install {name}", "Downloaded from its publisher with winget, which checks the download.", "Install",
            report => new Winget(Tweaker.Core.Apps.AppCatalog.Load()).Install(id, line => Say(report, StepKind.Working, line)) == 0);

    private Button CompanionButton(string name, string id) => Btn($"Install {name}", () => InstallAsync(name, id));

    private static string? FindTool(string id, string exe)
    {
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet");
        var roots = new List<string> { Path.Combine(winget, "Links") };
        var packages = Path.Combine(winget, "Packages");
        if (Directory.Exists(packages)) roots.AddRange(Directory.GetDirectories(packages, id + "_*"));
        foreach (var pf in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            roots.Add(Path.Combine(Environment.GetFolderPath(pf), "Display Driver Uninstaller"));
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
        return roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, exe, options)).FirstOrDefault();
    }

    private Button ToolButton(string name, string id, string exe) =>
        FindTool(id, exe) is { } path
            ? Btn($"Open {name}", () => { Start(path, Path.GetDirectoryName(path)); return Task.CompletedTask; })
            : CompanionButton(name, id);

    private static void Start(string file, string? folder = null)
    {
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = folder ?? "" })?.Dispose(); }
        catch { /* missing program, or the admin prompt was declined */ }
    }

    private void OpenGpuPanel(bool nvidia)
    {
        var apps = _inventory?.InstalledApps ?? [];
        string? Family(string name) => apps.FirstOrDefault(a => a.Name == name)?.FamilyName;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var family = Family(nvidia ? "NVIDIACorp.NVIDIAControlPanel" : "AdvancedMicroDevicesInc-2.AMDRadeonSoftware");
        var exe = Path.Combine(pf, nvidia ? @"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe" : @"AMD\CNext\CNext\RadeonSoftware.exe");
        if (family is not null)
            Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("explorer.exe"), @"shell:AppsFolder\" + family + (nvidia ? "!NVIDIACorp.NVIDIAControlPanel" : "!AMDRadeonsoftwareUWP")) { UseShellExecute = false })?.Dispose();
        else if (File.Exists(exe)) Start(exe);
        else Show(InfoBarSeverity.Warning, "Not installed", nvidia ? "Get NVIDIA App from nvidia.com, or the Control Panel from the Microsoft Store." : "AMD Software comes with the latest driver from amd.com.");
    }

    private void SaveNvidiaProfile()
    {
        (string Name, string Id, string Value)[] settings =
        [
            ("Power management mode", "1057EB71", "1"),
            ("Maximum pre-rendered frames", "007BA09E", "1"),
            ("Shader Cache - Cache Size", "00198FFF", "1"),
            ("Texture filtering - Quality", "00CE2691", "20"),
            ("Threaded optimization", "20C1221E", "1"),
            ("Vertical Sync", "00A879CF", "138413895"),
            ("Variable refresh rate - G-SYNC for windowed mode", "1194F158", "2"),
        ];
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-16\"?>\n<ArrayOfProfile>\n  <Profile>\n    <ProfileName>Base Profile</ProfileName>\n    <Executeables />\n    <Settings>\n");
        foreach (var (name, id, value) in settings)
            sb.Append($"      <ProfileSetting>\n        <SettingNameInfo>{name}</SettingNameInfo>\n        <SettingID>{Convert.ToUInt32(id, 16)}</SettingID>\n        <SettingValue>{value}</SettingValue>\n        <ValueType>Dword</ValueType>\n      </ProfileSetting>\n");
        sb.Append("    </Settings>\n  </Profile>\n</ArrayOfProfile>\n");
        var file = Path.Combine(AppPaths.ReportFolder(), "PortOfTweaks-LowLatency.nip");
        File.WriteAllText(file, sb.ToString(), Encoding.Unicode);
        Show(InfoBarSeverity.Success, "Profile saved", $"{file}\nIn NVIDIA Profile Inspector choose Import, pick this file, then Apply changes.");
    }

    private static (int Code, string Output) PowerCfg(params string[] args)
    {
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("powercfg.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(20_000);
        return (p.ExitCode, output.Trim());
    }

    private async Task ImportPowerPlanAsync()
    {
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".pow");
        if (await picker.PickSingleFileAsync() is not { } file) return;
        await ChangeAsync("Add this power plan", $"{file.Path}\n\nIt is added as a new plan, so it can't overwrite one you have, and it isn't switched on until you pick it in Control Panel.", "Add",
            report =>
            {
                var (code, output) = PowerCfg("/import", file.Path);
                Say(report, code == 0 ? StepKind.Done : StepKind.Error, output);
                return code == 0;
            });
    }

    // ---------- Network adapters ----------

    private async Task ShowAdaptersAsync()
    {
        var version = _pageVersion;
        var adapters = await Task.Run(NetAdapters.List);
        if (version != _pageVersion) return;
        foreach (var a in adapters)
        {
            Heading2($"{a.Alias} · {a.Kind} · {a.Status}");

            Task Net(string tweak, string suffix, string value, string title) =>
                ChangeAsync(title, $"{a.Description}\n\nThe old value is saved, and the connection drops for a few seconds.", "Change",
                    report => _engine.Apply(Def(tweak), new TweakTarget(a.Alias, $"{a.Alias} {suffix}"), _inventory!, report, SettingValue.Of(value)).Success);

            var presets = NetIds.DnsPresets.ToList();
            var current = a.DnsIsAutomatic ? "auto" : string.Join(",", a.Dns);
            var names = presets.Select(p => p.Name).Append("Custom").ToList();
            var index = presets.FindIndex(p => p.Servers == current);
            var dns = Choice($"DNS for {a.Alias}", names, index < 0 ? names.Count - 1 : index,
                i => i < presets.Count ? Net("net.dns-ipv4", "DNS", presets[i].Servers, $"Set DNS to {presets[i].Name}") : Task.CompletedTask);
            var custom = new TextBox { PlaceholderText = "1.1.1.1, 1.0.0.1", Width = 200 };
            var dnsText = Text("DNS", "The service that turns website names into addresses. A faster one loads pages sooner; it doesn't lower game ping.", $"Now: {(a.Dns.Count > 0 ? string.Join(", ", a.Dns) : "none")}{(a.DnsIsAutomatic ? " (automatic)" : "")}");
            dnsText.Children.Add(Row(dns, custom, Btn("Set custom", () =>
            {
                if (NetIds.NormalizeDns(custom.Text) is { } v && v != "auto") return Net("net.dns-ipv4", "DNS", v, $"Set DNS to {v}");
                Show(InfoBarSeverity.Warning, "DNS", "Enter one or two IPv4 addresses, like 1.1.1.1, 1.0.0.1.");
                return Task.CompletedTask;
            })));
            Item($"{a.Alias} DNS", dnsText);

            var address = new TextBox { Text = a.Address ?? "", PlaceholderText = "Address", Width = 140 };
            var mask = new TextBox { Text = a.Prefix?.ToString() ?? "24", PlaceholderText = "Subnet", Width = 120 };
            var gateway = new TextBox { Text = a.Gateway ?? "", PlaceholderText = "Gateway (router)", Width = 140 };
            var ipText = Text("IP address", "This PC's address on your network. Leave it automatic unless you need a fixed one; a wrong one cuts the connection.", a.Dhcp ? "Automatic (the router picks)" : $"Fixed: {a.Address}/{a.Prefix}, gateway {a.Gateway}");
            ipText.Children.Add(Row(address, mask, gateway));
            ipText.Children.Add(Row(Btn("Set fixed address", () =>
            {
                var (value, problem) = NetIds.NormalizeStaticIp(address.Text, mask.Text, gateway.Text);
                if (value is null) { Show(InfoBarSeverity.Warning, "Fixed address", problem ?? "Check the numbers."); return Task.CompletedTask; }
                return ChangeAsync($"Fixed address on {a.Alias}", $"{value.Replace("/", " / ")}\n\nPick an address your router doesn't hand out. The connection drops for a few seconds.", "Set",
                    report =>
                    {
                        var ok = _engine.Apply(Def("net.ipv4-address"), new TweakTarget(a.Alias, $"{a.Alias} IPv4"), _inventory!, report, SettingValue.Of(value)).Success;
                        // Windows stops getting DNS servers from the router once the address is fixed, so keep the ones it had.
                        var keep = a.Dns.Count > 0 ? string.Join(",", a.Dns.Take(2)) : value.Split('/')[2];
                        if (ok && a.DnsIsAutomatic && NetIds.NormalizeDns(keep) is { } pin && pin != "auto")
                            ok &= _engine.Apply(Def("net.dns-ipv4"), new TweakTarget(a.Alias, $"{a.Alias} DNS"), _inventory!, report, SettingValue.Of(pin)).Success;
                        return ok;
                    });
            }), Btn("Automatic", () => Net("net.ipv4-address", "IPv4", "dhcp", "Use an automatic address"))));
            Item($"{a.Alias} IP address", ipText);

            // An adapter has dozens of options, so they sit side by side.
            var options = new CardColumns { ThreeColumnsFrom = 1500 };
            List.Items.Add(options);
            foreach (var p in a.Properties.OrderBy(p => p.DisplayName))
            {
                var editable = p.ValidRegistry.Count > 1 && p.ValidRegistry.Count == p.ValidDisplay.Count
                               && !NetIds.ReadOnlyKeywords.Contains(p.Keyword) && NetIds.IsKeyword(p.Keyword);
                FrameworkElement? control = editable
                    ? Choice($"{p.DisplayName} on {a.Alias}", p.ValidDisplay, Math.Max(0, p.ValidRegistry.ToList().IndexOf(p.RegistryValue)),
                        i => ChangeAsync($"{p.DisplayName}: {p.ValidDisplay[i]}", $"{a.Alias} reconnects for a few seconds. You can undo this on the Changes page.", "Change",
                            report => _engine.Apply(Def("net.adapter-option"),
                                new TweakTarget(NetIds.PropertyTarget(a.Alias, p.Keyword), $"{a.Alias}: {p.DisplayName}"), _inventory!, report, SettingValue.Of(p.ValidRegistry[i])).Success))
                    : null;
                var card = Card(Text(p.DisplayName, Core.Presentation.SettingHelp.ForAdapterOption(p.DisplayName), editable ? "" : $"{p.DisplayValue} (read only)"), control);
                card.Tag = $"{a.Alias} {p.DisplayName}";
                options.Children.Add(card);
            }
        }
        ApplySearch();
    }

    // ---------- Icons ----------

    private static Image Icon() => new() { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Top };

    private static Grid WithIcon(Image image, UIElement text)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(image);
        Grid.SetColumn((FrameworkElement)text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private static Image AppIcon(string id)
    {
        var image = Icon();
        var file = Path.Combine(AppContext.BaseDirectory, "appicons", id + ".png");
        if (File.Exists(file)) image.Source = new BitmapImage(new Uri(file));
        return image;
    }

    private static Image FileIcon(string? path)
    {
        var image = Icon();
        if (path is not null && File.Exists(path)) Load();
        return image;

        async void Load()
        {
            try
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                using var thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 32);
                if (thumb is null) return;
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumb);
                image.Source = bitmap;
            }
            catch { /* no icon is fine */ }
        }
    }

    private static void OpenFileLocation(string path)
    {
        var argument = File.Exists(path) ? $"/select,\"{path}\"" : Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir) ? $"\"{dir}\"" : null;
        if (argument is not null) Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("explorer.exe"), argument) { UseShellExecute = false })?.Dispose();
    }

    private static void OpenFolder(string path)
    {
        var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("explorer.exe"), $"\"{dir}\"") { UseShellExecute = false })?.Dispose();
    }

    private static CheckBox Tick(string name, HashSet<string> set, string key)
    {
        var box = new CheckBox { MinWidth = 0, IsChecked = set.Contains(key) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, $"Select {name}");
        box.Checked += (_, _) => set.Add(key);
        box.Unchecked += (_, _) => set.Remove(key);
        return box;
    }

    // ---------- Options ----------

    private void AddOption(string title, string detail, FrameworkElement control) => List.Items.Add(Card(Text(title, detail), control));

    private void AddMoreOptions()
    {
        AddOption("Skip the startup animation", "Open straight on the Dashboard.",
            Switch(_settings.SkipIntro, "Skip the startup animation", () => { _settings.SkipIntro = !_settings.SkipIntro; _settings.Save(); return Task.CompletedTask; }));
        AddOption("Scan when the app opens", "Scanning only reads; nothing is changed.",
            Switch(_settings.ScanOnLaunch, "Scan when the app opens", () => { _settings.ScanOnLaunch = !_settings.ScanOnLaunch; _settings.Save(); return Task.CompletedTask; }));

        bool starts;
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) starts = key?.GetValue(Product.Name) is string;
        AddOption("Start with Windows", "Opens Port of Tweaks Util when you sign in.", Switch(starts, "Start with Windows", () =>
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
                if (starts) key.DeleteValue(Product.Name, throwOnMissingValue: false);
                else key.SetValue(Product.Name, $"\"{Environment.ProcessPath}\"", RegistryValueKind.String);
                using var log = new FileLog();
                log.Write($"OPTION start with Windows = {!starts}");
            }
            catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't change that", ex.Message); }
            ShowPage();
            return Task.CompletedTask;
        }));

        AddOption("Files", "Everything stays on this PC. Nothing is sent online.", Row(
            Btn("Open logs", () => { OpenFolder(AppPaths.LogFolder); return Task.CompletedTask; }),
            Btn("Open change log", () => { OpenFolder(FileJournalStore.DefaultPath); return Task.CompletedTask; })));
        AddOption("Reset options", "Theme, colour, background, animation and scanning go back to the start. Windows is not touched.", Btn("Reset", async () =>
        {
            if (!await AskAsync("Reset the app's options?", "The app restarts to apply the colour.", "Reset")) return;
            (_settings.SkipIntro, _settings.ScanOnLaunch, _settings.DarkMode, _settings.RiskTolerance) = (false, true, true, 0);
            _settings.Background = null;
            (_settings.BackgroundPicture, _settings.PictureDim, _settings.SquareCorners, _settings.Backdrop) = (false, 70, false, "Port");
            _settings.Save();
            ApplyTheme();
            SaveAccent(UserSettings.PortAccent);
        }));
    }

    private void CopySpecs()
    {
        var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(InventoryView.SpecsText(_inventory!));
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        Show(InfoBarSeverity.Success, "Specs copied", "Paste them into a forum post or support chat.");
    }

    private void BackupStartup()
    {
        try
        {
            var file = Path.Combine(AppPaths.ReportFolder(), $"startup-backup-{DateTime.Now:yyyyMMdd-HHmm}.json");
            File.WriteAllText(file, JsonSerializer.Serialize(_inventory!.StartupEntries, new JsonSerializerOptions { WriteIndented = true }));
            using var log = new FileLog();
            log.Write($"STARTUP backup written to {file}");
            OpenFileLocation(file);
            Show(InfoBarSeverity.Success, "Backup saved", file);
        }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't save the backup", ex.Message); }
    }
}
