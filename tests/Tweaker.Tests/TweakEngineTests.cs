using System.Text.Json;
using Tweaker.Apply;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;

namespace Tweaker.Tests;

/// <summary>An in-memory setting that can be told to ignore writes or throw, to test verify and rollback.</summary>
internal sealed class FakeProvider : ISettingProvider
{
    public SettingValue Stored = SettingValue.Of("1");
    public SettingValue Wanted = SettingValue.Of("0");
    public bool IgnoreWrites;
    public bool ThrowOnNextWrite;
    public bool ChangeBeforeThrowing;
    public List<SettingValue> Writes { get; } = [];

    public string Kind => "fake";
    public SettingValue Read(TweakDefinition t, TweakTarget target) => Stored;
    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => Wanted;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        Writes.Add(value);
        if (ThrowOnNextWrite) { ThrowOnNextWrite = false; if (ChangeBeforeThrowing) Stored = value; throw new IOException("disk on fire"); }
        if (!IgnoreWrites) Stored = value;
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.ToString();
}

internal sealed class FakeAction : IActionProvider
{
    public int Runs;
    public string Kind => "fakeaction";
    public string Describe() => Runs == 0 ? "100 MB" : "0 MB";
    public string Run(Action<string> progress) { Runs++; progress("working"); return "Deleted 3 files."; }
}

public class TweakEngineTests
{
    private static TweakDefinition Def(string id = "test.fake", TweakKind kind = TweakKind.Setting, List<string>? applies = null,
        List<string>? blocked = null, string provider = "fake") => new()
    {
        Id = id, Title = "Fake " + id, Description = "d", Provider = provider, Read = "r", Apply = "a", Verify = "v", Revert = "u",
        Test = "t", Source = "unit test", Kind = kind, AppliesWhen = applies ?? ["always"], BlockedWhen = blocked ?? [],
        Args = JsonDocument.Parse("{}").RootElement,
    };

    private static (TweakEngine Engine, FakeProvider Provider, MemoryJournalStore Journal, List<EngineStep> Steps, TweakDefinition Def)
        Setup(TweakDefinition? def = null)
    {
        def ??= Def();
        var p = new FakeProvider();
        var j = new MemoryJournalStore();
        var engine = new TweakEngine(new TweakCatalog { Version = 1, Tweaks = [def] },
            new Dictionary<string, ISettingProvider> { ["fake"] = p }, j);
        return (engine, p, j, [], def);
    }

    private static readonly SystemInventory Inv = new();

    [Fact]
    public void Apply_records_original_before_writing_then_verifies()
    {
        var (engine, p, j, steps, def) = Setup();
        var result = engine.Apply(def, TweakTarget.System, Inv, steps.Add);

        Assert.True(result.Success);
        Assert.Equal(SettingValue.Of("0"), p.Stored);
        var events = j.ReadAll();
        Assert.Equal([ChangeState.Pending, ChangeState.Applied], events.Select(e => e.State));
        Assert.Equal(SettingValue.Of("1"), events[0].Original);
        Assert.Contains(steps, s => s.Text.StartsWith("Saved your original value"));
        Assert.Contains(steps, s => s.Text.StartsWith("Verified"));
        Assert.DoesNotContain(steps, s => s.Kind == StepKind.Error);
    }

    [Fact]
    public void Undo_restores_the_recorded_value()
    {
        var (engine, p, _, steps, def) = Setup();
        engine.Apply(def, TweakTarget.System, Inv, steps.Add);
        var change = engine.Changes().Single();

        Assert.True(engine.Undo(change, steps.Add).Success);
        Assert.Equal(SettingValue.Of("1"), p.Stored);
        Assert.Equal(ChangeState.Reverted, engine.Changes().Single().State);
    }

    [Fact]
    public void Undo_deletes_a_value_that_did_not_exist_before()
    {
        var (engine, p, _, steps, def) = Setup();
        p.Stored = SettingValue.Absent;
        engine.Apply(def, TweakTarget.System, Inv, steps.Add);
        Assert.Equal(SettingValue.Of("0"), p.Stored);

        engine.Undo(engine.Changes().Single(), steps.Add);
        Assert.Equal(SettingValue.Absent, p.Stored);
        Assert.Equal(SettingValue.Absent, p.Writes.Last());
        Assert.Contains(steps, s => s.Text.Contains("didn't exist before"));
    }

