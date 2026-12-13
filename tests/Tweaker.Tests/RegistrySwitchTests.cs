using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Tweaker.Apply;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;

namespace Tweaker.Tests;

/// <summary>
/// Turns every registry-backed catalog switch on and off again with the real providers, but with every hive/key
/// moved under a throwaway HKCU key, so no Windows setting is touched. Proves write, read-back and undo; it cannot
/// show that Windows does anything with a value.
/// </summary>
public class RegistrySwitchTests
{
    private const string Sandbox = @"Software\PortOfTweaksUtil.Tests";
    private static readonly string[] Providers = ["registry.dword", "registry.string", "registry.multi", "registry.kvstring", "registry.reset"];

    private static void Redirect(JsonNode? node, string prefix)
    {
        if (node is JsonArray a) { foreach (var x in a) Redirect(x, prefix); return; }
        if (node is not JsonObject o) return;
        foreach (var p in o.ToList()) Redirect(p.Value, prefix);
        if (o["hive"] is not JsonValue hive) return;
        var key = o["key"]?.GetValue<string>() ?? "";
        o["key"] = $@"{prefix}\{hive.GetValue<string>()}\{key}".TrimEnd('\\');
        o["hive"] = "HKCU";
    }

    private static TweakDefinition Sandboxed(TweakDefinition t, string prefix)
    {
        var args = JsonNode.Parse(t.Args.GetRawText())!;
        Redirect(args, prefix);
        return new TweakDefinition
        {
            Id = t.Id, Title = t.Title, Provider = t.Provider, Target = t.Target, AppliesWhen = ["always"],
            Args = JsonDocument.Parse(args.ToJsonString()).RootElement.Clone(),
        };
    }

    /// <summary>Puts an "other" value in place so a switch whose wanted state is "nothing there" still has work to do.</summary>
    private static void Seed(TweakDefinition t, TweakTarget target)
    {
        if (t.Provider == "registry.multi")
        {
            var key = t.ArgString("key")!.Replace("{gpu}", target.Id);
            foreach (var v in t.Args.GetProperty("values").EnumerateObject())
            {
                var full = key + "\\" + v.Name;
                using var k = Registry.CurrentUser.CreateSubKey(full[..full.LastIndexOf('\\')]);
                var name = full[(full.LastIndexOf('\\') + 1)..];
                if (v.Value.ValueKind == JsonValueKind.String && v.Value.GetString() != "{threads}") k.SetValue(name, "before", RegistryValueKind.String);
                else k.SetValue(name, 7777, RegistryValueKind.DWord);
            }
        }
        else if (t.Provider == "registry.reset")
        {
            var v = RegistryValueList.Find(t, target.Id)!;
            using var k = Registry.CurrentUser.CreateSubKey(v.Key);
            k.SetValue(v.Name, 7777, RegistryValueKind.DWord);
        }
        else
        {
            using var k = Registry.CurrentUser.CreateSubKey(t.ArgString("key")!);
            var name = t.ArgString("name")!;
            if (t.Provider == "registry.dword") k.SetValue(name, 7777, RegistryValueKind.DWord);
            else if (t.Provider == "registry.string") k.SetValue(name, (t.ArgInt("clear_bit") ?? 7777).ToString(), RegistryValueKind.String);
            else k.SetValue(name, "Other=1;", RegistryValueKind.String);
        }
    }

    private static IEnumerable<TweakTarget> Targets(TweakDefinition t)
    {
        if (t.Provider == "registry.reset")
            return RegistryValueList.For(t).Select(v => new TweakTarget(v.Id, v.Label));
        if (t.ArgString("key")?.Contains("{gpu}") == true) return [new TweakTarget("0000", "Test GPU")];
        return [TweakTarget.System];
    }

    [Fact]
    public void Every_registry_switch_applies_verifies_and_undoes()
    {
        var run = $@"{Sandbox}\{Guid.NewGuid():N}";
        var real = ProviderRegistry.Create();
        var failures = new List<string>();
        var checkedCount = 0;
        try
        {
            var number = 0;
            foreach (var def in TweakCatalog.LoadEmbedded().Applicable.Where(t => Providers.Contains(t.Provider)))
            {
                // Once from a clean machine, once over somebody's existing value.
                foreach (var seeded in new[] { false, true })
                {
                    var t = Sandboxed(def, $@"{run}\{number++}");
                    foreach (var target in Targets(t))
                    {
                        var p = real[t.Provider];
                        if (t.ArgString("key")?.Contains("{gpu}") == true)
                            Registry.CurrentUser.CreateSubKey(t.ArgString("key")!.Replace("{gpu}", target.Id)).Dispose();
                        if (seeded) Seed(t, target);
                        var original = p.Read(t, target);
                        if (original == p.Desired(t, target, original))
                        {
                            if (!seeded) continue; // already the wanted state on a clean machine; the seeded pass covers it
                            failures.Add($"{t.Id} [{target.Id}]: nothing to change even over another value");
                            continue;
                        }

                        var engine = new TweakEngine(new TweakCatalog { Version = 1, Tweaks = [t] }, real, new MemoryJournalStore());
                        var log = new List<EngineStep>();
                        var applied = engine.Apply(t, target, new SystemInventory(), log.Add);
                        var after = p.Read(t, target);
                        if (!applied.Success || !applied.Changed || after == original)
                        {
                            failures.Add($"{t.Id} [{target.Id}] apply: {log.LastOrDefault(s => s.Kind == StepKind.Error)?.Text ?? applied.Summary}");
                            continue;
                        }
                        var undone = engine.Undo(engine.Changes().Single(), log.Add);
                        if (!undone.Success || p.Read(t, target) != original)
                            failures.Add($"{t.Id} [{target.Id}] undo: {log.LastOrDefault(s => s.Kind == StepKind.Error)?.Text ?? undone.Summary}");
                        checkedCount++;
                    }
                }
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(run, throwOnMissingSubKey: false);
            var emptied = false;
            using (var parent = Registry.CurrentUser.OpenSubKey(Sandbox))
                emptied = parent is { SubKeyCount: 0 };
            if (emptied) Registry.CurrentUser.DeleteSubKey(Sandbox, throwOnMissingSubKey: false);
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.True(checkedCount > 100, $"Only {checkedCount} switch runs were checked.");
    }
}
