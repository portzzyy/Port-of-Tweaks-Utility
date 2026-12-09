using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tweaker.Core;
using Tweaker.Core.Health;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;

namespace Tweaker.Core.Reporting;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static string Report(SystemInventory inv, HealthReport health) => Serialize(new
    {
        schema = "tweaker.report/1",
        stabilityGate = health.StabilityGate,
        findings = health.Ordered,
        inventory = inv,
    });
}

public static class MarkdownReport
{
    private const string Unknown = "unknown";

    public static string Render(SystemInventory inv, HealthReport health, IReadOnlyList<ChangeRecord>? changes = null)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.AppendLine("# System health report");
        sb.AppendLine();
        sb.AppendLine(ci, $"Generated {inv.CollectedAt:yyyy-MM-dd HH:mm zzz} by {Product.Name} {inv.ToolVersion}. Read-only: nothing on this PC was changed.");
        sb.AppendLine();

        if (health.StabilityGate)
        {
            sb.AppendLine("> **Fix stability before tuning.**");
            sb.AppendLine("> This PC has crashes, hardware errors or a failing drive. Tuning an unstable system hides the cause and can make it worse.");
            sb.AppendLine("> Return any overclock, undervolt or XMP/EXPO profile to stock, deal with the items marked STOP/CRITICAL below, then run this report again.");
            sb.AppendLine();
        }

        var ordered = health.Ordered.ToList();
        var top = ordered.Where(f => f.Severity <= Severity.Warning && f.Action is not null).Take(3).ToList();
        sb.AppendLine("## Top actions");
        sb.AppendLine();
        if (top.Count == 0) sb.AppendLine("Nothing urgent found. That's a good result: no changes are recommended from this check alone.");
        for (var i = 0; i < top.Count; i++)
            sb.AppendLine(ci, $"{i + 1}. **{top[i].Title}** — {FirstLine(top[i].Action!)}");
        sb.AppendLine();

        sb.AppendLine("## Findings");
        sb.AppendLine();
        if (ordered.Count == 0) sb.AppendLine("No findings.");
        foreach (var f in ordered)
        {
            sb.AppendLine(ci, $"### [{f.Severity.ToString().ToUpperInvariant()}] {f.Title}");
            sb.AppendLine();
            sb.AppendLine(f.Detail);
            if (f.Action is not null) { sb.AppendLine(); sb.AppendLine("**What to do:** " + f.Action); }
            if (f.Links is { Count: > 0 }) { sb.AppendLine(); foreach (var l in f.Links) sb.AppendLine("- " + l); }
            sb.AppendLine();
        }

        sb.AppendLine("## Inventory");
        sb.AppendLine();
        Table(sb, ["Item", "Value"], InventoryRows(inv));

        if (inv.Memory is { Modules.Count: > 0 } mem)
        {
            sb.AppendLine("### Memory modules");
            sb.AppendLine();
            Table(sb, ["Slot", "Size", "Part number", "Type", "SPD speed", "Configured"],
                mem.Modules.Select(m => new[]
                {
                    m.SlotName, Gb(m.CapacityBytes), m.PartNumber ?? Unknown, m.Generation ?? Unknown,
                    Mts(m.SpdSpeedMTs), Mts(m.ConfiguredSpeedMTs),
                }));
            sb.AppendLine("SPD speed is the module's base (JEDEC) rating as reported by firmware; XMP/EXPO ratings are usually higher and aren't exposed to Windows.");
            sb.AppendLine();
        }

        if (inv.Displays.Count > 0)
        {
            sb.AppendLine("### Displays");
            sb.AppendLine();
            Table(sb, ["Display", "Resolution", "Current", "Max at this resolution", "VRR"],
                inv.Displays.Select(d => new[]
                {
                    (d.MonitorName ?? d.DeviceName) + (d.IsPrimary ? " (primary)" : ""),
                    d.Width is null ? Unknown : $"{d.Width}x{d.Height}", Hz(d.CurrentHz), Hz(d.MaxHzAtCurrentResolution), Unknown,
                }));
        }

