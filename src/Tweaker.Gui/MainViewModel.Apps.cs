using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Tweaker.Apply;
using Tweaker.Core.Apps;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed class AppVm(AppEntry entry, bool installed, Brush tile, Action changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public AppEntry Entry { get; } = entry;
    public bool IsInstalled { get; } = installed;
    public Brush TileBrush { get; } = tile;

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            changed();
        }
    }

    public string Name => Entry.Name;
    public string Id => Entry.Id;
    public string Initial => Entry.Name.TrimStart('.').Length > 0 ? Entry.Name.TrimStart('.')[..1].ToUpperInvariant() : "?";
    public string Tooltip => $"{Entry.Description}\n{Entry.Id}{(IsInstalled ? "\nInstalled" : "")}";

    /// <summary>The app's own icon, from its Start menu shortcut when it's installed; otherwise the letter tile shows.</summary>
    public System.Windows.Media.ImageSource? Icon => (IsInstalled ? StartMenuIcons.For(Entry.Name) : null) ?? BundledIcons.For(Entry.Id);
    public bool HasIcon => Icon is not null;
}

public sealed class AppGroupVm(string category, IReadOnlyList<AppVm> apps)
{
    public string Category { get; } = category;
    public IReadOnlyList<AppVm> Apps { get; } = apps;
    public string CountText => $"{Apps.Count} app{(Apps.Count == 1 ? "" : "s")}";
}

public sealed partial class MainViewModel
{
    private readonly IReadOnlyList<AppEntry> _appCatalog = LoadAppCatalog();
    private readonly HashSet<string> _selectedAppIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _installedAppIds = new(StringComparer.OrdinalIgnoreCase);
    private Winget? _winget;
    private bool _appsLoaded;

    private static IReadOnlyList<AppEntry> LoadAppCatalog()
    {
        try { return AppCatalog.Load(); }
        catch { return []; }
    }

    // Tile colours for the app initials, picked by name so each app keeps its colour.
    private static readonly string[] TilePalette = ["#7C3AED", "#2563EB", "#0891B2", "#059669", "#CA8A04", "#EA580C", "#DB2777", "#4F46E5"];

    public ObservableCollection<AppGroupVm> AppGroups { get; } = [];

    private string _appsStatus = "";
    public string AppsStatus { get => _appsStatus; private set => Set(ref _appsStatus, value); }

    private string _appSearch = "";
    public string AppSearch
    {
        get => _appSearch;
        set { if (Set2(ref _appSearch, value)) Fill(); }
    }

    private int _installCount;
    public int InstallCount { get => _installCount; private set => Set(ref _installCount, value); }

    private int _uninstallCount;
    public int UninstallCount { get => _uninstallCount; private set => Set(ref _uninstallCount, value); }

    private bool _hasAppSelection;
    public bool HasAppSelection { get => _hasAppSelection; private set => Set(ref _hasAppSelection, value); }

    private string _selectionText = "No apps selected";
    public string SelectionText { get => _selectionText; private set => Set(ref _selectionText, value); }

    public IReadOnlyList<AppEntry> SelectedToInstall =>
        _appCatalog.Where(a => _selectedAppIds.Contains(a.Id) && !_installedAppIds.Contains(a.Id)).ToList();

    public IReadOnlyList<AppEntry> SelectedToUninstall =>
        _appCatalog.Where(a => _selectedAppIds.Contains(a.Id) && _installedAppIds.Contains(a.Id)).ToList();

