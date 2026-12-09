using System.Collections.ObjectModel;
using System.ComponentModel;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;

namespace Tweaker.Gui;

public sealed class StoreAppRowVm(Action selectionChanged) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public required InstalledApp App { get; init; }
    public required bool CanRemove { get; init; }
    public required bool IsPreinstalled { get; init; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value || !CanRemove) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            selectionChanged();
        }
    }

    /// <summary>The name from Start, or a readable version of the package name when Start has none.</summary>
    public string Title => !string.IsNullOrWhiteSpace(App.DisplayName) ? App.DisplayName! : Readable(App.Name);
    public string PackageName => App.Name;
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";
    public bool IsProtected => !CanRemove;
    public string StatusText => CanRemove ? (IsPreinstalled ? "Preinstalled" : "Removable") : "Protected";
    public string Why => CanRemove
        ? "Removed for your account only. Undo re-registers it from its folder when Windows kept the files."
        : App.NonRemovable ? "Windows marks this app as non-removable."
        : App.IsSystem ? "Part of Windows itself."
        : "Store, Xbox/Game Bar, security or a framework other apps need: never removed by this app.";

    /// <summary>"Microsoft.ZuneMusic" → "Zune Music", "Microsoft.HEVCVideoExtension" → "HEVC Video Extension"; "SpotifyAB.SpotifyMusic" → "Spotify Music".</summary>
    private static string Readable(string name)
    {
        var last = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < last.Length; i++)
        {
            // Word breaks: "fooBar", "AV1Video", and the end of an acronym ("HEVCVideo" → "HEVC Video").
            var c = last[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(last[i - 1]) || char.IsDigit(last[i - 1])
                    || (char.IsUpper(last[i - 1]) && i + 1 < last.Length && char.IsLower(last[i + 1]))))
                sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }
}

public sealed partial class MainViewModel
{
    public ObservableCollection<StoreAppRowVm> StoreApps { get; } = [];

    private string _storeSearch = "";
    public string StoreSearch { get => _storeSearch; set { if (Set2(ref _storeSearch, value)) RefreshStoreApps(); } }

    private bool _storeOnlyRemovable = true;
    public bool StoreOnlyRemovable { get => _storeOnlyRemovable; set { if (Set2(ref _storeOnlyRemovable, value)) RefreshStoreApps(); } }

    private string _storeSummary = "";
    public string StoreSummary { get => _storeSummary; private set => Set(ref _storeSummary, value); }

    private int _storeSelectedCount;
    public int StoreSelectedCount { get => _storeSelectedCount; private set => Set(ref _storeSelectedCount, value); }

    private int _removedStoreCount;
    public int RemovedStoreCount { get => _removedStoreCount; private set => Set(ref _removedStoreCount, value); }

    private static readonly Lazy<IReadOnlyDictionary<string, string>> DebloatList = new(TweakCatalog.LoadDebloatList);

    public void RefreshStoreApps()
    {
        var keep = StoreApps.Where(s => s.IsSelected).Select(s => s.PackageName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        StoreApps.Clear();
        if (Inventory is null) return;

        var rows = Inventory.InstalledApps
            .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new StoreAppRowVm(StoreSelectionChanged)
            {
                App = a,
                CanRemove = TweakCatalog.IsRemovableApp(a),
                IsPreinstalled = DebloatList.Value.ContainsKey(a.Name),
            })
            .ToList();

        var q = StoreSearch.Trim();
        foreach (var r in rows
                     .Where(r => !StoreOnlyRemovable || r.CanRemove)
                     .Where(r => q.Length == 0 || r.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || r.PackageName.Contains(q, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(r => r.CanRemove ? 0 : 1).ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase))
        {
            StoreApps.Add(r);
            if (keep.Contains(r.PackageName)) r.IsSelected = true;
        }

        RemovedStoreCount = _engine?.Changes().Count(c => c.IsActive && c.TweakId == "debloat.remove-app") ?? 0;
        var removable = rows.Count(r => r.CanRemove);
        StoreSummary = $"{rows.Count} Store apps · {removable} removable · {rows.Count - removable} protected" +
                       (RemovedStoreCount > 0 ? $" · {RemovedStoreCount} removed (can be restored)" : "");
        StoreSelectionChanged();
    }

    private void StoreSelectionChanged() => StoreSelectedCount = StoreApps.Count(s => s.IsSelected);

    public void SelectAllStore(bool select)
    {
        foreach (var r in StoreApps.Where(r => r.CanRemove)) r.IsSelected = select;
    }

    public Task UninstallStoreAppsAsync(IReadOnlyList<StoreAppRowVm> rows) =>
        RunAsync($"Removing {rows.Count} Store app{(rows.Count == 1 ? "" : "s")}", report =>
        {
            var def = Def("debloat.remove-app")!;
            var ok = true;
            foreach (var r in rows.Where(r => r.CanRemove))
            {
                report(new EngineStep(StepKind.Working, $"— {r.Title}", DateTimeOffset.Now));
                ok &= _engine!.Apply(def, new TweakTarget(r.PackageName, r.Title), Inventory!, report).Success;
            }
            return ok;
        });

    public Task RestoreRemovedStoreAppsAsync() =>
        RunAsync("Restoring removed Store apps", report =>
            _engine!.Changes().Where(c => c.IsActive && c.TweakId == "debloat.remove-app")
                .OrderByDescending(c => c.StartedAt)
                .Select(c => _engine.Undo(c, report)).ToList().All(r => r.Success));
}