        if (inv.Disks.Count > 0 || inv.Volumes.Count > 0)
        {
            sb.AppendLine("### Storage");
            sb.AppendLine();
            Table(sb, ["Drive", "Type", "Bus", "Size", "Health"],
                inv.Disks.Select(d => new[] { d.Model ?? Unknown, d.MediaType ?? Unknown, d.BusType ?? Unknown, Gb(d.SizeBytes), d.HealthStatus ?? Unknown }));
            Table(sb, ["Volume", "Size", "Free"],
                inv.Volumes.Select(v => new[] { v.Root, Gb(v.TotalBytes), $"{Gb(v.FreeBytes)} ({v.FreePercent.ToString("0.#", ci)}%)" }));
        }

        if (inv.NetworkAdapters.Count > 0)
        {
            sb.AppendLine("### Network adapters");
            sb.AppendLine();
            Table(sb, ["Adapter", "Type", "Connected", "Link speed", "Driver", "Driver date"],
                inv.NetworkAdapters.Select(n => new[]
                {
                    n.Description ?? n.Name ?? Unknown, n.Kind, n.Connected switch { true => "yes", false => "no", _ => Unknown },
                    n.LinkSpeedBps is long s && s > 0 ? FormatBps(s) : Unknown, n.DriverVersion ?? Unknown, n.DriverDate?.ToString("yyyy-MM-dd", ci) ?? Unknown,
                }));
        }

        sb.AppendLine("### Background software with overlays, hooks or RGB control");
        sb.AppendLine();
        if (inv.BackgroundSoftware.Count == 0) sb.AppendLine("None of the known overlay/RGB tools were running.");
        else Table(sb, ["Software", "Category", "Process", "Note"],
            inv.BackgroundSoftware.Select(s => new[] { s.Name, s.Category, s.MatchedProcess, s.Note ?? "" }));
        sb.AppendLine();
        sb.AppendLine("These aren't problems by themselves. A later version will let you A/B test a game with and without each one.");
        sb.AppendLine();

        sb.AppendLine(ci, $"### Startup entries ({inv.StartupEntries.Count})");
        sb.AppendLine();
        sb.AppendLine("From Run registry keys and Startup folders only (scheduled tasks and services aren't listed yet). Entries disabled in Task Manager may still appear here.");
        sb.AppendLine();
        if (inv.StartupEntries.Count > 0)
            Table(sb, ["Name", "Location", "Command"], inv.StartupEntries.Select(s => new[] { s.Name, s.Location, s.Command }));

        sb.AppendLine("## Changes made by this app");
        sb.AppendLine();
        if (changes is null || changes.Count == 0)
            sb.AppendLine("None.");
        else
            Table(sb, ["When", "Change", "Before", "After", "State"],
                changes.OrderByDescending(c => c.StartedAt).Select(c => new[]
                {
                    c.StartedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm", ci),
                    c.First.Title + (c.First.TargetLabel.Length > 0 ? $" ({c.First.TargetLabel})" : ""),
                    c.First.Original.ToString(),
                    (c.First.Reversible ? c.First.Desired : c.Latest.Desired).ToString(),
                    c.State switch
                    {
                        ChangeState.Applied => c.First.Reversible ? "Active" : "Done (one-off)",
                        ChangeState.Reverted => "Undone",
                        ChangeState.RolledBack => "Didn't take; original restored",
                        ChangeState.Pending => "Didn't finish",
                        _ => "Needs attention",
                    },
                }));
        sb.AppendLine();

        sb.AppendLine("## Probe status");
        sb.AppendLine();
        Table(sb, ["Probe", "Status", "Note", "ms"],
            inv.Probes.Select(p => new[] { p.Probe, p.Status.ToString(), p.Message ?? "", p.DurationMs.ToString(ci) }));

        return sb.ToString();
    }

    private static IEnumerable<string[]> InventoryRows(SystemInventory inv)
    {
        var ci = CultureInfo.InvariantCulture;
        var os = inv.Os;
        yield return ["Windows", os is null ? Unknown : $"{os.Caption ?? Unknown} {os.DisplayVersion} (build {os.Build?.ToString(ci) ?? "?"}.{os.Ubr?.ToString(ci) ?? "?"}, {os.EditionId ?? "?"})"];
        yield return ["Chassis", inv.Chassis is null ? Unknown : $"{inv.Chassis.Kind} ({inv.Chassis.Basis})"];
        var c = inv.Cpu;
        yield return ["CPU", c?.Name ?? Unknown];
        yield return ["CPU cores / threads", c is null ? Unknown : $"{c.Cores?.ToString(ci) ?? Unknown} / {c.LogicalProcessors?.ToString(ci) ?? Unknown}"];
        yield return ["CPU hybrid (P+E cores)", c?.IsHybrid switch { true => "yes", false => "no", _ => Unknown }];
        yield return ["CPU L3 cache domains", c?.L3CacheDomains?.ToString(ci) ?? Unknown];
        yield return ["CPU microcode", c?.MicrocodeRevision ?? (c?.MicrocodeRevisionRaw is null ? Unknown : "raw " + c.MicrocodeRevisionRaw)];
        foreach (var g in inv.Gpus)
            yield return [g.IsPhysical ? "GPU" : "GPU (virtual)", $"{g.Name ?? Unknown} — driver {g.DriverVersion ?? Unknown} ({g.DriverDate?.ToString("yyyy-MM-dd", ci) ?? Unknown})"];
        if (inv.Gpus.Count == 0) yield return ["GPU", Unknown];
        var b = inv.Board;
        yield return ["Motherboard", b is null ? Unknown : $"{b.Manufacturer ?? Unknown} {b.Product ?? ""}".Trim()];
        yield return ["BIOS", b is null ? Unknown : $"{b.BiosVersion ?? Unknown} ({b.BiosDate?.ToString("yyyy-MM-dd", ci) ?? Unknown})"];
        var mem = inv.Memory;
        yield return ["RAM", mem is null ? Unknown : $"{Gb(mem.Modules.Sum(m => m.CapacityBytes ?? 0))} in {mem.Modules.Count} of {mem.SlotCount?.ToString(ci) ?? "?"} slots"];
        yield return ["PSU", inv.PsuUserEntered ?? "not entered (can't be detected; pass --psu)"];
        yield return ["Power plan", inv.Power?.ActiveSchemeName ?? Unknown];
        yield return ["Game Mode", Interpret.GameMode(inv.GraphicsSettings?.AutoGameModeEnabledRaw)];
        yield return ["Hardware-accelerated GPU scheduling", Interpret.Hags(inv.GraphicsSettings?.HwSchModeRaw)];
        yield return ["Resizable BAR", "unknown — not readable from Windows without vendor tools. Check NVIDIA Control Panel > System Information or AMD Software > System."];
        yield return ["Ran as administrator", inv.RanElevated ? "yes" : "no"];
    }

    private static void Table(StringBuilder sb, string[] headers, IEnumerable<string[]> rows)
    {
        sb.AppendLine("| " + string.Join(" | ", headers) + " |");
        sb.AppendLine("|" + string.Concat(headers.Select(_ => "---|")));
        foreach (var r in rows) sb.AppendLine("| " + string.Join(" | ", r.Select(Cell)) + " |");
        sb.AppendLine();
    }

    private static string Cell(string s) => s.Replace("|", "\\|").Replace("\r", "").Replace("\n", "<br>");
    private static string FirstLine(string s) => s.Split('\n')[0];
    private static string Gb(long? bytes) => bytes is long b ? (b / 1024d / 1024 / 1024).ToString("0.#", CultureInfo.InvariantCulture) + " GB" : Unknown;
    private static string Mts(int? v) => v is int x ? $"{x} MT/s" : Unknown;
    private static string Hz(int? v) => v is int x ? $"{x} Hz" : Unknown;
    private static string FormatBps(long bps) => bps >= 1_000_000_000
        ? (bps / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps"
        : (bps / 1e6).ToString("0", CultureInfo.InvariantCulture) + " Mbps";
}
