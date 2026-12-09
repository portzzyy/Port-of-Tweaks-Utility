using System.Collections.ObjectModel;
using System.ComponentModel;
using Tweaker.Apply;
using Tweaker.Core.Tweaks;

namespace Tweaker.Gui;

public sealed class CleanRowVm(CleanCategory category, Action changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    public CleanCategory Category { get; } = category;
    public string Title => Category.Title;
    public string Description => Category.Description;
    public bool NeedsAdmin => Category.AnyAdmin;

    private bool _isSelected = category.DefaultOn;
    public bool IsSelected { get => _isSelected; set { if (_isSelected == value) return; _isSelected = value; Raise(nameof(IsSelected)); changed(); } }

    private CleanMeasure? _measure;
    public CleanMeasure? Measure { get => _measure; set { _measure = value; Raise(nameof(SizeText)); Raise(nameof(Measure)); } }

    public string SizeText => Measure switch
    {
        null => "Not analyzed",
        { Files: 0, Unreadable: true } => "Needs admin to measure",
        { Files: 0 } => "Nothing to clean",
        var m => $"{Cleaner.Size(m.Bytes)} · {m.Files:N0} file{(m.Files == 1 ? "" : "s")}" + (m.Unreadable ? " + admin-only folders" : ""),
    };
}

public sealed partial class MainViewModel
{
    public ObservableCollection<CleanRowVm> CleanRows { get; } = [];

    private string _cleanSummary = "Pick what to clean, then Analyze to see how much space it frees.";
    public string CleanSummary { get => _cleanSummary; private set => Set(ref _cleanSummary, value); }

    private void EnsureCleanRows()
    {
        if (CleanRows.Count > 0) return;
        foreach (var c in Cleaner.Categories()) CleanRows.Add(new CleanRowVm(c, UpdateCleanSummary));
    }

    private void UpdateCleanSummary()
    {
        var picked = CleanRows.Where(r => r.IsSelected).ToList();
        var bytes = picked.Sum(r => r.Measure?.Bytes ?? 0);
        CleanSummary = picked.Count == 0 ? "Nothing selected."
            : picked.All(r => r.Measure is null) ? $"{picked.Count} selected. Analyze to see how much space they free."
            : $"{picked.Count} selected · about {Cleaner.Size(bytes)} to free";
    }

    public async Task AnalyzeCleanAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        CleanSummary = "Analyzing…";
        try
        {
            foreach (var r in CleanRows)
                r.Measure = await Task.Run(() => { try { return Cleaner.Measure(r.Category); } catch { return new CleanMeasure(0, 0, true); } });
        }
        finally { IsBusy = false; }
        UpdateCleanSummary();
    }

    /// <summary>Deletes the selected categories. Admin-only folders go through one UAC prompt for all of them.</summary>
    public async Task CleanAsync(IReadOnlyList<CleanRowVm> rows)
    {
        if (_engine is null || IsBusy) return;
        await RunAsync($"Cleaning {rows.Count} categor{(rows.Count == 1 ? "y" : "ies")}", report =>
        {
            void Say(StepKind k, string t) => report(new EngineStep(k, t, DateTimeOffset.Now));
            long freed = 0; int deleted = 0, skipped = 0;
            foreach (var r in rows)
            {
                Say(StepKind.Working, $"— {r.Title}");
                var res = Cleaner.Clean(r.Category, includeAdminRoots: ProcessElevator.IsProcessElevated(), line => Say(StepKind.Working, line));
                freed += res.BytesFreed; deleted += res.Deleted; skipped += res.Skipped;
            }
            var admin = rows.Where(r => r.NeedsAdmin && !r.Category.IsRecycleBin).Select(r => r.Category.Id).ToList();
            var ok = true;
            if (admin.Count > 0 && !ProcessElevator.IsProcessElevated())
            {
                Say(StepKind.Warning, "Some folders need administrator rights. Windows will ask for permission once.");
                try
                {
                    var res = Cleaner.CleanElevated(Environment.ProcessPath ?? "PortOfTweaksUtil.exe", admin);
                    freed += res.BytesFreed; deleted += res.Deleted; skipped += res.Skipped;
                    Say(StepKind.Done, $"Admin-only folders: {res.Deleted:N0} files deleted");
                }
                catch (Exception ex) { Say(StepKind.Error, ex.Message); ok = false; }
            }
            var summary = $"Freed {Cleaner.Size(freed)}: {deleted:N0} file{(deleted == 1 ? "" : "s")} deleted" +
                          (skipped > 0 ? $", {skipped:N0} skipped because they were in use" : "");
            _engine.RecordOneOff("cleaner.run", "Cleaner", string.Join(", ", rows.Select(r => r.Title)), Cleaner.Size(freed) + " freed", summary);
            Say(StepKind.Done, summary);
            Say(StepKind.Done, "Recorded in your change log. Deleted files can't be brought back.");
            return ok;
        });
        await AnalyzeCleanAsync();
    }
}
