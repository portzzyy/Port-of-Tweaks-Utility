using Tweaker.Core.Health;
using Tweaker.Core.Model;
using Tweaker.Core.Parsing;

namespace Tweaker.Tests;

public class ParseTests
{
    [Theory]
    [InlineData("20231015000000.000000-000", 2023, 10, 15)]
    [InlineData("20240101", 2024, 1, 1)]
    public void CimDate_parses(string input, int y, int m, int d) =>
        Assert.Equal(new DateOnly(y, m, d), Parse.CimDate(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("2023")]
    public void CimDate_unknown_is_null(string? input) => Assert.Null(Parse.CimDate(input));

    [Fact]
    public void IsoDate_parses() => Assert.Equal(new DateOnly(2023, 5, 12), Parse.IsoDate("2023-05-12"));

    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_2684&SUBSYS", null, "NVIDIA")]
    [InlineData(@"PCI\VEN_1002&DEV_744C", null, "AMD")]
    [InlineData(@"PCI\VEN_8086&DEV_A780", null, "Intel")]
    [InlineData(@"ROOT\DISPLAY\0000", "Parsec Virtual Display Adapter", null)]
    [InlineData(null, "NVIDIA GeForce RTX 4090", "NVIDIA")]
    public void GpuVendor(string? pnp, string? name, string? expected) => Assert.Equal(expected, Parse.GpuVendor(pnp, name));

    [Theory]
    [InlineData(new[] { 3 }, null, ChassisKind.Desktop)]
    [InlineData(new[] { 7 }, true, ChassisKind.Desktop)] // tower with a UPS showing as a battery
    [InlineData(new[] { 10 }, true, ChassisKind.Laptop)]
    [InlineData(new[] { 31 }, null, ChassisKind.Laptop)]
    [InlineData(new[] { 1 }, false, ChassisKind.Unknown)]
    [InlineData(new int[0], null, ChassisKind.Unknown)]
    [InlineData(new[] { 2 }, true, ChassisKind.Laptop)]
    public void Chassis(int[] codes, bool? battery, ChassisKind expected) =>
        Assert.Equal(expected, Parse.Chassis(codes, battery).Kind);

    [Theory]
    [InlineData(14, "x", "Ethernet")]
    [InlineData(9, "x", "Wi-Fi")]
    [InlineData(null, "Intel(R) Wi-Fi 6E AX211 160MHz", "Wi-Fi")]
    [InlineData(0, "Realtek PCIe 2.5GbE Family Controller", "Ethernet")]
    [InlineData(null, null, "Other")]
    public void NetworkKind(int? medium, string? desc, string expected) => Assert.Equal(expected, Parse.NetworkKind(medium, desc));

    [Fact]
    public void Microcode_intel_reads_high_dword()
    {
        var (raw, interp) = Parse.Microcode([0, 0, 0, 0, 0x29, 0x01, 0, 0], "GenuineIntel");
        Assert.Equal("0000000029010000", raw);
        Assert.Equal("0x129", interp);
    }

    [Fact]
    public void Microcode_amd_is_not_interpreted()
    {
        var (raw, interp) = Parse.Microcode([1, 2, 3, 4, 0, 0, 0, 0], "AuthenticAMD");
        Assert.NotNull(raw);
        Assert.Null(interp);
    }

    [Fact]
    public void Microcode_absent_is_unknown() => Assert.Equal((null, null), Parse.Microcode(null, "GenuineIntel"));
}

public class MemorySpeedTests
{
    [Theory]
    [InlineData("CMK32GX4M2E3200C16", "DDR4", 3200)]
    [InlineData("F4-3600C16D-32GTZN", "DDR4", 3600)]
    [InlineData("F5-6000J3038F16GX2-TZ5RK", "DDR5", 6000)]
    [InlineData("CMH32GX5M2B6000C30", "DDR5", 6000)]
    [InlineData("KF436C17BB/16", "DDR4", 3600)]
    [InlineData("KF560C36-16", "DDR5", 6000)]
    [InlineData("BL2K16G36C16U4B", "DDR4", 3600)]
    [InlineData("CP2K16G56C46U5", "DDR5", 5600)]
    [InlineData("  F4-3200C16-8GVKB  ", null, 3200)]
    public void Hints_rated_speed(string pn, string? gen, int expected) =>
        Assert.Equal(expected, MemorySpeed.FromPartNumber(pn, gen)?.SpeedMTs);

    [Theory]
    [InlineData("CT16G4DFRA32A", "DDR4")] // Crucial JEDEC module: no speed in a recognised form
    [InlineData("M378A1K43CB2-CTD", "DDR4")]
    [InlineData(null, "DDR4")]
    [InlineData("", "DDR5")]
    public void No_hint_when_unrecognised(string? pn, string? gen) => Assert.Null(MemorySpeed.FromPartNumber(pn, gen));

    [Theory]
    [InlineData(2133, 3200, true)]
    [InlineData(4800, 6000, true)]
    [InlineData(3200, 3200, false)]
    [InlineData(3192, 3200, false)] // rounding tolerance
    [InlineData(6000, 6000, false)]
    public void BelowRated(int configured, int rated, bool expected) => Assert.Equal(expected, MemorySpeed.BelowRated(configured, rated));
}

public class CpuRulesTests
{
    [Theory]
    [InlineData("13th Gen Intel(R) Core(TM) i9-13900K", true)]
    [InlineData("14th Gen Intel(R) Core(TM) i7-14700KF", true)]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13600", true)]
    [InlineData("14th Gen Intel(R) Core(TM) i9-14900HX", false)] // mobile
    [InlineData("13th Gen Intel(R) Core(TM) i7-1365U", false)]   // mobile, also not a 5-digit model
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700H", false)]
    [InlineData("12th Gen Intel(R) Core(TM) i9-12900K", false)]
    [InlineData("Intel(R) Core(TM) Ultra 9 285K", false)]
    [InlineData("AMD Ryzen 9 7950X3D 16-Core Processor", false)]
    [InlineData(null, false)]
    public void Intel13or14Desktop(string? name, bool expected) => Assert.Equal(expected, CpuRules.IsIntel13or14GenDesktop(name));

    [Theory]
    [InlineData(2026, 12, 5, 2024, 12, 5, 24)]
    [InlineData(2026, 12, 5, 2024, 12, 6, 23)]
    [InlineData(2026, 12, 5, 2027, 1, 1, 0)]
    public void MonthsBetween(int ty, int tm, int td, int fy, int fm, int fd, int expected) =>
        Assert.Equal(expected, HealthEngine.MonthsBetween(new DateOnly(fy, fm, fd), new DateOnly(ty, tm, td)));
}
