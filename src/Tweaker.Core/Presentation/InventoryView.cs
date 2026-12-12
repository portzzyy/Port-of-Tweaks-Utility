using System.Globalization;
using Tweaker.Core.Health;
using Tweaker.Core.Model;

namespace Tweaker.Core.Presentation;

/// <summary>A row on a card. Hint is optional extra detail shown on hover.</summary>
public sealed record KeyValue(string Key, string Value, string? Hint = null)
{
    public bool HasHint => !string.IsNullOrWhiteSpace(Hint);
}

public sealed record InfoCard(string Title, string? Subtitle, IReadOnlyList<KeyValue> Rows);

public sealed record InfoSection(string Title, string? Note, IReadOnlyList<InfoCard> Cards);

public sealed record Tile(string Label, string Value, string? Sub);

/// <summary>Shared value formatting. Missing data always reads "unknown", never a guess.</summary>
public static class Fmt
{
    public const string Unknown = "unknown";
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    public static string Text(string? s) => string.IsNullOrWhiteSpace(s) ? Unknown : s.Trim();
    public static string Gb(long? bytes) => bytes is long b ? (b / 1024d / 1024 / 1024).ToString(b >= 100L << 30 ? "0" : "0.#", Ci) + " GB" : Unknown;
    public static string Mts(int? v) => v is int x ? $"{x} MT/s" : Unknown;
    public static string Hz(int? v) => v is int x ? $"{x} Hz" : Unknown;
    public static string Mhz(int? v) => v is int x ? $"{x} MHz" : Unknown;
    public static string Date(DateOnly? d) => d?.ToString("yyyy-MM-dd", Ci) ?? Unknown;
    public static string YesNo(bool? b) => b switch { true => "Yes", false => "No", _ => Unknown };
    public static string Int(int? v) => v?.ToString(Ci) ?? Unknown;
    public static string Kb(int? kb) => kb switch { null => Unknown, >= 1024 => $"{kb.Value / 1024d:0.#} MB", _ => $"{kb} KB" };

    public static string Virtualization(bool? firmware, bool? hypervisor) => (firmware, hypervisor) switch
    {
        (_, true) => "On (Windows hypervisor running)",
        (true, _) => "On",
        (false, _) => "Off in BIOS",
        _ => Unknown,
    };

    public static string Bps(long? bps) => bps switch
    {
        null or <= 0 => Unknown,
        >= 1_000_000_000 => (bps.Value / 1e9).ToString("0.#", Ci) + " Gbps",
        _ => (bps.Value / 1e6).ToString("0", Ci) + " Mbps",
    };
}

/// <summary>Turns the inventory into cards and tiles for any UI (GUI pages, future HTML dashboard).</summary>
public static class InventoryView
{
    public static IReadOnlyList<Tile> Tiles(SystemInventory inv)
    {
        var tiles = new List<Tile>();
        var cpu = inv.Cpu;
        tiles.Add(new("Processor", Fmt.Text(cpu?.Name),
            cpu is null ? null : $"{Fmt.Int(cpu.Cores)} cores · {Fmt.Int(cpu.LogicalProcessors)} threads"));

        var gpu = inv.Gpus.FirstOrDefault(g => g.IsPhysical) ?? inv.Gpus.FirstOrDefault();
        tiles.Add(new("Graphics", Fmt.Text(gpu?.Name),
            gpu is null ? null : $"Driver {Fmt.Text(gpu.DriverVersion)} · {Fmt.Date(gpu.DriverDate)}"));

        var mem = inv.Memory;
        var configured = mem?.Modules.Select(m => m.ConfiguredSpeedMTs).FirstOrDefault(s => s is not null);
        tiles.Add(new("Memory", mem is null ? Fmt.Unknown : Fmt.Gb(mem.Modules.Sum(m => m.CapacityBytes ?? 0)),
            mem is null ? null : $"{Fmt.Mts(configured)} · {mem.Modules.Count} of {Fmt.Int(mem.SlotCount)} slots"));

        var board = inv.Board;
        tiles.Add(new("Motherboard", Fmt.Text(board?.Product ?? board?.Manufacturer),
            board is null ? null : $"BIOS {Fmt.Text(board.BiosVersion)} · {Fmt.Date(board.BiosDate)}"));

        tiles.Add(new("Windows", Fmt.Text(inv.Os?.Caption?.Replace("Microsoft ", "")),
            inv.Os is null ? null : $"{inv.Os.DisplayVersion} · build {Fmt.Int(inv.Os.Build)}.{Fmt.Int(inv.Os.Ubr)}"));

        tiles.Add(new("Power plan", Fmt.Text(inv.Power?.ActiveSchemeName),
            inv.Chassis is null ? null : inv.Chassis.Kind.ToString()));
        tiles.Add(new("Timer resolution", inv.TimerResolution100ns is int t ? $"{t / 10000d:0.###} ms" : Fmt.Unknown,
            inv.TimerResolution100ns is int t2 ? (t2 >= 150000 ? "Windows default. Games can request finer." : "Finer than default: some app requested it.") : null));
        return tiles;
    }

