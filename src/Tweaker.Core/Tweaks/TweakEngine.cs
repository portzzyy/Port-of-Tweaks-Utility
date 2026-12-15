using Tweaker.Core.Model;

namespace Tweaker.Core.Tweaks;

/// <summary>Reads and writes one kind of setting. Implementations live in Tweaker.Apply.</summary>
public interface ISettingProvider
{
    string Kind { get; }
    SettingValue Read(TweakDefinition t, TweakTarget target);
    /// <summary>The value the tweak wants, given what's there now (e.g. the max refresh rate of this monitor).</summary>
    SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current);
    /// <summary>Writes the value. An absent value means "delete the setting".</summary>
    void Write(TweakDefinition t, TweakTarget target, SettingValue value);
    /// <summary>Plain-language description of a value, e.g. "Enhance pointer precision: On".</summary>
    string Describe(TweakDefinition t, SettingValue value);

    /// <summary>Some targets need admin even when others don't (e.g. all-users startup entries).</summary>
    bool RequiresAdmin(TweakDefinition t, TweakTarget target) => t.RequiresAdmin;
}

/// <summary>A one-off job such as clearing a cache. Logged, but there's no previous state to restore.</summary>
public interface IActionProvider
{
    string Kind { get; }
    /// <summary>Current state in plain language, e.g. "1.2 GB of shader caches".</summary>
    string Describe();
    /// <summary>Runs the job, reporting progress lines, and returns a summary of what it did.</summary>
    string Run(Action<string> progress);
}

/// <summary>Runs one write with administrator rights (one UAC prompt). Used only for tweaks that need admin.</summary>
public interface IElevator
{
    bool IsElevated { get; }
    void WriteElevated(TweakDefinition t, TweakTarget target, SettingValue value);
}

public enum StepKind { Working, Done, Warning, Error }

/// <summary>One line in the live activity log shown while a change is applied or undone.</summary>
public sealed record EngineStep(StepKind Kind, string Text, DateTimeOffset At);

public sealed record TweakResult(bool Success, bool Changed, string Summary);

public enum RowState { Recommended, Optional, Applied, AlreadyGood, NotApplicable, Unreadable }

/// <summary>One tweak on one target. Desired describes what the tweak would set (null when it can't be read).</summary>
public sealed record TweakRow(TweakDefinition Definition, TweakTarget Target, RowState State, string Current, string? Reason, ChangeRecord? Change, string? Desired = null)
{
    public bool TwoWay => Definition.OffValue is not null;
    /// <summary>Where the on/off switch sits: a two-way switch follows the PC, a one-way one follows this app's changes.</summary>
    public bool IsOn => TwoWay ? Current == Desired : State == RowState.Applied;
    public bool CanToggle => State is RowState.Recommended or RowState.Optional or RowState.Applied
        || (TwoWay && State == RowState.AlreadyGood);

    /// <summary>For list tweaks (services, watched values, apps) the item is the title, not the shared tweak title.</summary>
    public string ItemTitle => Definition.Target is "appx" or "regvalues" or "service" ? Target.Label : Definition.Title;

    public string ItemDescription => Definition.Target == "regvalues" && RegistryValueList.Find(Definition, Target.Id) is { } v
        ? $"{v.Note} {(v.Default is int d ? $"Windows default: {d}." : "Windows leaves this unset by default.")}"
        : Definition.Target == "service" && ServiceList.Find(Definition, Target.Id) is { } s
            ? $"{s.Note} Service name: {s.Name}."
            : Definition.Description;
}

public sealed class VerificationException(string message) : Exception(message);