    private bool Set2<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        Set(ref field, value, name);
        return true;
    }

    private void SelectionChanged()
    {
        _selectedAppIds.Clear();
        foreach (var a in AppGroups.SelectMany(g => g.Apps).Where(a => a.IsSelected)) _selectedAppIds.Add(a.Id);
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        InstallCount = SelectedToInstall.Count;
        UninstallCount = SelectedToUninstall.Count;
        var total = _selectedAppIds.Count;
        SelectionText = total == 0 ? "No apps selected" : $"{total} app{(total == 1 ? "" : "s")} selected";
        HasAppSelection = total > 0;
    }

    public void SelectAllIn(string category)
    {
        var group = AppGroups.FirstOrDefault(g => g.Category == category);
        if (group is null) return;
        var select = group.Apps.Any(a => !a.IsSelected); // second click clears
        foreach (var a in group.Apps) a.IsSelected = select;
    }

    public void ClearAppSelection()
    {
        foreach (var a in AppGroups.SelectMany(g => g.Apps)) a.IsSelected = false;
        _selectedAppIds.Clear();
        UpdateCounts();
    }

    /// <summary>Loads which apps are already installed (winget export, read-only), then shows the list.</summary>
    public async Task LoadAppsAsync(bool force = false)
    {
        if ((_appsLoaded && !force) || IsBusy) return;
        if (!Winget.IsAvailable)
        {
            AppsStatus = "winget (App Installer) isn't installed, so apps can't be installed from here. Get 'App Installer' from the Microsoft Store.";
            Fill();
            return;
        }
        _winget ??= new Winget(_appCatalog);
        AppsStatus = "Checking which apps are already installed…";
        Fill();
        try
        {
            _installedAppIds = await Task.Run(() => _winget.InstalledIds());
            var count = _appCatalog.Count(a => _installedAppIds.Contains(a.Id));
            AppsStatus = $"{_appCatalog.Count} apps · {count} installed (green dot). Installed from each publisher with winget, which checks every download.";
            _appsLoaded = true;
        }
        catch (Exception ex)
        {
            AppsStatus = $"Couldn't check installed apps ({ex.Message}). You can still install.";
        }
        Fill();
    }

    private void Fill()
    {
        var q = AppSearch.Trim();
        AppGroups.Clear();
        foreach (var g in _appCatalog
                     .Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                 || a.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                                 || a.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                     .GroupBy(a => a.Category))
        {
            var apps = g.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(a =>
            {
                var vm = new AppVm(a, _installedAppIds.Contains(a.Id),
                    new SolidColorBrush((Color)ColorConverter.ConvertFromString(TilePalette[Math.Abs(StableHash(a.Id)) % TilePalette.Length])),
                    SelectionChanged);
                if (_selectedAppIds.Contains(a.Id)) vm.IsSelected = true;
                return vm;
            }).ToList();
            AppGroups.Add(new AppGroupVm(g.Key, apps));
        }
        UpdateCounts();
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            var h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h == int.MinValue ? 0 : h;
        }
    }

    public Task InstallAppsAsync(IReadOnlyList<AppEntry> apps) =>
        RunAppJobAsync($"Installing {(apps.Count == 1 ? apps[0].Name : $"{apps.Count} apps")}", report =>
        {
            var ok = true;
            for (var i = 0; i < apps.Count; i++)
            {
                var a = apps[i];
                report(StepKind.Working, $"[{i + 1}/{apps.Count}] Installing {a.Name} ({a.Id}) with winget");
                var code = _winget!.Install(a.Id, line => report(StepKind.Working, line));
                report(code == 0 ? StepKind.Done : StepKind.Error, code == 0
                    ? $"{a.Name} installed."
                    : $"{a.Name} didn't install (winget exit code {code}). The lines above say why.");
                ok &= code == 0;
            }
            return ok;
        });

    public Task UninstallAppsAsync(IReadOnlyList<AppEntry> apps) =>
        RunAppJobAsync($"Uninstalling {(apps.Count == 1 ? apps[0].Name : $"{apps.Count} apps")}", report =>
        {
            var ok = true;
            for (var i = 0; i < apps.Count; i++)
            {
                var a = apps[i];
                report(StepKind.Working, $"[{i + 1}/{apps.Count}] Uninstalling {a.Name} ({a.Id}) with winget");
                var code = _winget!.Uninstall(a.Id, line => report(StepKind.Working, line));
                report(code == 0 ? StepKind.Done : StepKind.Error, code == 0
                    ? $"{a.Name} uninstalled."
                    : $"{a.Name} wasn't uninstalled (winget exit code {code}). The lines above say why.");
                ok &= code == 0;
            }
            return ok;
        });

    /// <summary>Streams a winget job into the live activity panel and the log, then refreshes installed status.</summary>
    private async Task RunAppJobAsync(string title, Func<Action<StepKind, string>, bool> job)
    {
        if (IsBusy || _winget is null) return;
        IsBusy = true;
        ShowActivity = true;
        Activity.Clear();
        ActivityTitle = title;
        ActivityBrush = GetBrush("Accent");
        var dispatcher = Application.Current.Dispatcher;

        var ok = await Task.Run(() =>
        {
            using var log = new FileLog();
            log.Write($"APPS {title}");
            void Report(StepKind kind, string text)
            {
                log.Write($"  {kind}: {text}");
                dispatcher.Invoke(() => Activity.Add(ToStep(new EngineStep(kind, text, DateTimeOffset.Now))));
            }
            try { return job(Report); }
            catch (Exception ex)
            {
                Report(StepKind.Error, ex.Message);
                return false;
            }
        });

        ActivityTitle = ok ? $"{title} · done" : $"{title} · didn't complete";
        ActivityBrush = GetBrush(ok ? "Sev.Ok" : "Sev.Critical");
        IsBusy = false;
        ClearAppSelection();
        await LoadAppsAsync(force: true);
    }
}