    public static IReadOnlyList<InfoSection> Sections(SystemInventory inv)
    {
        var s = new List<InfoSection>();

        var os = inv.Os;
        var b = inv.Board;
        s.Add(new("System", null,
        [
            new("Windows", os?.EditionId,
            [
                new("Edition", Fmt.Text(os?.Caption)),
                new("Version", Fmt.Text(os?.DisplayVersion)),
                new("Build", os is null ? Fmt.Unknown : $"{Fmt.Int(os.Build)}.{Fmt.Int(os.Ubr)}"),
                new("Architecture", Fmt.Text(os?.Architecture)),
            ]),
            new("Motherboard", null,
            [
                new("Model", b is null ? Fmt.Unknown : Fmt.Text($"{b.Manufacturer} {b.Product}")),
                new("BIOS version", Fmt.Text(b?.BiosVersion)),
                new("BIOS date", Fmt.Date(b?.BiosDate)),
                new("Chassis", inv.Chassis is null ? Fmt.Unknown : inv.Chassis.Kind.ToString(), inv.Chassis is null ? null : $"Detected from {inv.Chassis.Basis}."),
                new("Power supply", inv.PsuUserEntered ?? "Not entered", inv.PsuUserEntered is null ? "Windows can't detect the power supply model." : null),
            ]),
            new("BIOS / firmware", "Read-only. Change these in the BIOS setup.",
            [
                new("Boot mode", Fmt.Text(inv.Firmware?.BootMode)),
                new("Secure Boot", inv.Firmware?.SecureBootOn switch { true => "On", false => "Off", _ => Fmt.Unknown }),
                new("TPM", Fmt.Text(inv.Firmware?.Tpm ?? (inv.Firmware is null ? null : "Not found"))),
                new("Resizable BAR", RebarText(inv.Firmware), RebarHint(inv.Firmware)),
                new("Virtualization", inv.Cpu is null ? Fmt.Unknown : Fmt.Virtualization(inv.Cpu.VirtualizationInFirmware, inv.Cpu.HypervisorRunning)),
                new("XMP / EXPO", XmpText(inv.Memory), "Windows can't read the XMP/EXPO switch itself; this compares the running speed with the RAM's base (JEDEC) speed."),
                new("BIOS version", b is null ? Fmt.Unknown : $"{Fmt.Text(b.BiosVersion)} ({Fmt.Date(b.BiosDate)})"),
            ]),
            new("Windows gaming settings", "Read-only",
            [
                new("Power plan", Fmt.Text(inv.Power?.ActiveSchemeName)),
                new("Game Mode", Interpret.GameModeShort(inv.GraphicsSettings?.AutoGameModeEnabledRaw),
                    Interpret.GameMode(inv.GraphicsSettings?.AutoGameModeEnabledRaw)),
                new("GPU scheduling (HAGS)", Interpret.HagsShort(inv.GraphicsSettings?.HwSchModeRaw),
                    Interpret.Hags(inv.GraphicsSettings?.HwSchModeRaw)),
                new("Resizable BAR", RebarText(inv.Firmware), RebarHint(inv.Firmware)),
            ]),
        ]));

        var c = inv.Cpu;
        s.Add(new("Processor", null,
        [
            new(Fmt.Text(c?.Name), c?.Manufacturer,
            [
                new("Cores / threads", c is null ? Fmt.Unknown : $"{Fmt.Int(c.Cores)} / {Fmt.Int(c.LogicalProcessors)}"),
                new("Socket", Fmt.Text(c?.Socket)),
                new("Base clock", Fmt.Mhz(c?.MaxClockMHz)),
                new("L2 cache", Fmt.Kb(c?.L2CacheKb)),
                new("L3 cache", Fmt.Kb(c?.L3CacheKb)),
                new("Virtualization", c is null ? Fmt.Unknown : Fmt.Virtualization(c.VirtualizationInFirmware, c.HypervisorRunning),
                    "SVM (AMD) or VT-x (Intel) in the BIOS. Needed for WSL2, Hyper-V, Windows Sandbox and Memory Integrity."),
                new("Hybrid (P + E cores)", Fmt.YesNo(c?.IsHybrid)),
                new("L3 cache domains", Fmt.Int(c?.L3CacheDomains)),
                new("Microcode", c?.MicrocodeRevision ?? (c?.MicrocodeRevisionRaw is { } raw ? "raw " + raw : Fmt.Unknown)),
            ]),
        ]));

        s.Add(new("Graphics", null, inv.Gpus.Count == 0
            ? [new("Graphics", null, [new("Adapter", Fmt.Unknown)])]
            : inv.Gpus.Select(g => new InfoCard(Fmt.Text(g.Name), g.IsPhysical ? g.Vendor : "Virtual adapter",
            [
                new("Video memory", Fmt.Gb(g.VramBytes), g.VramBytes is null ? "The driver doesn't report it to Windows." : null),
                new("PCIe link", Fmt.Text(g.PcieLink), "Current link versus the most this card and slot support. A card running below its maximum may be in a power-saving state, or sit in a slower slot."),
                new("Driver version", Fmt.Text(g.DriverVersion)),
                new("Driver date", Fmt.Date(g.DriverDate)),
            ])).ToList()));

        var mem = inv.Memory;
        var memCards = new List<InfoCard>();
        if (mem is not null)
        {
            memCards.Add(new("Summary", null,
            [
                new("Installed", Fmt.Gb(mem.Modules.Sum(m => m.CapacityBytes ?? 0))),
                new("Slots used", $"{mem.Modules.Count} of {Fmt.Int(mem.SlotCount)}"),
            ]));
            memCards.AddRange(mem.Modules.Select(m => new InfoCard(m.SlotName, m.Generation,
            [
                new("Size", Fmt.Gb(m.CapacityBytes)),
                new("Part number", Fmt.Text(m.PartNumber)),
                new("Manufacturer", Fmt.Text(m.Manufacturer)),
                new("Running at", Fmt.Mts(m.ConfiguredSpeedMTs)),
                new("Base (JEDEC) speed", Fmt.Mts(m.SpdSpeedMTs)),
            ])));
        }
        s.Add(new("Memory", "XMP/EXPO ratings aren't visible to Windows. The base speed is the module's JEDEC default.", memCards));

        var storage = inv.Disks.Select(d => new InfoCard(Fmt.Text(d.Model), $"{d.MediaType} · {d.BusType}",
            [
                new("Size", Fmt.Gb(d.SizeBytes)),
                new("Health", Fmt.Text(d.HealthStatus)),
            ])).ToList();
        storage.AddRange(inv.Volumes.Select(v => new InfoCard(v.Root, v.Label ?? v.Format,
            [
                new("Size", Fmt.Gb(v.TotalBytes)),
                new("Free", $"{Fmt.Gb(v.FreeBytes)} ({v.FreePercent.ToString("0.#", CultureInfo.InvariantCulture)}%)"),
            ])));
        s.Add(new("Storage", inv.Smart.Count == 0 ? "SMART data needs administrator rights and wasn't read." : null, storage));

        s.Add(new("Displays", "Variable refresh (G-SYNC / FreeSync) isn't exposed to Windows apps, so it isn't shown.",
            inv.Displays.Select(d => new InfoCard(d.MonitorName ?? d.DeviceName, d.IsPrimary ? "Primary" : null,
            [
                new("Resolution", d.Width is null ? Fmt.Unknown : $"{d.Width}x{d.Height}"),
                new("Refresh rate", Fmt.Hz(d.CurrentHz)),
                new("Max at this resolution", Fmt.Hz(d.MaxHzAtCurrentResolution)),
                new("Max at any resolution", Fmt.Hz(d.MaxHzAnyResolution)),
            ])).ToList()));

        s.Add(new("Interrupts (MSI)",
            "Read-only. MSI is the modern, lower-overhead way devices signal the CPU. A change is only worth considering for a line-based device that latency measurements point to.",
            inv.Interrupts.Select(i => new InfoCard(i.Device, i.Kind,
            [
                new("Interrupt mode", i.Mode, i.Mode == "Not declared" ? "The driver doesn't declare a mode in the registry, so Windows uses its default for this device." : null),
                new("Message limit", Fmt.Int(i.MessageLimit)),
            ])).ToList()));

        s.Add(new("Network", null,
            inv.NetworkAdapters.Select(n => new InfoCard(Fmt.Text(n.Description ?? n.Name), n.Kind,
            [
                new("Connected", Fmt.YesNo(n.Connected)),
                new("Link speed", Fmt.Bps(n.LinkSpeedBps)),
                new("Driver", Fmt.Text(n.DriverVersion)),
                new("Driver date", Fmt.Date(n.DriverDate)),
            ])).ToList()));

        s.Add(new("Audio", null, inv.AudioDevices.Count == 0
            ? [new("Audio", null, [new("Devices", Fmt.Unknown)])]
            : inv.AudioDevices.Select(a => new InfoCard(Fmt.Text(a.Name), a.Manufacturer,
            [
                new("Status", Fmt.Text(a.Status)),
            ])).ToList()));

        return s;
    }

    private static string RebarText(FirmwareInfo? f)
    {
        // The graphics card with the most video memory is the one games use.
        var bar = f?.GpuBars.OrderByDescending(g => g.VramBytes ?? 0).FirstOrDefault();
        return bar?.ResizableBarOn switch
        {
            true => $"On ({Fmt.Gb(bar!.LargestBarBytes)} window)",
            false => "Off (256 MB window)",
            _ => Fmt.Unknown,
        };
    }

    private static string RebarHint(FirmwareInfo? f) =>
        "Read from the memory range Windows gave the graphics card. With Resizable BAR on, the CPU can reach all of the video memory at once; off, only 256 MB. Turn on 'Above 4G Decoding' and 'Re-Size BAR Support' in the BIOS (CSM must be off).";

    private static string XmpText(MemoryInfo? m)
    {
        var mod = m?.Modules.FirstOrDefault(x => x.ConfiguredSpeedMTs is not null && x.SpdSpeedMTs is not null);
        if (mod is null) return Fmt.Unknown;
        return mod.ConfiguredSpeedMTs > mod.SpdSpeedMTs ? $"On (running {mod.ConfiguredSpeedMTs} MT/s)"
            : $"Probably off (running at base {mod.ConfiguredSpeedMTs} MT/s)";
    }

    /// <summary>Plain-text spec sheet for pasting into a forum post or support ticket.</summary>
    public static string SpecsText(SystemInventory inv)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var t in Tiles(inv)) sb.AppendLine($"{t.Label}: {t.Value}{(t.Sub is null ? "" : $" ({t.Sub})")}");
        foreach (var g in inv.Gpus.Where(g => g.IsPhysical).Skip(1)) sb.AppendLine($"Graphics: {Fmt.Text(g.Name)} (driver {Fmt.Text(g.DriverVersion)})");
        foreach (var m in inv.Memory?.Modules ?? []) sb.AppendLine($"RAM {m.SlotName}: {Fmt.Gb(m.CapacityBytes)} {Fmt.Text(m.PartNumber)} @ {Fmt.Mts(m.ConfiguredSpeedMTs)}");
        foreach (var d in inv.Disks) sb.AppendLine($"Disk: {Fmt.Text(d.Model)} {Fmt.Gb(d.SizeBytes)} ({d.MediaType}, {d.BusType})");
        foreach (var d in inv.Displays) sb.AppendLine($"Display: {d.MonitorName ?? d.DeviceName} {d.Width}x{d.Height} @ {Fmt.Hz(d.CurrentHz)}");
        foreach (var n in inv.NetworkAdapters.Where(n => n.Connected == true)) sb.AppendLine($"Network: {Fmt.Text(n.Description ?? n.Name)} {Fmt.Bps(n.LinkSpeedBps)}");
        return sb.ToString();
    }
}