/// <summary>
/// Applies catalog tweaks one at a time: check → read → record original → write → read back → keep or roll back.
/// The change log is always written before the system is touched, so a crash can be recovered from.
/// </summary>
public sealed class TweakEngine(
    TweakCatalog catalog,
    IReadOnlyDictionary<string, ISettingProvider> providers,
    IJournalStore journal,
    IElevator? elevator = null,
    IReadOnlyDictionary<string, IActionProvider>? actions = null)
{
    public TweakCatalog Catalog => catalog;
    public IJournalStore Store => journal;

    public ISettingProvider ProviderFor(TweakDefinition t) =>
        providers.TryGetValue(t.Provider, out var p) ? p : throw new InvalidOperationException($"No setting provider for '{t.Provider}'.");

    public IReadOnlyList<ChangeRecord> Changes() => Journal.Changes(journal);

    public IReadOnlyList<ChangeRecord> Incomplete() => Changes().Where(c => c.IsIncomplete).ToList();

    public bool NeedsAdmin(TweakDefinition t, TweakTarget target) =>
        t.Kind == TweakKind.Setting ? ProviderFor(t).RequiresAdmin(t, target) : t.RequiresAdmin;

    /// <summary>Every setting and action × target, with its live state on this PC.</summary>
    public IReadOnlyList<TweakRow> Evaluate(SystemInventory inv)
    {
        var active = Changes().Where(c => c.IsActive).ToList();
        // Each read can start PowerShell, netsh or sc (about a second apiece); read serially they took ~20 s
        // before anything showed. Reads are independent, so run them side by side and keep the catalog order.
        var work = new List<(TweakDefinition Def, TweakTarget Target)>();
        foreach (var def in catalog.Applicable)
            foreach (var target in Conditions.Targets(def, inv))
                work.Add((def, target));
        var results = new TweakRow?[work.Count];
        Parallel.For(0, work.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var (def, target) = work[i];
            {
                var change = active.LastOrDefault(c => c.TweakId == def.Id && c.TargetId == target.Id);
                var (applies, reason) = Conditions.Check(def, inv, target);
                try
                {
                    if (def.Kind == TweakKind.Action)
                    {
                        var a = ActionFor(def);
                        results[i] = new(def, target, applies ? RowState.Optional : RowState.NotApplicable, a.Describe(), applies ? null : reason, null);
                        return;
                    }
                    var p = ProviderFor(def);
                    var current = p.Read(def, target);
                    var desired = p.Desired(def, target, current);
                    var state = change is not null ? RowState.Applied
                        : !applies ? RowState.NotApplicable
                        : current == desired ? RowState.AlreadyGood
                        : def.Recommend ? RowState.Recommended
                        : RowState.Optional;
                    results[i] = new(def, target, state, p.Describe(def, current), state == RowState.NotApplicable ? reason : null, change, p.Describe(def, desired));
                }
                catch (NotSupportedException ex)
                {
                    results[i] = new(def, target, RowState.NotApplicable, "not supported", ex.Message, change);
                }
                catch (Exception ex)
                {
                    results[i] = new(def, target, RowState.Unreadable, "unknown", $"Couldn't read this setting: {ex.Message}", change);
                }
            }
        });
        return results.Where(r => r is not null).Select(r => r!).ToList();
    }

    public IActionProvider ActionFor(TweakDefinition t) =>
        actions?.TryGetValue(t.Provider, out var a) == true ? a : throw new InvalidOperationException($"No action for '{t.Provider}'.");

    private TweakResult RunAction(TweakDefinition t, TweakTarget target, Action<EngineStep> report)
    {
        void Step(StepKind k, string text) => report(new EngineStep(k, text, DateTimeOffset.Now));
        var a = ActionFor(t);
        Step(StepKind.Working, $"Measuring: {t.Read}");
        var before = a.Describe();
        Step(StepKind.Done, $"Before: {before}");
        var id = Guid.NewGuid();
        var e = new JournalEvent(id, t.Id, target.Id, target.Label, t.Title, ChangeState.Pending,
            SettingValue.Of(before), SettingValue.Of("done"), DateTimeOffset.Now, null, Reversible: false);
        journal.Append(e);
        Step(StepKind.Done, "Recorded in the change log (this is a one-off job, so there's nothing to undo)");
        try
        {
            Step(StepKind.Working, t.Apply);
            var summary = a.Run(line => Step(StepKind.Working, line));
            Step(StepKind.Working, $"Checking: {t.Verify}");
            var after = a.Describe();
            journal.Append(e with { State = ChangeState.Applied, Desired = SettingValue.Of(after), At = DateTimeOffset.Now, Note = summary });
            Step(StepKind.Done, $"{summary} After: {after}");
            foreach (var s in t.SideEffects) Step(StepKind.Warning, s);
            return new(true, true, $"Done: {t.Title}");
        }
        catch (Exception ex)
        {
            journal.Append(e with { State = ChangeState.Failed, At = DateTimeOffset.Now, Note = ex.Message });
            Step(StepKind.Error, $"It didn't finish: {ex.Message}");
            return new(false, false, $"Failed: {t.Title}");
        }
    }

    /// <param name="desiredOverride">For editors (hosts file) where the user decides the new value. Same journal, verify and rollback.</param>
    public TweakResult Apply(TweakDefinition t, TweakTarget target, SystemInventory inv, Action<EngineStep> report, SettingValue? desiredOverride = null)
    {
        void Step(StepKind k, string text) => report(new EngineStep(k, text, DateTimeOffset.Now));

        if (!t.IsApplicable)
        {
            Step(StepKind.Error, "This is a guide; follow its steps yourself. The app doesn't change BIOS, overclocking or firmware settings.");
            return new(false, false, "Guide only");
        }

        Step(StepKind.Working, "Checking this tweak applies to your PC");
        var (applies, reason) = Conditions.Check(t, inv, target);
        if (!applies)
        {
            Step(StepKind.Error, reason ?? "It doesn't apply to this PC.");
            return new(false, false, "Doesn't apply");
        }
        Step(StepKind.Done, "It applies to your PC");

        if (t.Kind == TweakKind.Action) return RunAction(t, target, report);

        var p = ProviderFor(t);
        Step(StepKind.Working, $"Reading the current setting with {t.Read}");
        var original = p.Read(t, target);
        Step(StepKind.Done, $"Current value: {p.Describe(t, original)}");

        var desired = desiredOverride ?? p.Desired(t, target, original);
        if (original == desired)
        {
            Step(StepKind.Done, "It's already set the recommended way. Nothing was changed.");
            return new(true, false, "Already set");
        }

        var id = Guid.NewGuid();
        JournalEvent Event(ChangeState state, string? note = null) =>
            new(id, t.Id, target.Id, target.Label, t.Title, state, original, desired, DateTimeOffset.Now, note);

        journal.Append(Event(ChangeState.Pending));
        Step(StepKind.Done, $"Saved your original value to the change log ({p.Describe(t, original)}) before changing anything");

        try
        {
            Step(StepKind.Working, $"Changing it: {t.Apply}");
            if (p.RequiresAdmin(t, target) && elevator is { IsElevated: false })
                Step(StepKind.Warning, "This setting needs administrator rights. Windows will ask for permission for this one change.");
            Write(t, target, desired, p);
            Step(StepKind.Done, $"Wrote the new value: {p.Describe(t, desired)}");

            Step(StepKind.Working, $"Checking it took effect: {t.Verify}");
            var now = p.Read(t, target);
            if (now != desired)
                throw new VerificationException($"Windows reports {p.Describe(t, now)} instead of {p.Describe(t, desired)}.");

            journal.Append(Event(ChangeState.Applied));
            Step(StepKind.Done, $"Verified: {p.Describe(t, now)}");
            Step(StepKind.Done, "Recorded in your change log. You can undo it any time from Changes.");
            if (t.RequiresReboot) Step(StepKind.Warning, "Restart Windows for this to take full effect.");
            else if (t.Provider.StartsWith("registry.", StringComparison.Ordinal) || t.Provider == "visual.effects")
                Step(StepKind.Warning, "If nothing looks different yet, sign out and back in.");
            return new(true, true, $"Applied: {t.Title}");
        }
        catch (Exception ex)
        {
            Step(StepKind.Error, ex is VerificationException ? $"It didn't take effect. {ex.Message}" : $"Changing it failed: {ex.Message}");
            // A write Windows refused outright (Tamper Protection, a locked key) changed nothing. Writing the original
            // back would be refused the same way and report a failed restore for a PC that never moved.
            if (ex is not VerificationException && StillOriginal())
            {
                journal.Append(Event(ChangeState.RolledBack, ex.Message));
                Step(StepKind.Done, $"Nothing was changed: it still reads {p.Describe(t, original)}.");
                return new(false, false, $"Not applied: {t.Title}");
            }
            Step(StepKind.Working, $"Putting your original value back ({p.Describe(t, original)})");
            try
            {
                Write(t, target, original, p);
                var back = p.Read(t, target);
                if (back == original)
                {
                    journal.Append(Event(ChangeState.RolledBack, ex.Message));
                    Step(StepKind.Done, $"Restored and confirmed: {p.Describe(t, back)}. Your PC is as it was.");
                }
                else
                {
                    journal.Append(Event(ChangeState.Failed, ex.Message));
                    Step(StepKind.Error, $"Couldn't confirm the original is back (Windows reports {p.Describe(t, back)}). It's kept in Changes so you can try Undo again.");
                }
            }
            catch (Exception restoreEx)
            {
                journal.Append(Event(ChangeState.Failed, $"{ex.Message} / restore: {restoreEx.Message}"));
                Step(StepKind.Error, $"Restoring failed too: {restoreEx.Message}. It's kept in Changes so you can try Undo again.");
            }
            return new(false, false, $"Not applied: {t.Title}");
        }

        bool StillOriginal()
        {
            try { return p.Read(t, target) == original; }
            catch { return false; } // can't tell, so restore
        }
    }

    /// <summary>
    /// Flips a two-way switch (one with an "off" value). Uses Undo when the recorded original is already the wanted
    /// value, otherwise applies it, so the first value is always saved.
    /// </summary>
    public TweakResult Set(TweakRow row, bool on, SystemInventory inv, Action<EngineStep> report)
    {
        var t = row.Definition;
        var value = t.OffValue ?? throw new InvalidOperationException("This switch has no off value.");
        // "absent" is the catalog's way to say the Windows default is no value at all, so switching off deletes it.
        var off = value == "absent" ? SettingValue.Absent : SettingValue.Of(value);
        var wanted = on ? ProviderFor(t).Desired(t, row.Target, off) : off;
        return row.Change is { } change && change.First.Original == wanted
            ? Undo(change, report)
            : Apply(t, row.Target, inv, report, wanted);
    }

    public TweakResult Undo(ChangeRecord change, Action<EngineStep> report)
    {
        void Step(StepKind k, string text) => report(new EngineStep(k, text, DateTimeOffset.Now));

        if (!change.First.Reversible)
        {
            Step(StepKind.Done, "This was a one-off job (nothing was replaced), so there's nothing to undo.");
            return new(true, false, "Not reversible");
        }
        var t = catalog.Find(change.TweakId);
        if (t is null)
        {
            Step(StepKind.Error, $"'{change.First.Title}' isn't in this version's catalog, so it can't be undone automatically.");
            return new(false, false, "Unknown tweak");
        }
        if (!change.CanUndo)
        {
            Step(StepKind.Done, "Nothing to undo: this change isn't active.");
            return new(true, false, "Nothing to undo");
        }

        var target = new TweakTarget(change.TargetId, change.First.TargetLabel);
        var p = ProviderFor(t);
        var original = change.First.Original;

        Step(StepKind.Working, $"Reading the current setting with {t.Read}");
        var current = p.Read(t, target);
        Step(StepKind.Done, $"Current value: {p.Describe(t, current)}");

        if (current == original)
        {
            Append(change, ChangeState.Reverted, "Already at the original value.");
            Step(StepKind.Done, "It's already back to your original value. Marked as undone.");
            return new(true, false, "Already original");
        }
        if (current != change.First.Desired)
            Step(StepKind.Warning, "This setting was changed outside the app since. Restoring the value recorded before the app changed it.");

        Step(StepKind.Working, original.Exists
            ? $"Restoring your original value ({p.Describe(t, original)})"
            : "Removing the setting, because it didn't exist before the change");
        try
        {
            Write(t, target, original, p);
            var back = p.Read(t, target);
            if (back != original)
                throw new VerificationException($"Windows reports {p.Describe(t, back)} instead of {p.Describe(t, original)}.");
            Append(change, ChangeState.Reverted);
            Step(StepKind.Done, $"Verified: {p.Describe(t, back)}. Undone.");
            if (t.RequiresReboot) Step(StepKind.Warning, "Restart Windows for this to take full effect.");
            return new(true, true, $"Undone: {t.Title}");
        }
        catch (Exception ex)
        {
            Step(StepKind.Error, $"Undo didn't complete: {ex.Message} The change stays in your log so you can try again.");
            return new(false, false, $"Undo failed: {t.Title}");
        }
    }

    /// <summary>Records a one-off job done outside a provider (the Cleaner) so it shows on the Changes page.</summary>
    public void RecordOneOff(string id, string title, string before, string after, string note)
    {
        var e = new JournalEvent(Guid.NewGuid(), id, "", "", title, ChangeState.Pending,
            SettingValue.Of(before), SettingValue.Of(after), DateTimeOffset.Now, null, Reversible: false);
        journal.Append(e);
        journal.Append(e with { State = ChangeState.Applied, At = DateTimeOffset.Now, Note = note });
    }

    /// <summary>Undoes every active or unfinished change, newest first.</summary>
    public IReadOnlyList<TweakResult> UndoAll(Action<EngineStep> report) =>
        Changes().Where(c => c.CanUndo).OrderByDescending(c => c.StartedAt).Select(c =>
        {
            report(new EngineStep(StepKind.Working, $"Undoing: {c.First.Title}{(c.First.TargetLabel.Length > 0 ? $" ({c.First.TargetLabel})" : "")}", DateTimeOffset.Now));
            return Undo(c, report);
        }).ToList();

    private void Append(ChangeRecord c, ChangeState state, string? note = null) =>
        journal.Append(c.First with { State = state, At = DateTimeOffset.Now, Note = note });

    private void Write(TweakDefinition t, TweakTarget target, SettingValue value, ISettingProvider p)
    {
        if (p.RequiresAdmin(t, target) && elevator is { IsElevated: false }) elevator.WriteElevated(t, target, value);
        else p.Write(t, target, value);
    }
}
