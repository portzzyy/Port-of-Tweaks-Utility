using System.Text.Json;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;

namespace Tweaker.Tests;

public class TwoWaySwitchTests
{
    [Fact]
    public void Ecn_is_one_switch_with_both_values()
    {
        var all = TweakCatalog.LoadEmbedded().Tweaks.Where(t => t.ArgString("param") == "ecn").ToList();
        var ecn = Assert.Single(all);
        Assert.Equal("enabled", ecn.ArgString("value"));
        Assert.Equal("disabled", ecn.OffValue);
    }

    [Theory]
    [InlineData("update.automatic-updates-off")]
    [InlineData("update.exclude-drivers")]
    [InlineData("update.no-auto-reboot")]
    [InlineData("security.realtime-protection-off")]
    [InlineData("security.cloud-protection-off")]
    [InlineData("security.smartscreen-off")]
    [InlineData("security.uac-never-notify")]
    public void Update_and_security_switches_go_back_without_an_earlier_change(string id) =>
        Assert.NotNull(TweakCatalog.LoadEmbedded().Tweaks.Single(t => t.Id == id).OffValue);

    [Fact]
    public void Off_value_absent_deletes_the_setting()
    {
        var def = new TweakDefinition
        {
            Id = "test.absent", Title = "Absent", Provider = "fake", AppliesWhen = ["always"],
            Args = JsonDocument.Parse("""{"off":"absent"}""").RootElement,
        };
        var p = new FakeProvider { Stored = SettingValue.Of("0") };
        var engine = new TweakEngine(new TweakCatalog { Version = 1, Tweaks = [def] },
            new Dictionary<string, ISettingProvider> { ["fake"] = p }, new MemoryJournalStore());
        var row = new TweakRow(def, TweakTarget.System, RowState.AlreadyGood, "", null, null);

        Assert.True(engine.Set(row, false, new SystemInventory(), _ => { }).Success);
        Assert.Equal(SettingValue.Absent, p.Stored);
    }

    [Theory]
    [InlineData("1")] // starts off
    [InlineData("0")] // already on before the app touched it
    public void Switch_goes_both_ways_and_ends_where_it_started(string start)
    {
        var def = new TweakDefinition
        {
            Id = "test.two-way", Title = "Two way", Provider = "fake", AppliesWhen = ["always"],
            Args = JsonDocument.Parse("""{"off":"1"}""").RootElement,
        };
        var p = new FakeProvider { Stored = SettingValue.Of(start) };
        var engine = new TweakEngine(new TweakCatalog { Version = 1, Tweaks = [def] },
            new Dictionary<string, ISettingProvider> { ["fake"] = p }, new MemoryJournalStore());
        var inv = new SystemInventory();
        var on = start == "0";

        foreach (var want in new[] { !on, on })
        {
            var change = engine.Changes().LastOrDefault(c => c.IsActive);
            var row = new TweakRow(def, TweakTarget.System, RowState.Optional, "", null, change);
            Assert.True(engine.Set(row, want, inv, _ => { }).Success);
            Assert.Equal(SettingValue.Of(want ? "0" : "1"), p.Stored);
        }
        Assert.DoesNotContain(engine.Changes(), c => c.IsActive);
    }
}

public class ListRowNameTests
{
    [Fact]
    public void Each_service_row_is_named_and_described_as_that_service()
    {
        var def = TweakCatalog.LoadEmbedded().Tweaks.First(t => t.Target == "service");
        var rows = ServiceList.For(def)
            .Select(s => new TweakRow(def, new TweakTarget(s.Name, s.Label), RowState.Optional, "", null, null)).ToList();

        Assert.Equal(rows.Count, rows.Select(r => r.ItemTitle).Distinct().Count());
        Assert.All(rows, r => Assert.Contains($"Service name: {r.Target.Id}.", r.ItemDescription));
    }
}

public class TcpSwitchValueTests
{
    [Fact]
    public void Every_tcp_switch_uses_values_the_provider_accepts()
    {
        var allowed = (Dictionary<string, string[]>)typeof(Tweaker.Apply.TcpGlobalProvider)
            .GetField("Allowed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        foreach (var t in TweakCatalog.LoadEmbedded().Tweaks.Where(t => t.Provider == "tcp.global"))
        {
            var accepted = allowed[t.ArgString("param")!];
            Assert.Contains(t.ArgString("value"), accepted);
            if (t.OffValue is { } off) Assert.Contains(off, accepted);
        }
    }
}
