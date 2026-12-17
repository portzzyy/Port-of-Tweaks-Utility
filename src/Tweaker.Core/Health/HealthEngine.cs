using Tweaker.Core.Model;

namespace Tweaker.Core.Health;

/// <summary>
/// Thresholds are judgement calls, not standards. They live here so they are visible and adjustable.
/// </summary>
public sealed record HealthOptions
{
    public DateOnly Today { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public double VolumeFreeWarnPercent { get; init; } = 10;
    public double VolumeFreeCriticalPercent { get; init; } = 5;
    public int BiosAgeNoteMonths { get; init; } = 24;
    public int GpuDriverAgeNoteMonths { get; init; } = 12;
    public int RefreshToleranceHz { get; init; } = 1;
}

public static class HealthEngine
{
    public static HealthReport Evaluate(SystemInventory inv, HealthOptions? options = null)
    {
        var o = options ?? new HealthOptions();
        var f = new List<Finding>();

        Stability(inv, f);
        Storage(inv, o, f);
        Memory(inv, f);
        Cpu(inv, f);
        Displays(inv, o, f);
        Firmware(inv, o, f);
        Os(inv, f);
        Gaming(inv, f);
        Network(inv, f);
        Devices(inv, f);
        Probes(inv, f);

        return new HealthReport(f);
    }

    private static void Stability(SystemInventory inv, List<Finding> f)
    {
        var e = inv.Events;
        if (e is null)
        {
            f.Add(new("events.unreadable", Severity.Info, "Couldn't read the System event log",
                "Crash and hardware-error history is unknown, so stability can't be confirmed.",
                "Open Event Viewer > Windows Logs > System and look for WHEA-Logger and BugCheck events."));
            return;
        }

        const string stockAdvice = "If you run an overclock, undervolt, PBO/Curve Optimizer or XMP/EXPO, return it to stock and re-test before tuning anything else.";

        if (e.WheaErrors > 0)
            f.Add(new("stability.whea-errors", Severity.Critical,
                $"{Count(e.WheaErrors, "WHEA hardware error")} in the last {e.LookbackDays} days",
                "WHEA errors are reported by the hardware itself (CPU, memory, PCIe). Unstable overclocks and failing parts are common causes.",
                stockAdvice, BlocksTuning: true));

        if (e.Bugchecks > 0)
            f.Add(new("stability.bugchecks", Severity.Critical,
                $"{(e.Bugchecks == 1 ? "1 blue-screen crash" : $"{e.Bugchecks} blue-screen crashes")} in the last {e.LookbackDays} days",
                "Most recent: " + (e.MostRecentBugcheck?.ToString("yyyy-MM-dd HH:mm") ?? "unknown") +
                (e.BugcheckSamples.Count > 0 ? "\n" + string.Join("\n", e.BugcheckSamples) : ""),
                stockAdvice + " Then check system files (see 'Check Windows system files').", BlocksTuning: true));

        if (e.WheaWarnings > 0)
            f.Add(new("stability.whea-warnings", Severity.Warning,
                $"{Count(e.WheaWarnings, "corrected WHEA hardware error")} in the last {e.LookbackDays} days",
                "Corrected errors didn't crash the system, but repeated ones (especially CPU cache or memory) often point to marginal stability.",
                "Note which component the events name (Event Viewer > System > WHEA-Logger)."));

        if (e.UnexpectedShutdowns > 0)
            f.Add(new("stability.unexpected-shutdowns", Severity.Warning,
                $"{Count(e.UnexpectedShutdowns, "unexpected shutdown")} in the last {e.LookbackDays} days (Kernel-Power 41)",
                "This event is also logged after a power cut or holding the power button, so it's not proof of instability on its own.",
                "If you didn't cause these, treat them like crashes: check PSU, temperatures and any overclock."));

        if (e.Bugchecks > 0 || e.WheaErrors > 0)
            f.Add(new("stability.system-files", Severity.Info, "Check Windows system files",
                "Corrupted system files can cause crashes. These built-in tools repair them; they need an elevated terminal and can take 10–30 minutes.",
                "Run in an Administrator terminal, one after the other:\n  DISM /Online /Cleanup-Image /RestoreHealth\n  sfc /scannow"));
    }

