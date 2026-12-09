using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Tweaker.Core.Model;
using Tweaker.Core.Parsing;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed class StartupRowVm(Action selectionChanged) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public required StartupEntry Entry { get; init; }
    public required TweakTarget? Target { get; init; }
    public required bool IsProtected { get; init; }
    public required bool IsEnabled { get; init; }
    public required ChangeRecord? DisabledByApp { get; init; }
    public required ImageSource? Icon { get; init; }
    public required Brush StatusBrush { get; init; }
    public required bool NeedsAdmin { get; init; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value || !CanChange) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            selectionChanged();
        }
    }

    public string Name => Entry.Name;
    public string Command => Entry.Command;
    public bool CanChange => !IsProtected && Target is not null;
    public bool HasIcon => Icon is not null;
    public string Initial => Entry.Name.Length > 0 ? Entry.Name[..1].ToUpperInvariant() : "?";
    public string StatusText => IsProtected ? "Protected" : IsEnabled ? "Enabled" : "Disabled";
    public string ExecutablePath => StartupCommand.ExecutablePath(Entry.Command) ?? "";
    public string AdminNote => NeedsAdmin ? "All users: changing it asks for admin permission once." : "";

    public string SourceText => Entry.Location switch
    {
        "Registry · just you" => "HKCU · Run",
        "Registry · all users" => "HKLM · Run",
        "Registry · all users (32-bit)" => "HKLM · Run32",
        "Startup folder · just you" => "Folder · you",
        "Startup folder · all users" => "Folder · all",
        var l => l,
    };

    public string Source => Entry.Location.StartsWith("Startup folder", StringComparison.Ordinal) ? "Folder"
        : Entry.Location.Contains("just you", StringComparison.Ordinal) ? "Just you" : "All users";
}

public sealed partial class MainViewModel
{
    public ObservableCollection<StartupRowVm> StartupItems { get; } = [];

    private string _startupSearch = "";
    public string StartupSearch { get => _startupSearch; set { if (Set2(ref _startupSearch, value)) RefreshStartup(); } }

    private string _startupSource = "All";
    public string StartupSource { get => _startupSource; set { if (Set2(ref _startupSource, value)) RefreshStartup(); } }

    private string _startupStatus = "Any";
    public string StartupStatus { get => _startupStatus; set { if (Set2(ref _startupStatus, value)) RefreshStartup(); } }

    private string _startupSummary = "";
    public string StartupSummary { get => _startupSummary; private set => Set(ref _startupSummary, value); }

    private int _startupSelectedCount;
    public int StartupSelectedCount { get => _startupSelectedCount; private set => Set(ref _startupSelectedCount, value); }

    private int _deletedStartupCount;
    public int DeletedStartupCount { get => _deletedStartupCount; private set => Set(ref _deletedStartupCount, value); }

    private TweakDefinition? Def(string id) => _engine?.Catalog.Find(id);