    [Fact]
    public void Failed_verification_rolls_back_automatically()
    {
        var (engine, p, _, steps, def) = Setup();
        p.IgnoreWrites = true; // Windows "accepts" the write but nothing changes

        var result = engine.Apply(def, TweakTarget.System, Inv, steps.Add);

        Assert.False(result.Success);
        Assert.Equal(SettingValue.Of("1"), p.Stored);
        Assert.Equal(ChangeState.RolledBack, engine.Changes().Single().State);
        Assert.Contains(steps, s => s.Kind == StepKind.Error && s.Text.Contains("didn't take effect"));
        Assert.Contains(steps, s => s.Text.StartsWith("Restored and confirmed"));
    }

    [Fact]
    public void Write_exception_rolls_back_and_is_logged()
    {
        var (engine, p, _, steps, def) = Setup();
        p.ThrowOnNextWrite = true;

        var result = engine.Apply(def, TweakTarget.System, Inv, steps.Add);

        Assert.False(result.Success);
        Assert.Equal(SettingValue.Of("1"), p.Stored);
        Assert.Equal(ChangeState.RolledBack, engine.Changes().Single().State);
        Assert.Contains(steps, s => s.Text.Contains("disk on fire"));
    }

    [Fact]
    public void Refused_write_that_changed_nothing_is_not_written_back()
    {
        var (engine, p, _, steps, def) = Setup();
        p.ThrowOnNextWrite = true;

        engine.Apply(def, TweakTarget.System, Inv, steps.Add);

        Assert.Single(p.Writes);
        Assert.Contains(steps, s => s.Text.StartsWith("Nothing was changed"));
    }

    [Fact]
    public void Write_that_fails_halfway_still_restores_the_original()
    {
        var (engine, p, _, steps, def) = Setup();
        p.ThrowOnNextWrite = p.ChangeBeforeThrowing = true;

        var result = engine.Apply(def, TweakTarget.System, Inv, steps.Add);

        Assert.False(result.Success);
        Assert.Equal(SettingValue.Of("1"), p.Stored);
        Assert.Equal(2, p.Writes.Count);
        Assert.Equal(ChangeState.RolledBack, engine.Changes().Single().State);
    }

    [Fact]
    public void Already_set_changes_nothing_and_writes_no_log()
    {
        var (engine, p, j, steps, def) = Setup();
        p.Stored = SettingValue.Of("0");
        var result = engine.Apply(def, TweakTarget.System, Inv, steps.Add);
        Assert.True(result.Success);
        Assert.False(result.Changed);
        Assert.Empty(p.Writes);
        Assert.Empty(j.ReadAll());
    }

    [Fact]
    public void Guides_are_never_applied_or_listed_as_switches()
    {
        var guide = Def(kind: TweakKind.Guide);
        guide = new TweakDefinition { Id = guide.Id, Kind = TweakKind.Guide, Title = "g", Description = "d", Source = "s", Steps = ["x"], AppliesWhen = ["always"] };
        var (engine, p, _, steps, _) = Setup(guide);
        Assert.False(engine.Apply(guide, TweakTarget.System, Inv, steps.Add).Success);
        Assert.Empty(p.Writes);
        Assert.Empty(engine.Evaluate(Inv));
    }

    [Fact]
    public void Optional_tweaks_are_offered_but_not_recommended()
    {
        var opt = new TweakDefinition
        {
            Id = "opt", Title = "o", Description = "d", Provider = "fake", Read = "r", Apply = "a", Verify = "v", Revert = "u",
            Test = "t", Source = "s", Recommend = false, AppliesWhen = ["always"], Args = JsonDocument.Parse("{}").RootElement,
        };
        var (engine, _, _, steps, _) = Setup(opt);
        Assert.Equal(RowState.Optional, Assert.Single(engine.Evaluate(Inv)).State);
        Assert.True(engine.Apply(opt, TweakTarget.System, Inv, steps.Add).Success);
        Assert.Equal(RowState.Applied, Assert.Single(engine.Evaluate(Inv)).State);
    }

    [Fact]
    public void Actions_are_logged_but_not_undoable()
    {
        var act = new TweakDefinition
        {
            Id = "act", Kind = TweakKind.Action, Title = "a", Description = "d", Provider = "fakeaction", Read = "r", Apply = "a",
            Verify = "v", Revert = "u", Test = "t", Source = "s", Recommend = false, AppliesWhen = ["always"],
        };
        var action = new FakeAction();
        var j = new MemoryJournalStore();
        var engine = new TweakEngine(new TweakCatalog { Tweaks = [act] }, new Dictionary<string, ISettingProvider>(), j,
            actions: new Dictionary<string, IActionProvider> { ["fakeaction"] = action });
        var steps = new List<EngineStep>();

        Assert.Equal(RowState.Optional, Assert.Single(engine.Evaluate(Inv)).State);
        Assert.True(engine.Apply(act, TweakTarget.System, Inv, steps.Add).Success);
        Assert.Equal(1, action.Runs);
        var change = Assert.Single(engine.Changes());
        Assert.Equal(ChangeState.Applied, change.State);
        Assert.False(change.CanUndo);
        Assert.False(change.IsIncomplete);
        Assert.Empty(engine.UndoAll(steps.Add));
    }