    private static void Storage(SystemInventory inv, HealthOptions o, List<Finding> f)
    {
        foreach (var d in inv.Disks.Where(d => d.HealthStatus is "Warning" or "Unhealthy"))
            f.Add(new($"storage.health.{d.Model}", Severity.Stop,
                $"Drive reports {d.HealthStatus}: {d.Model ?? "unknown model"}",
                "Windows reports this drive as not healthy. Tuning is pointless until your data is safe.",
                "Back up now. Then check the drive with its vendor's tool and plan a replacement.", BlocksTuning: true));

        if (inv.Smart.Any(s => s.PredictFailure))
            f.Add(new("storage.smart-predict-failure", Severity.Stop, "A drive's SMART data predicts failure",
                string.Join(", ", inv.Smart.Where(s => s.PredictFailure).Select(s => s.InstanceName ?? "unknown")),
                "Back up now. Then check the drive with its vendor's tool and plan a replacement.", BlocksTuning: true));

        foreach (var v in inv.Volumes)
        {
            if (v.FreePercent < o.VolumeFreeCriticalPercent)
                f.Add(new($"storage.free.{v.Root}", Severity.Critical, $"{v.Root} is almost full ({v.FreePercent:0.#}% free)",
                    "Very low free space slows updates, shader caches and the page file, and can make games fail to save or patch.",
                    "Free space with Settings > System > Storage, or move games to another drive."));
            else if (v.FreePercent < o.VolumeFreeWarnPercent)
                f.Add(new($"storage.free.{v.Root}", Severity.Warning, $"{v.Root} is low on space ({v.FreePercent:0.#}% free)",
                    "SSDs and Windows Update both work better with free space.",
                    "Free space with Settings > System > Storage."));
        }
    }