    public void RefreshStartup()
    {
        var keepSelected = StartupItems.Where(s => s.IsSelected).Select(s => s.Entry.Location + "|" + s.Entry.Name).ToHashSet();
        StartupItems.Clear();
        if (Inventory is null || _engine is null) return;

        var disable = Def("startup.disable-entry");
        var active = _engine.Changes().Where(c => c.IsActive).ToList();
        var rows = new List<StartupRowVm>();
        foreach (var e in Inventory.StartupEntries)
        {
            var target = Conditions.StartupTarget(e);
            var isProtected = Conditions.IsProtectedStartup(e);
            var enabled = true;
            if (target is not null && disable is not null && !isProtected)
            {
                try
                {
                    var p = _engine.ProviderFor(disable);
                    var v = p.Read(disable, target);
                    enabled = p.Describe(disable, v) != "Disabled at startup";
                }
                catch { /* unknown: treat as enabled */ }
            }
            var path = StartupCommand.ExecutablePath(e.Command);
            rows.Add(new StartupRowVm(StartupSelectionChanged)
            {
                Entry = e,
                Target = target,
                IsProtected = isProtected,
                IsEnabled = enabled,
                DisabledByApp = target is null ? null : active.LastOrDefault(c => c.TweakId == "startup.disable-entry" && c.TargetId == target.Id),
                Icon = FileIcons.For(path),
                StatusBrush = GetBrush(isProtected ? "Sev.Info" : enabled ? "Sev.Ok" : "Muted"),
                NeedsAdmin = target?.Id.StartsWith("HKLM|", StringComparison.Ordinal) == true,
            });
        }

        var q = StartupSearch.Trim();
        foreach (var r in rows
                     .Where(r => q.Length == 0 || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Command.Contains(q, StringComparison.OrdinalIgnoreCase))
                     .Where(r => StartupSource == "All" || r.Source == StartupSource)
                     .Where(r => StartupStatus == "Any" || (StartupStatus == "Enabled") == (r.IsEnabled && !r.IsProtected))
                     .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            StartupItems.Add(r);
            if (keepSelected.Contains(r.Entry.Location + "|" + r.Entry.Name)) r.IsSelected = true;
        }

        DeletedStartupCount = active.Count(c => c.TweakId == "startup.delete-entry");
        var disabledCount = rows.Count(r => !r.IsEnabled && !r.IsProtected);
        StartupSummary = $"{rows.Count} item{(rows.Count == 1 ? "" : "s")} · {disabledCount} disabled" +
                         (DeletedStartupCount > 0 ? $" · {DeletedStartupCount} deleted (can be restored)" : "");
        StartupSelectionChanged();
    }

    private void StartupSelectionChanged() => StartupSelectedCount = StartupItems.Count(s => s.IsSelected);

    public void SelectAllStartup(bool select)
    {
        foreach (var r in StartupItems.Where(r => r.CanChange)) r.IsSelected = select;
    }

    /// <summary>Switch on = starts with Windows. Undoes the app's own disable when there is one, otherwise enables like Task Manager.</summary>
    public Task ToggleStartupAsync(StartupRowVm row)
    {
        if (!row.CanChange || row.Target is null) return Task.CompletedTask;
        if (row.IsEnabled)
            return RunAsync($"Disabling at startup: {row.Name}", report =>
                _engine!.Apply(Def("startup.disable-entry")!, row.Target, Inventory!, report).Success);
        if (row.DisabledByApp is { } change)
            return RunAsync($"Enabling at startup: {row.Name}", report => _engine!.Undo(change, report).Success);
        return RunAsync($"Enabling at startup: {row.Name}", report =>
            _engine!.Apply(Def("startup.enable-entry")!, row.Target, Inventory!, report).Success);
    }

    public Task DeleteStartupAsync(IReadOnlyList<StartupRowVm> rows) =>
        RunAsync($"Deleting {rows.Count} startup entr{(rows.Count == 1 ? "y" : "ies")}", report =>
        {
            var ok = true;
            foreach (var r in rows.Where(r => r.CanChange))
            {
                report(new EngineStep(StepKind.Working, $"— {r.Name}", DateTimeOffset.Now));
                ok &= _engine!.Apply(Def("startup.delete-entry")!, r.Target!, Inventory!, report).Success;
            }
            return ok;
        });

    public Task RestoreDeletedStartupAsync() =>
        RunAsync("Restoring deleted startup entries", report =>
            _engine!.Changes().Where(c => c.IsActive && c.TweakId == "startup.delete-entry")
                .OrderByDescending(c => c.StartedAt)
                .Select(c => _engine.Undo(c, report)).ToList().All(r => r.Success));

    /// <summary>Saves the current list (name, where it lives, command, status) to a JSON file in Documents.</summary>
    public string BackupStartup()
    {
        var dir = AppPaths.ReportFolder();
        var file = Path.Combine(dir, $"startup-backup-{DateTime.Now:yyyyMMdd-HHmm}.json");
        var items = (Inventory?.StartupEntries ?? []).Select(e => new
        {
            e.Name, e.Location, e.Command,
            Status = StartupItems.FirstOrDefault(s => s.Entry == e)?.StatusText ?? "",
        });
        File.WriteAllText(file, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        using var log = new FileLog();
        log.Write($"STARTUP backup written to {file}");
        return file;
    }

    public static void OpenFileLocation(string path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
        else if (Directory.Exists(Path.GetDirectoryName(path))) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(path)}\"") { UseShellExecute = false })?.Dispose();
    }
}
