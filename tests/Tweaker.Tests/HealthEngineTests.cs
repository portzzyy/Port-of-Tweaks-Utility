using Tweaker.Core.Health;
using Tweaker.Core.Model;
using Tweaker.Core.Reporting;

namespace Tweaker.Tests;

public class HealthEngineTests
{
    private static readonly HealthOptions Opts = new() { Today = new DateOnly(2026, 12, 5) };

    private static EventSummary CleanEvents() => new(30, 0, 0, 0, 0, null, []);

    private static SystemInventory Healthy() => new()
    {
        CollectedAt = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero),
        ToolVersion = "test",
        Os = new OsInfo("Microsoft Windows 11 Pro", "25H2", 26200, 1, "Professional", "64-bit"),
        Events = CleanEvents(),
        Volumes = [new VolumeInfo(@"C:\", null, "NTFS", 1000, 500)],
        Disks = [new PhysicalDiskInfo("Samsung SSD 990 PRO 2TB", "SSD", "NVMe", 2_000_000_000_000, "Healthy")],
    };

    private static IEnumerable<string> Ids(HealthReport r) => r.Findings.Select(f => f.Id);

    [Fact]
    public void Healthy_system_has_no_gate_and_no_warnings()
    {
        var r = HealthEngine.Evaluate(Healthy(), Opts);
        Assert.False(r.StabilityGate);
        Assert.DoesNotContain(r.Findings, f => f.Severity <= Severity.Warning);
    }

    [Fact]
    public void Bugchecks_close_the_stability_gate_and_suggest_sfc()
    {
        var inv = Healthy();
        inv.Events = CleanEvents() with { Bugchecks = 2, MostRecentBugcheck = DateTimeOffset.Now };
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.True(r.StabilityGate);
        Assert.Contains("stability.bugchecks", Ids(r));
        Assert.Contains(r.Findings, f => f.Id == "stability.system-files" && f.Action!.Contains("sfc /scannow"));
    }

    [Fact]
    public void Whea_errors_close_the_gate_but_kernel_power_alone_does_not()
    {
        var whea = Healthy();
        whea.Events = CleanEvents() with { WheaErrors = 1 };
        Assert.True(HealthEngine.Evaluate(whea, Opts).StabilityGate);

        var kp = Healthy();
        kp.Events = CleanEvents() with { UnexpectedShutdowns = 3 };
        var r = HealthEngine.Evaluate(kp, Opts);
        Assert.False(r.StabilityGate);
        Assert.Contains("stability.unexpected-shutdowns", Ids(r));
    }

    [Fact]
    public void Unreadable_event_log_is_reported_not_assumed_clean()
    {
        var inv = Healthy();
        inv.Events = null;
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.Contains("events.unreadable", Ids(r));
        Assert.False(r.StabilityGate);
    }

    [Theory]
    [InlineData("Unhealthy")]
    [InlineData("Warning")]
    public void Failing_drive_is_a_stop(string health)
    {
        var inv = Healthy();
        inv.Disks = [new PhysicalDiskInfo("Old HDD", "HDD", "SATA", 1, health)];
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.True(r.StabilityGate);
        Assert.Equal(Severity.Stop, r.Ordered.First().Severity);
    }

    [Fact]
    public void Smart_predicted_failure_is_a_stop()
    {
        var inv = Healthy();
        inv.Smart = [new SmartStatus(@"SCSI\Disk\0", true)];
        Assert.Contains(HealthEngine.Evaluate(inv, Opts).Findings, f => f.Severity == Severity.Stop);
    }

    [Theory]
    [InlineData(40, null)]
    [InlineData(8, Severity.Warning)]
    [InlineData(3, Severity.Critical)]
    public void Free_space_thresholds(long freePercent, Severity? expected)
    {
        var inv = Healthy();
        inv.Volumes = [new VolumeInfo(@"D:\", null, "NTFS", 100, freePercent)];
        var f = HealthEngine.Evaluate(inv, Opts).Findings.FirstOrDefault(x => x.Id.StartsWith("storage.free"));
        Assert.Equal(expected, f?.Severity);
    }

    [Fact]
    public void Ram_below_part_number_speed_is_flagged_once_per_kit()
    {
        var inv = Healthy();
        inv.Memory = new MemoryInfo(4,
        [
            new MemoryModule("BANK 0", "DIMM_A2", 16L << 30, "Corsair", "CMK32GX4M2E3200C16", 2133, 2133, "DDR4"),
            new MemoryModule("BANK 1", "DIMM_B2", 16L << 30, "Corsair", "CMK32GX4M2E3200C16", 2133, 2133, "DDR4"),
        ]);
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.Single(r.Findings, f => f.Id.StartsWith("memory.below-rated"));
        Assert.Contains("memory.slot-placement", Ids(r));
        Assert.DoesNotContain("memory.mixed-modules", Ids(r));
    }

    [Fact]
    public void Ram_at_rated_speed_is_not_flagged()
    {
        var inv = Healthy();
        inv.Memory = new MemoryInfo(2, [new MemoryModule(null, "DIMM_A1", 16L << 30, null, "F5-6000J3038F16G", 4800, 6000, "DDR5")]);
        Assert.DoesNotContain(HealthEngine.Evaluate(inv, Opts).Findings, f => f.Id.StartsWith("memory.below-rated"));
    }

    [Fact]
    public void Monitor_below_max_refresh_is_flagged_but_59_vs_60_is_not()
    {
        var inv = Healthy();
        inv.Displays =
        [
            new DisplayInfo(@"\\.\DISPLAY1", "Gaming monitor", true, 2560, 1440, 60, 165, 165),
            new DisplayInfo(@"\\.\DISPLAY2", "Office monitor", false, 1920, 1080, 59, 60, 60),
        ];
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.Single(r.Findings, f => f.Id.StartsWith("display.below-max"));
        Assert.Contains("display.mixed-refresh", Ids(r));
    }

    [Fact]
    public void Intel_13th_gen_desktop_gets_microcode_note()
    {
        var inv = Healthy();
        inv.Cpu = new CpuInfo("13th Gen Intel(R) Core(TM) i9-13900K", "GenuineIntel", 24, 32, 3000, true, 1, "0000000029010000", "0x129");
        var f = Assert.Single(HealthEngine.Evaluate(inv, Opts).Findings, x => x.Id == "cpu.intel-vmin-shift");
        Assert.Contains("0x129", f.Detail);
        Assert.Contains("Don't raise voltages", f.Action);
    }

    [Fact]
    public void Amd_multi_ccd_on_high_performance_plan_warns()
    {
        var inv = Healthy();
        inv.Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", "AuthenticAMD", 16, 32, 4200, false, 2, null, null);
        inv.Power = new PowerInfo(Interpret.HighPerformance, "High performance");
        Assert.Contains("cpu.amd-multi-ccd-power-plan", Ids(HealthEngine.Evaluate(inv, Opts)));

        inv.Power = new PowerInfo(Interpret.Balanced, "Balanced");
        Assert.DoesNotContain("cpu.amd-multi-ccd-power-plan", Ids(HealthEngine.Evaluate(inv, Opts)));
    }

    [Fact]
    public void Old_bios_and_gpu_driver_are_info_only_with_vendor_link()
    {
        var inv = Healthy();
        inv.Board = new BoardInfo("ASUSTeK", "ROG STRIX B650E-F", "AMI", "1813", new DateOnly(2023, 1, 1));
        inv.Gpus =
        [
            new GpuInfo("NVIDIA GeForce RTX 3080", "NVIDIA", "31.0.15.1234", new DateOnly(2024, 6, 1), @"PCI\VEN_10DE", true),
            new GpuInfo("Virtual Display", null, "1.0", new DateOnly(2019, 1, 1), @"ROOT\DISPLAY", false),
        ];
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.Equal(Severity.Info, r.Findings.Single(f => f.Id == "firmware.bios-age").Severity);
        var gpu = Assert.Single(r.Findings, f => f.Id.StartsWith("driver.gpu-age"));
        Assert.Equal(Severity.Info, gpu.Severity);
        Assert.NotNull(gpu.Links);
    }

    [Fact]
    public void Windows10_and_unsupported_builds()
    {
        var inv = Healthy();
        inv.Os = inv.Os! with { Build = 19045 };
        Assert.Contains("os.windows10", Ids(HealthEngine.Evaluate(inv, Opts)));
        inv.Os = inv.Os with { Build = 19044 };
        Assert.Contains("os.unsupported-build", Ids(HealthEngine.Evaluate(inv, Opts)));
    }

    [Fact]
    public void Empty_inventory_does_not_throw()
    {
        var r = HealthEngine.Evaluate(new SystemInventory(), Opts);
        Assert.NotNull(r);
        var md = MarkdownReport.Render(new SystemInventory(), r);
        Assert.Contains("unknown", md);
    }

    [Fact]
    public void Deeper_checks_report_devices_driver_resets_disk_errors_and_repeat_crashes()
    {
        var inv = Healthy();
        inv.Events = CleanEvents() with { DisplayDriverResets = 2, DiskErrors = 1, AppCrashes = [new AppCrash("game.exe", 4), new AppCrash("once.exe", 1)] };
        inv.DeviceProblems = [new DeviceProblem("Unknown device", 28)];
        inv.UptimeDays = 12;
        var r = HealthEngine.Evaluate(inv, Opts);
        Assert.False(r.StabilityGate);
        foreach (var id in new[] { "devices.problem", "stability.display-resets", "storage.disk-errors", "stability.app-crashes", "system.uptime" })
            Assert.Contains(id, Ids(r));
        Assert.DoesNotContain("once.exe", r.Findings.Single(f => f.Id == "stability.app-crashes").Detail);
    }
}

public class ReportTests
{
    [Fact]
    public void Gate_banner_appears_first_when_unstable()
    {
        var inv = new SystemInventory { Events = new EventSummary(30, 3, 0, 0, 0, null, []) };
        var md = MarkdownReport.Render(inv, HealthEngine.Evaluate(inv));
        var gate = md.IndexOf("Fix stability before tuning", StringComparison.Ordinal);
        Assert.True(gate > 0);
        Assert.True(gate < md.IndexOf("## Top actions", StringComparison.Ordinal));
    }

    [Fact]
    public void No_gate_banner_when_stable()
    {
        var inv = new SystemInventory { Events = new EventSummary(30, 0, 0, 0, 0, null, []) };
        Assert.DoesNotContain("Fix stability before tuning", MarkdownReport.Render(inv, HealthEngine.Evaluate(inv)));
    }

    [Fact]
    public void Table_cells_escape_pipes_and_newlines()
    {
        var inv = new SystemInventory { StartupEntries = [new StartupEntry("HKCU", "a|b", "line1\nline2")] };
        var md = MarkdownReport.Render(inv, HealthEngine.Evaluate(inv));
        Assert.Contains(@"a\|b", md);
        Assert.Contains("line1<br>line2", md);
    }

    [Fact]
    public void Json_report_uses_string_enums_and_has_schema()
    {
        var inv = new SystemInventory { Events = new EventSummary(30, 1, 0, 0, 0, null, []) };
        var json = Json.Report(inv, HealthEngine.Evaluate(inv));
        Assert.Contains("\"schema\": \"tweaker.report/1\"", json);
        Assert.Contains("\"severity\": \"critical\"", json);
        Assert.Contains("\"stabilityGate\": true", json);
    }
}
