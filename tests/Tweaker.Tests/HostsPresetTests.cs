using Tweaker.Core.Hosts;
using Xunit;

namespace Tweaker.Tests;

public class HostsPresetTests
{
    [Fact]
    public void Adds_only_missing_hosts_and_is_idempotent()
    {
        var start = "127.0.0.1\tlocalhost\r\n0.0.0.0\ttelemetry.microsoft.com\r\n";
        var (once, added) = HostsPresets.Apply(start, HostsPresets.WindowsTelemetry);
        Assert.Equal(HostsPresets.WindowsTelemetry.Count - 1, added);
        var (_, again) = HostsPresets.Apply(once, HostsPresets.WindowsTelemetry);
        Assert.Equal(0, again);
    }

    [Fact]
    public void Preset_never_names_update_defender_or_store_servers()
    {
        foreach (var h in HostsPresets.WindowsTelemetry)
            Assert.Null(HostsFile.Warning(h));
    }
}