    [Fact]
    public void Per_target_admin_is_used()
    {
        var (engine, _, _, _, def) = Setup();
        Assert.False(engine.NeedsAdmin(def, TweakTarget.System));
        var startup = new StartupApprovedProvider();
        var sdef = new TweakDefinition { Id = "s", Provider = "startup.approved" };
        Assert.True(startup.RequiresAdmin(sdef, new TweakTarget("HKLM|Run|App", "App")));
        Assert.False(startup.RequiresAdmin(sdef, new TweakTarget("HKCU|Run|App", "App")));
    }

    [Fact]
    public void Blocked_condition_prevents_apply()
    {
        var laptop = new SystemInventory { Chassis = new ChassisInfo(ChassisKind.Laptop, [10], true, "test") };
        var (engine, p, _, steps, def) = Setup(Def(blocked: ["chassis.laptop"]));
        Assert.False(engine.Apply(def, TweakTarget.System, laptop, steps.Add).Success);
        Assert.Empty(p.Writes);
        Assert.Contains(steps, s => s.Text.Contains("laptop"));
    }

    [Fact]
    public void Interrupted_change_is_detected_and_can_be_undone()
    {
        var (engine, p, j, steps, def) = Setup();
        // Simulate a crash: original recorded and value written, but no "Applied" event.
        j.Append(new JournalEvent(Guid.NewGuid(), def.Id, "", "", def.Title, ChangeState.Pending,
            SettingValue.Of("1"), SettingValue.Of("0"), DateTimeOffset.Now));
        p.Stored = SettingValue.Of("0");

        var incomplete = Assert.Single(engine.Incomplete());
        Assert.True(engine.Undo(incomplete, steps.Add).Success);
        Assert.Equal(SettingValue.Of("1"), p.Stored);
        Assert.Empty(engine.Incomplete());
    }

    [Fact]
    public void Undo_all_goes_newest_first_and_restores_everything()
    {
        var a = Def("test.a", provider: "pa");
        var b = Def("test.b", provider: "pb");
        var pa = new FakeProvider();
        var pb = new FakeProvider();
        var j = new MemoryJournalStore();
        var steps = new List<EngineStep>();
        var engine = new TweakEngine(new TweakCatalog { Tweaks = [a, b] },
            new Dictionary<string, ISettingProvider> { ["pa"] = pa, ["pb"] = pb }, j);

        engine.Apply(a, TweakTarget.System, Inv, steps.Add);
        engine.Apply(b, TweakTarget.System, Inv, steps.Add);
        var results = engine.UndoAll(steps.Add);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.Success));
        Assert.Equal(SettingValue.Of("1"), pa.Stored);
        Assert.Equal(SettingValue.Of("1"), pb.Stored);
        var undoOrder = steps.Where(s => s.Text.StartsWith("Undoing:")).Select(s => s.Text).ToList();
        Assert.Equal(["Undoing: Fake test.b", "Undoing: Fake test.a"], undoOrder);
        Assert.Empty(engine.UndoAll(steps.Add));
    }

    [Fact]
    public void Evaluate_reports_applied_recommended_and_already_good()
    {
        var (engine, p, _, steps, def) = Setup();
        Assert.Equal(RowState.Recommended, Assert.Single(engine.Evaluate(Inv)).State);
        engine.Apply(def, TweakTarget.System, Inv, steps.Add);
        Assert.Equal(RowState.Applied, Assert.Single(engine.Evaluate(Inv)).State);
        engine.Undo(engine.Changes().Single(), steps.Add);
        p.Stored = SettingValue.Of("0");
        Assert.Equal(RowState.AlreadyGood, Assert.Single(engine.Evaluate(Inv)).State);
    }

    [Fact]
    public void File_journal_survives_a_restart_and_skips_a_torn_line()
    {
        var path = Path.Combine(Path.GetTempPath(), $"potu-journal-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new FileJournalStore(path);
            var e = new JournalEvent(Guid.NewGuid(), "x", "", "", "X", ChangeState.Pending, SettingValue.Absent, SettingValue.Of("2"), DateTimeOffset.Now);
            store.Append(e);
            File.AppendAllText(path, "{\"changeId\":\"broken"); // crash mid-write

            var reopened = new FileJournalStore(path).ReadAll();
            var back = Assert.Single(reopened);
            Assert.Equal(ChangeState.Pending, back.State);
            Assert.False(back.Original.Exists); // "didn't exist" survives the round trip
            Assert.Equal("2", back.Desired.Value);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
