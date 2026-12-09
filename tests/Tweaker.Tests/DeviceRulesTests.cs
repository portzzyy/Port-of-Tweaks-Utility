using Tweaker.Core.Tweaks;
using Xunit;

namespace Tweaker.Tests;

public class DeviceRulesTests
{
    [Theory]
    [InlineData(@"ACPI\PNP0103\2&DABA3FF&0", "System", true)]        // HPET
    [InlineData(@"ACPI\PNP0800\4&11544EA4&0", "System", true)]       // System speaker
    [InlineData(@"ROOT\VDRVROOT\0000", "System", true)]
    [InlineData(@"ACPI\PNP0100\4&11544EA4&0", "System", false)]      // System timer
    [InlineData(@"ACPI\PNP0000\4&11544EA4&0", "System", false)]      // Interrupt controller
    [InlineData(@"ROOT\VID\0000", "System", false)]                  // Hyper-V (VBS)
    [InlineData(@"USB\VID_046D&PID_C547\1", "HIDClass", false)]      // keyboard/mouse
    [InlineData(@"USB\VID_0B05&PID_1B9B&MI_00\9&10574C6A&0&0000", "MEDIA", true)]
    [InlineData(@"BTH\MS_BTHPAN\7&1", "Net", true)]
    [InlineData(@"ACPI\MSFT0101\1", "SecurityDevices", false)]       // TPM
    [InlineData(@"ROOT\..\x", "Net", false)]
    public void Only_safe_devices_can_be_turned_off(string id, string cls, bool expected) =>
        Assert.Equal(expected, DeviceRules.CanDisable(id, cls));

    [Fact]
    public void Hpet_has_an_honest_note() =>
        Assert.Contains("LatencyMon", DeviceRules.Note(@"ACPI\PNP0103\2&DABA3FF&0", "System"));
}
