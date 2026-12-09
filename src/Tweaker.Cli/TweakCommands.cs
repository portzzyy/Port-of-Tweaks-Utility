using Tweaker.Apply;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Cli;

/// <summary>potu tweaks / apply / changes / undo. Every step is printed as it happens and written to the log.</summary>
internal static class TweakCommands
{
    public static int Run(string command, string[] args)
    {
        using var log = new FileLog();
        log.Write($"START {command} {string.Join(' ', args)}");
        // No elevator: the CLI never raises its own privileges. Admin tweaks need an Administrator terminal.
        var engine = new TweakEngine(TweakCatalog.LoadEmbedded(), ProviderRegistry.Create(), new FileJournalStore(),
            elevator: null, actions: ProviderRegistry.CreateActions());

        void Print(EngineStep s)
        {
            log.Write($"  {s.Kind}: {s.Text}");
            var (mark, color) = s.Kind switch
            {
                StepKind.Done => ("✓", ConsoleColor.Green),
                StepKind.Warning => ("!", ConsoleColor.Yellow),
                StepKind.Error => ("✗", ConsoleColor.Red),
                _ => ("…", ConsoleColor.Cyan),
            };
            Console.ForegroundColor = color;
            Console.Write($"  {mark} ");
            Console.ResetColor();
            Console.WriteLine(s.Text);
        }

        switch (command)
        {
            case "tweaks":
            {
                var inv = InventoryCollector.Collect(log.Write);
                foreach (var row in engine.Evaluate(inv))
                {
                    var target = row.Target.Id.Length > 0 ? $" [--target {row.Target.Id}]" : "";
                    Console.WriteLine($"{row.State,-14} {row.Definition.Id}{target}");
                    Console.WriteLine($"               {row.Definition.Title}");
                    Console.WriteLine($"               Now: {row.Current}{(row.Reason is null ? "" : $" · {row.Reason}")}");
                }
                Console.WriteLine();
                Console.WriteLine("Why some popular tweaks aren't here: see the Myths page in PortOfTweaksUtil.exe.");
                return 0;
            }

            case "apply":
            {
                if (args.Length == 0) { Console.Error.WriteLine("Usage: potu apply ID [--target DEVICE]"); return 1; }
                var def = engine.Catalog.Find(args[0]);
                if (def is null) { Console.Error.WriteLine($"Unknown tweak '{args[0]}'. Run 'potu tweaks' for the list."); return 1; }
                var targetId = args.Length >= 3 && args[1] == "--target" ? args[2] : "";
                if (def.Target != "none" && targetId.Length == 0)
                {
                    Console.Error.WriteLine("This tweak needs a target: add --target with a value from 'potu tweaks'.");
                    return 1;
                }
                if (engine.NeedsAdmin(def, new TweakTarget(targetId, "")) && !ProcessElevator.IsProcessElevated())
                {
                    Console.Error.WriteLine("This tweak needs administrator rights. Run potu from an Administrator terminal.");
                    return 1;
                }
                var inv = InventoryCollector.Collect(log.Write);
                var label = Conditions.Targets(def, inv).FirstOrDefault(t => t.Id == targetId)?.Label ?? targetId;
                Console.WriteLine($"Applying: {def.Title}");
                var result = engine.Apply(def, new TweakTarget(targetId, label), inv, Print);
                return result.Success ? 0 : 2;
            }

            case "changes":
            {
                var changes = engine.Changes();
                if (changes.Count == 0) { Console.WriteLine("No changes yet."); return 0; }
                foreach (var c in changes.OrderByDescending(c => c.StartedAt))
                {
                    Console.WriteLine($"{c.Id.ToString()[..8]}  {c.State,-10} {c.StartedAt.LocalDateTime:yyyy-MM-dd HH:mm}  {c.First.Title}" +
                                      (c.First.TargetLabel.Length > 0 ? $" ({c.First.TargetLabel})" : ""));
                    Console.WriteLine($"          before: {c.First.Original}   changed to: {c.First.Desired}");
                }
                Console.WriteLine("\nUndo one with 'potu undo <first 8 characters>', or everything with 'potu undo all'.");
                return 0;
            }

            case "undo":
            {
                if (args.Length == 0) { Console.Error.WriteLine("Usage: potu undo ID|all"); return 1; }
                if (args[0] == "all")
                {
                    var results = engine.UndoAll(Print);
                    if (results.Count == 0) Console.WriteLine("Nothing to undo.");
                    return results.All(r => r.Success) ? 0 : 2;
                }
                var matches = engine.Changes().Where(c => c.Id.ToString().StartsWith(args[0], StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 1)
                {
                    Console.Error.WriteLine(matches.Count == 0 ? $"No change starts with '{args[0]}'." : "That matches more than one change; use more characters.");
                    return 1;
                }
                Console.WriteLine($"Undoing: {matches[0].First.Title}");
                return engine.Undo(matches[0], Print).Success ? 0 : 2;
            }
        }
        return 1;
    }
}
