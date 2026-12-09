using Tweaker.Apply;
using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;
using Xunit;

namespace Tweaker.Tests;

public class DeviceAndFirmwareTests
{
    [Theory]
    [InlineData(34359738368L, true)]   // 32 GB window: Resizable BAR on
    [InlineData(1073741824L, true)]
    [InlineData(268435456L, false)]    // 256 MB: off
    [InlineData(536870912L, null)]     // 512 MB: can't tell
    public void Resizable_bar_is_read_from_the_window_size(long bytes, bool? expected) =>
        Assert.Equal(expected, new GpuBar("gpu", bytes, 24L << 30).ResizableBarOn);

    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_2684&SUBSYS_51031462&REV_A1\4&1BABDF5B&0&0009", true)]
    [InlineData(@"PCI\VEN_10DE&DEV_2684\..\..\Services", false)]
    [InlineData(@"USB\VID_0B05&PID_1B9B\9&10574C6A", false)]
    [InlineData(@"PCI\VEN_10DE&DEV_2684&SUBSYS_51031462&REV_A1\4&1BABDF5B&0&0009\Device Parameters", false)]
    public void Only_real_pci_instance_ids_are_accepted(string id, bool ok) => Assert.Equal(ok, PciIds.IsValid(id));

    [Fact]
    public void Affinity_and_priority_labels_read_the_registry_values()
    {
        Assert.Equal("Windows decides", InterruptAffinityProvider.Label(null, null));
        Assert.Equal("CPU 2", InterruptAffinityProvider.Label(4, 0b100));
        Assert.Equal("CPUs 0, 3", InterruptAffinityProvider.Label(4, 0b1001));
        Assert.Equal("High", InterruptPriorityProvider.Label(3));
        Assert.Equal("Default", InterruptPriorityProvider.Label(null));
    }

    [Fact]
    public void Boot_storage_usb_security_and_graphics_are_never_turned_off()
    {
        foreach (var cls in new[] { "SCSIAdapter", "HDC", "USB", "SecurityDevices", "Display", "System" })
            Assert.False(new PciDevice(@"PCI\VEN_10EC&DEV_8126\4&1", "n", cls, true, null, null, null, null, null).CanDisable, cls);
        Assert.True(new PciDevice(@"PCI\VEN_10EC&DEV_8126\4&1", "n", "Net", true, null, null, null, null, null).CanDisable);
        Assert.True(new PciDevice(@"PCI\VEN_10EC&DEV_8126\4&1", "n", "MEDIA", true, null, null, null, null, null).CanDisable);
    }
}