    private static void Memory(SystemInventory inv, List<Finding> f)
    {
        var mem = inv.Memory;
        if (mem is null || mem.Modules.Count == 0) return;

        foreach (var m in mem.Modules)
        {
            if (m.ConfiguredSpeedMTs is not int configured) continue;
            var hint = MemorySpeed.FromPartNumber(m.PartNumber, m.Generation);
            if (hint is not null && MemorySpeed.BelowRated(configured, hint.SpeedMTs))
            {
                f.Add(new($"memory.below-rated.{m.SlotName}", Severity.Warning,
                    $"RAM in {m.SlotName} runs at {configured} MT/s; its part number suggests {hint.SpeedMTs} MT/s",
                    $"Part number {m.PartNumber} (inferred via {hint.Rule}; this is a heuristic). Kits run at the slower JEDEC default until XMP/EXPO is enabled in the BIOS.",
                    "Confirm the rated speed on the module label or vendor page, then enable XMP (Intel) or EXPO/DOCP (AMD) in the BIOS. " +
                    "If the PC fails to boot afterwards, clear CMOS (see your motherboard manual) to return to defaults."));
                break; // one finding per kit is enough
            }
        }

        if (mem.Modules.Select(m => m.PartNumber?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            f.Add(new("memory.mixed-modules", Severity.Info, "Mixed memory modules installed",
                "Modules with different part numbers can be less stable at rated speed than a matched kit.",
                "If you see crashes with XMP/EXPO enabled, test with a matched kit or at a lower speed."));

        if (mem.SlotCount is int slots && mem.Modules.Count < slots)
            f.Add(new("memory.slot-placement", Severity.Info,
                $"{mem.Modules.Count} of {slots} memory slots populated",
                "Installed in: " + string.Join(", ", mem.Modules.Select(m => m.SlotName)) +
                ". Boards have a recommended slot pair for two modules; using the wrong pair can limit speed or stability. Layouts differ by board, so this tool doesn't guess.",
                "Check your motherboard manual's memory installation table and compare it with the slots above."));
    }

    private static void Cpu(SystemInventory inv, List<Finding> f)
    {
        var cpu = inv.Cpu;
        if (cpu is null) return;

        if (CpuRules.IsIntel13or14GenDesktop(cpu.Name))
            f.Add(new("cpu.intel-vmin-shift", Severity.Warning,
                "Intel 13th/14th-gen desktop CPU: confirm the BIOS has Intel's instability fix",
                $"Installed microcode: {cpu.MicrocodeRevision ?? "unknown"} (raw {cpu.MicrocodeRevisionRaw ?? "unknown"}; interpretation needs verification against HWiNFO or CPU-Z). " +
                "Intel's Vmin Shift Instability fix is delivered as microcode inside BIOS updates, not through Windows Update.",
                "On your motherboard vendor's support page, check that your BIOS version includes Intel's latest microcode for this issue. " +
                "Don't raise voltages to work around crashes on these CPUs; if instability persists on current BIOS, contact Intel support about warranty."));

        if (CpuRules.IsAmd(cpu.Manufacturer ?? cpu.Name) && cpu.L3CacheDomains > 1 && Interpret.IsHighOrUltimate(inv.Power?.ActiveSchemeGuid))
            f.Add(new("cpu.amd-multi-ccd-power-plan", Severity.Warning,
                $"AMD CPU with {cpu.L3CacheDomains} L3 cache domains is on the '{inv.Power?.ActiveSchemeName}' power plan",
                "On AMD dual-CCD CPUs that use game core parking (including dual-CCD X3D parts), AMD's driver relies on the Balanced plan. " +
                "High/Ultimate Performance can stop games being steered to the right CCD.",
                "Check AMD's current guidance for your CPU. If it applies: switch to Balanced, install the latest AMD chipset driver, keep Game Mode on and Xbox Game Bar updated."));
    }

    private static void Displays(SystemInventory inv, HealthOptions o, List<Finding> f)
    {
        foreach (var d in inv.Displays)
        {
            if (d.CurrentHz is int cur && d.MaxHzAtCurrentResolution is int max && max > cur + o.RefreshToleranceHz)
                f.Add(new($"display.below-max.{d.DeviceName}", Severity.Warning,
                    $"{d.MonitorName ?? d.DeviceName} runs at {cur} Hz but supports {max} Hz at {d.Width}x{d.Height}",
                    "Windows often defaults to 60 Hz on new monitors or after a driver reinstall.",
                    "Settings > System > Display > Advanced display > Choose a refresh rate. If the higher rate is missing, check the cable (DisplayPort or a certified HDMI 2.1 cable) and the monitor's OSD settings."));
        }

        var rates = inv.Displays.Where(d => d.CurrentHz is not null).Select(d => d.CurrentHz).Distinct().ToList();
        if (rates.Count > 1)
            f.Add(new("display.mixed-refresh", Severity.Info, "Monitors run at different refresh rates",
                "Mixed refresh rates can cause stutter on the faster monitor in some setups, often when video plays on the slower one.",
                "Only act on this if you notice stutter; test with the second monitor's video paused or disconnected."));
    }

    private static void Firmware(SystemInventory inv, HealthOptions o, List<Finding> f)
    {
        if (inv.Board?.BiosDate is DateOnly bios && MonthsBetween(bios, o.Today) >= o.BiosAgeNoteMonths)
            f.Add(new("firmware.bios-age", Severity.Info,
                $"BIOS is dated {bios:yyyy-MM-dd} ({MonthsBetween(bios, o.Today)} months old)",
                $"{inv.Board.Manufacturer} {inv.Board.Product}, BIOS {inv.Board.BiosVersion}. Newer BIOS releases often fix memory compatibility and stability. This tool doesn't know the latest version.",
                "Compare with the downloads on your board vendor's support page. Flashing a BIOS carries risk: use the vendor's own tool and a stable power supply."));

        foreach (var g in inv.Gpus.Where(g => g.IsPhysical))
        {
            if (g.DriverDate is DateOnly dd && MonthsBetween(dd, o.Today) >= o.GpuDriverAgeNoteMonths)
                f.Add(new($"driver.gpu-age.{g.Name}", Severity.Info,
                    $"{g.Name} driver is dated {dd:yyyy-MM-dd} ({MonthsBetween(dd, o.Today)} months old)",
                    $"Installed version {g.DriverVersion}. This tool doesn't know the latest version.",
                    "Check your GPU vendor's driver page.", Links: VendorDriverLinks(g.Vendor)));
        }
    }

    private static void Os(SystemInventory inv, List<Finding> f)
    {
        if (inv.Os?.Build is not int build) return;
        if (build < 19045)
            f.Add(new("os.unsupported-build", Severity.Warning, $"Windows build {build} is older than this tool supports",
                "The minimum supported build is 19045 (Windows 10 22H2). Some checks may be wrong or missing.",
                "Update Windows through Settings > Windows Update."));
        else if (build < 22000)
            f.Add(new("os.windows10", Severity.Info, "Windows 10 is past end of support",
                "Windows 10 stopped receiving regular security updates on 14 October 2025 unless enrolled in Extended Security Updates.",
                "Plan an upgrade to Windows 11 if your hardware supports it."));
    }

    private static void Gaming(SystemInventory inv, List<Finding> f)
    {
        if (inv.Power?.ActiveSchemeGuid == new Guid("a1841308-3541-4fab-bc81-f71556f20b4a"))
            f.Add(new("power.saver-plan", Severity.Warning, "The Power saver plan is active",
                "Power saver holds the processor back, which lowers frame rates.",
                "Choose Balanced on the Power page, or in Control Panel > Power Options."));

        if (inv.GraphicsSettings?.AutoGameModeEnabledRaw == 0)
            f.Add(new("windows.game-mode-off", Severity.Warning, "Game Mode is turned off",
                "Game Mode gives the running game priority and holds back Windows Update restarts while you play.",
                "Settings > Gaming > Game Mode."));

        var modules = inv.Memory?.Modules.Count ?? 0;
        if (modules == 1)
            f.Add(new("memory.single-module", Severity.Info, "Only one memory module is installed",
                "One module usually means single-channel memory, which can cost a lot of frame rate in games. Some laptops add soldered memory that may not be listed.",
                "Check your board or laptop manual; a matched second module gives dual channel."));

        var total = inv.Memory?.Modules.Sum(m => m.CapacityBytes ?? 0) ?? 0;
        if (total > 0 && total < 15L << 30)
            f.Add(new("memory.low-capacity", Severity.Info, $"{total / (1L << 30)} GB of memory installed",
                "Many current games want 16 GB. With less, Windows moves data to disk and games can stutter.",
                "Close background apps before playing, or add memory."));

        foreach (var bar in inv.Firmware?.GpuBars ?? [])
            if (bar.ResizableBarOn == false)
                f.Add(new($"firmware.rebar-off.{bar.Gpu}", Severity.Info, $"Resizable BAR is off for {bar.Gpu}",
                    "Some games run faster with it on; a few run slower. It is a BIOS setting and needs a supported CPU, board and graphics card.",
                    "See the Resizable BAR guide."));

        if (inv.Firmware?.SecureBootOn == false)
            f.Add(new("firmware.secure-boot-off", Severity.Info, "Secure Boot is off",
                "Some anti-cheat systems require it, and it protects the boot process.",
                "It is turned on in the BIOS; check your board vendor's instructions first."));

        if (inv.StartupEntries.Count >= 10)
            f.Add(new("startup.many", Severity.Info, $"{inv.StartupEntries.Count} programs start with Windows",
                "Each one uses memory and can run in the background while you play.",
                "Review them on the Startup page."));

        if (inv.BackgroundSoftware.Count > 0)
            f.Add(new("software.background", Severity.Info, "Background software that can affect games",
                string.Join("\n", inv.BackgroundSoftware.Select(s => $"{s.Name} ({s.Category})")),
                "Close what you don't need before playing."));
    }

    private static void Network(SystemInventory inv, List<Finding> f)
    {
        var connected = inv.NetworkAdapters.Where(a => a.Connected == true).ToList();
        foreach (var a in connected.Where(a => a.Kind == "Ethernet" && a.LinkSpeedBps is > 0 and <= 100_000_000))
            f.Add(new($"network.slow-link.{a.Name}", Severity.Warning, $"{a.Name} is connected at {a.LinkSpeedBps / 1_000_000} Mbps",
                "A wired link this slow is often a damaged or old cable, or a slow router port.",
                "Try another cable (Cat 5e or better) and another router port."));

        if (connected.Count > 0 && connected.All(a => a.Kind == "Wi-Fi"))
            f.Add(new("network.wifi-only", Severity.Info, "Connected over Wi-Fi only",
                "Wi-Fi adds more delay and more delay spikes than a cable.",
                "Use an Ethernet cable for online games if you can."));
    }

    private static void Devices(SystemInventory inv, List<Finding> f)
    {
        if (inv.DeviceProblems is { Count: > 0 } broken)
            f.Add(new("devices.problem", Severity.Warning, $"{Count(broken.Count, "device")} not working properly",
                string.Join("\n", broken.Select(d => $"{d.Name} (Device Manager code {d.Code})")),
                "Open Device Manager, check the marked devices and install the driver from your PC or board maker."));

        if (inv.Events is { } e)
        {
            if (e.DisplayDriverResets > 0)
                f.Add(new("stability.display-resets", Severity.Warning,
                    $"The graphics driver stopped and recovered {Count(e.DisplayDriverResets, "time")} in the last {e.LookbackDays} days",
                    "Shows up as a black flash, a freeze or a game closing. Unstable graphics overclocks, heat, power and driver faults cause it.",
                    "Remove any graphics card overclock, check temperatures, then reinstall the graphics driver."));

            if (e.DiskErrors > 0)
                f.Add(new("storage.disk-errors", Severity.Warning,
                    $"{Count(e.DiskErrors, "drive read or write error")} in the last {e.LookbackDays} days",
                    "Windows logged bad blocks or paging errors. A failing drive, cable or port can cause these.",
                    "Back up anything important, then check the drive with its maker's tool."));

            var repeat = (e.AppCrashes ?? []).Where(c => c.Count >= 3).Take(3).ToList();
            if (repeat.Count > 0)
                f.Add(new("stability.app-crashes", Severity.Info, "Some programs keep crashing",
                    string.Join("\n", repeat.Select(c => $"{c.App}: {c.Count} crashes in the last {e.LookbackDays} days")),
                    "Update or repair those programs. If many different programs crash, test your memory and remove overclocks."));
        }

        if (inv.UptimeDays is >= 7 and var days)
            f.Add(new("system.uptime", Severity.Info, $"Windows hasn't restarted in {days} days",
                "Fast Startup means shutting down doesn't count. Leaks and pending updates pile up until a restart.",
                "Use Restart from the Start menu."));

        if (inv.Disks.Any(d => d.MediaType == "HDD"))
            f.Add(new("storage.hard-disk", Severity.Info, "A hard disk drive is installed",
                "Games on a hard disk load slowly and can stutter while streaming the world in.",
                "Keep Windows and the games you play on an SSD."));

        if (inv.GraphicsSettings?.HwSchModeRaw == 1)
            f.Add(new("windows.hags-off", Severity.Info, "GPU scheduling is turned off",
                "Hardware-accelerated GPU scheduling is needed for frame generation in some games.",
                "Settings > System > Display > Graphics, then restart."));
    }

    private static void Probes(SystemInventory inv, List<Finding> f)
    {
        var admin = inv.Probes.Where(p => p.Status == ProbeStatus.NeedsAdmin).Select(p => p.Probe).ToList();
        if (admin.Count > 0)
            f.Add(new("probes.needs-admin", Severity.Info, "Some checks need administrator rights",
                "Not checked without admin: " + string.Join(", ", admin) + ". This tool doesn't ask for elevation in read-only mode.",
                "Optional: run the same command in an Administrator terminal to include them."));
    }

    public static IReadOnlyList<string>? VendorDriverLinks(string? vendor) => vendor switch
    {
        "NVIDIA" => ["https://www.nvidia.com/en-us/drivers/"],
        "AMD" => ["https://www.amd.com/en/support/download/drivers.html"],
        "Intel" => ["https://www.intel.com/content/www/us/en/download-center/home.html"],
        _ => null,
    };

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    public static int MonthsBetween(DateOnly from, DateOnly to) =>
        Math.Max(0, (to.Year - from.Year) * 12 + to.Month - from.Month - (to.Day < from.Day ? 1 : 0));
}