/// <summary>Matches app names to Start menu shortcuts (all users and current user) to show real app icons. Read-only.</summary>
internal static class StartMenuIcons
{
    private static readonly Lazy<List<(string Name, string Path)>> Links = new(() =>
    {
        var list = new List<(string, string)>();
        foreach (var root in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
        {
            var dir = Environment.GetFolderPath(root);
            if (!System.IO.Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in System.IO.Directory.EnumerateFiles(dir, "*.lnk", new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    list.Add((System.IO.Path.GetFileNameWithoutExtension(f), f));
            }
            catch { /* unreadable folder */ }
        }
        return list;
    });

    private static readonly Dictionary<string, System.Windows.Media.ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static string? Target(string lnk)
    {
        try
        {
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            dynamic link = ((dynamic)shell).CreateShortcut(lnk);
            string target = link.TargetPath;
            return !string.IsNullOrWhiteSpace(target) && System.IO.File.Exists(target) ? target : null;
        }
        catch { return null; }
    }

    public static System.Windows.Media.ImageSource? For(string appName)
    {
        if (Cache.TryGetValue(appName, out var hit)) return hit;
        static string Key(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var want = Key(appName.Split('(')[0]);
        var link = Links.Value
            .Where(l => !l.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase))
            .Select(l => (l.Path, K: Key(l.Name)))
            .Where(l => l.K.Length >= 3 && want.Length >= 3 && (l.K == want || l.K.StartsWith(want) || want.StartsWith(l.K)))
            .OrderBy(l => Math.Abs(l.K.Length - want.Length))
            .Select(l => l.Path).FirstOrDefault();
        // Use the shortcut's target program so the icon has no shortcut arrow on it.
        var icon = link is null ? null : FileIcons.For(Target(link) ?? link);
        Cache[appName] = icon;
        return icon;
    }
}

/// <summary>Icons shipped inside the exe (assets/appicons), so apps that aren't installed still show a logo. Nothing is downloaded at run time.</summary>
internal static class BundledIcons
{
    private static readonly Dictionary<string, System.Windows.Media.ImageSource?> Cache = [];

    public static System.Windows.Media.ImageSource? For(string id)
    {
        if (Cache.TryGetValue(id, out var hit)) return hit;
        System.Windows.Media.ImageSource? img = null;
        try
        {
            var uri = new Uri($"pack://application:,,,/AppIcons/{id.Replace('+', 'p')}.png", UriKind.Absolute);
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            img = bmp;
        }
        catch { }
        Cache[id] = img;
        return img;
    }
}
