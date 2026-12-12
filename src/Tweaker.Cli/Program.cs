using System.Text;
using Tweaker.Core.Health;
using Tweaker.Core.Reporting;
using Tweaker.Probes;

namespace Tweaker.Cli;

internal static class Program
{
    private const string Usage = """
        potu â€” Port of Tweaks Util, command-line edition. Scans change nothing; tweaks are recorded and undoable.
        For the windowed app, run PortOfTweaksUtil.exe instead.

        Running potu.exe with no arguments creates an HTML report in
        the Data\reports folder next to the program and opens it in your browser.

        Usage:
          potu inventory [--out FILE] [--psu TEXT]
              Full inventory as JSON.
          potu health [--json] [--out FILE]
              Health findings only (text, or JSON with --json).
          potu report [--format md|html|json] [--out FILE] [--psu TEXT]
              Inventory + findings as Markdown (default), HTML or JSON.

        Tweaks (each change: original saved â†’ applied â†’ read back â†’ kept, or restored automatically):
          potu tweaks                 List tweaks and their state on this PC.
          potu apply ID [--target T]  Apply one tweak (T = display device, e.g. \.\DISPLAY1).
          potu changes                Show the change log.
          potu undo ID|all            Undo one change (ID from 'potu changes') or every active one.
          Tweaks marked ADMIN need an Administrator terminal; the CLI never elevates itself.

        Options:
          --out FILE   Write to FILE instead of the console.
          --psu TEXT   Your PSU model and wattage (it can't be detected), e.g. "Corsair RM850x 850W".

        Exit codes: 0 ok, 1 usage error, 3 stability gate active (fix stability before tuning).
        Log: %LOCALAPPDATA%\Port of Tweaks Util\logs\
        """;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0) return Interactive.Run();
        if (args[0] is "-h" or "--help" or "help" or "/?")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var command = args[0].ToLowerInvariant();
        if (command is "tweaks" or "apply" or "changes" or "undo") return TweakCommands.Run(command, args.Skip(1).ToArray());
        var opts = ParseOptions(args.Skip(1).ToArray(), out var error);
        if (error is not null || command is not ("inventory" or "health" or "report"))
        {
            Console.Error.WriteLine(error ?? $"Unknown command '{args[0]}'.");
            Console.Error.WriteLine(Usage);
            return 1;
        }

        using var log = new FileLog();
        log.Write($"START {command} {string.Join(' ', args.Skip(1))}");

        var inv = InventoryCollector.Collect(log.Write, opts.GetValueOrDefault("psu"));
        var health = HealthEngine.Evaluate(inv);

        var format = opts.GetValueOrDefault("format") ?? (opts.ContainsKey("json") ? "json" : command == "inventory" ? "json" : "md");
        if (format is not ("md" or "json" or "html") || (format == "html" && command != "report"))
        {
            Console.Error.WriteLine($"Unknown format '{format}' for '{command}'. Use md or json (html is for 'report').");
            return 1;
        }

        string output = command switch
        {
            "inventory" => Json.Serialize(inv),
            "health" when format == "json" => Json.Serialize(new { stabilityGate = health.StabilityGate, findings = health.Ordered }),
            "health" => HealthText(health),
            _ when format == "json" => Json.Report(inv, health),
            _ when format == "html" => HtmlReport.Render(inv, health, ChangeLog()),
            _ => MarkdownReport.Render(inv, health, ChangeLog()),
        };

        if (opts.GetValueOrDefault("out") is { } path)
        {
            var full = Path.GetFullPath(path);
            File.WriteAllText(full, output, new UTF8Encoding(false));
            log.Write($"WROTE {full}");
            Console.Error.WriteLine($"Wrote {full}");
        }
        else
        {
            Console.WriteLine(output);
        }

        if (health.StabilityGate)
            Console.Error.WriteLine("Fix stability before tuning: crashes, hardware errors or a failing drive were found. See the report.");
        Console.Error.WriteLine($"Log: {log.Path}");
        log.Write($"END stabilityGate={health.StabilityGate} findings={health.Findings.Count}");
        return health.StabilityGate ? 3 : 0;
    }

    private static IReadOnlyList<Tweaker.Core.Tweaks.ChangeRecord> ChangeLog()
    {
        try { return Tweaker.Core.Tweaks.Journal.Changes(new Tweaker.Apply.FileJournalStore()); }
        catch { return []; }
    }

    private static string HealthText(Core.Model.HealthReport health)
    {
        var sb = new StringBuilder();
        if (health.StabilityGate)
            sb.AppendLine("*** Fix stability before tuning. Return any overclock/undervolt/XMP to stock and address STOP/CRITICAL items first. ***\n");
        if (health.Findings.Count == 0) sb.AppendLine("No findings.");
        foreach (var f in health.Ordered)
        {
            sb.AppendLine($"[{f.Severity.ToString().ToUpperInvariant()}] {f.Title}");
            sb.AppendLine("  " + f.Detail.ReplaceLineEndings("\n  "));
            if (f.Action is not null) sb.AppendLine("  -> " + f.Action.ReplaceLineEndings("\n     "));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static Dictionary<string, string?> ParseOptions(string[] a, out string? error)
    {
        error = null;
        var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--json":
                    d["json"] = null;
                    break;
                case "--out" or "--psu" or "--format":
                    if (i + 1 >= a.Length) { error = $"{a[i]} needs a value."; return d; }
                    d[a[i][2..]] = a[++i];
                    break;
                default:
                    error = $"Unknown option '{a[i]}'.";
                    return d;
            }
        }
        return d;
    }
}
