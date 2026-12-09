namespace Tweaker.Core.Tweaks;

/// <summary>
/// A setting's value as recorded before/after a change. Exists=false means the setting was absent,
/// so undo must delete it rather than write a guessed "Windows default".
/// </summary>
public sealed record SettingValue(bool Exists, string? Value)
{
    public static readonly SettingValue Absent = new(false, null);
    public static SettingValue Of(string value) => new(true, value);
    public override string ToString() => Exists ? Value ?? "" : "(not set)";
}

public enum ChangeState
{
    /// <summary>Original recorded, change about to be written. If this is the last event, the app stopped mid-change.</summary>
    Pending,
    Applied,
    /// <summary>The change didn't take effect and the original was restored automatically.</summary>
    RolledBack,
    /// <summary>Something failed and the original couldn't be confirmed. Undo is still offered.</summary>
    Failed,
    Reverted,
}

/// <summary>One line in the change log. The log is append-only; a change's state is its latest event.</summary>
public sealed record JournalEvent(
    Guid ChangeId,
    string TweakId,
    string TargetId,
    string TargetLabel,
    string Title,
    ChangeState State,
    SettingValue Original,
    SettingValue Desired,
    DateTimeOffset At,
    string? Note = null,
    bool Reversible = true);

public interface IJournalStore
{
    /// <summary>Must be durable when it returns: the change log is written before the system is touched.</summary>
    void Append(JournalEvent e);
    IReadOnlyList<JournalEvent> ReadAll();
}

public sealed class MemoryJournalStore : IJournalStore
{
    private readonly List<JournalEvent> _events = [];
    public void Append(JournalEvent e) => _events.Add(e);
    public IReadOnlyList<JournalEvent> ReadAll() => _events.ToList();
}

public sealed record ChangeRecord(JournalEvent First, JournalEvent Latest)
{
    public Guid Id => First.ChangeId;
    public string TweakId => First.TweakId;
    public string TargetId => First.TargetId;
    public ChangeState State => Latest.State;
    public DateTimeOffset StartedAt => First.At;

    /// <summary>Applied and not undone.</summary>
    public bool IsActive => State == ChangeState.Applied && First.Reversible;

    /// <summary>The app stopped between recording and confirming. Offered for undo on next launch.</summary>
    public bool IsIncomplete => State == ChangeState.Pending && First.Reversible;

    /// <summary>Anything the user may still want to undo.</summary>
    public bool CanUndo => First.Reversible && State is ChangeState.Applied or ChangeState.Pending or ChangeState.Failed;
}

public static class Journal
{
    /// <summary>Every change, oldest first, folded to its latest state.</summary>
    public static IReadOnlyList<ChangeRecord> Changes(IJournalStore store) =>
        store.ReadAll()
            .GroupBy(e => e.ChangeId)
            .Select(g => new ChangeRecord(g.First(), g.Last()))
            .OrderBy(c => c.StartedAt)
            .ToList();
}
