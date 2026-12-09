using Tweaker.Apply;
using Tweaker.Core.Tweaks;
using Xunit;

namespace Tweaker.Tests;

public class NetworkTests
{
    [Theory]
    [InlineData("auto", "auto")]
    [InlineData("1.1.1.1, 1.0.0.1", "1.1.1.1,1.0.0.1")]
    [InlineData("8.8.8.8", "8.8.8.8")]
    [InlineData("1.1.1.1,1.0.0.1,9.9.9.9", null)]   // at most two
    [InlineData("2606:4700::1111", null)]           // IPv6 isn't accepted here
    [InlineData("1.1.1", null)]
    [InlineData("1.1.1.1'; Remove-Item C:", null)]
    public void Dns_input_is_validated(string input, string? expected) => Assert.Equal(expected, NetIds.NormalizeDns(input));

    [Fact]
    public void Adapter_option_targets_round_trip_and_refuse_identity_options()
    {
        var id = NetIds.PropertyTarget("Ethernet", "*InterruptModeration");
        Assert.Equal(("Ethernet", "*InterruptModeration"), NetIds.ParsePropertyTarget(id));
        Assert.Equal(("Wi-Fi 5", "RoamNeedIndicateTh"), NetIds.ParsePropertyTarget("Wi-Fi 5|RoamNeedIndicateTh"));
        Assert.Throws<InvalidOperationException>(() => NetIds.ParsePropertyTarget("Ethernet|NetworkAddress"));
        Assert.Throws<InvalidOperationException>(() => NetIds.ParsePropertyTarget("Eth'; x|*EEE"));
    }

    [Fact]
    public void Repair_jobs_run_only_fixed_commands()
    {
        Assert.Equal("ipconfig /flushdns", new NetworkRepairAction("flushdns").Describe());
        Assert.Contains("netsh winsock reset", new NetworkRepairAction("reset").Describe());
        Assert.Throws<InvalidOperationException>(() => new NetworkRepairAction("format c:").Describe());
    }

    [Fact]
    public void Tcp_provider_refuses_unknown_values()
    {
        var t = TweakCatalog.LoadEmbedded().Find("network.autotuning-normal")!;
        Assert.Throws<InvalidOperationException>(() => new TcpGlobalProvider().Write(t, TweakTarget.System, SettingValue.Of("normal & del x")));
    }

    [Fact]
    public void Tcp_options_read_without_error()
    {
        var cat = TweakCatalog.LoadEmbedded();
        var p = new TcpGlobalProvider();
        foreach (var t in cat.Applicable.Where(t => t.Provider == "tcp.global"))
            Assert.False(string.IsNullOrWhiteSpace(p.Read(t, TweakTarget.System).Value), t.Id);
    }

    [Theory]
    [InlineData("192.168.1.50", "24", "192.168.1.1", "192.168.1.50/24/192.168.1.1")]
    [InlineData("192.168.1.50", "255.255.255.0", "192.168.1.1", "192.168.1.50/24/192.168.1.1")]
    [InlineData("10.0.0.20", "/16", "10.0.0.1", "10.0.0.20/16/10.0.0.1")]
    [InlineData("192.168.1.50", "24", "192.168.2.1", null)]    // gateway in another subnet
    [InlineData("192.168.1.255", "24", "192.168.1.1", null)]   // broadcast
    [InlineData("192.168.1.0", "24", "192.168.1.1", null)]     // network address
    [InlineData("192.168.1.1", "24", "192.168.1.1", null)]     // same as gateway
    [InlineData("192.168.1.50", "255.0.255.0", "192.168.1.1", null)] // not a real mask
    [InlineData("192.168.1.50'; x", "24", "192.168.1.1", null)]
    public void Static_ip_is_validated(string ip, string mask, string gw, string? expected) =>
        Assert.Equal(expected, NetIds.NormalizeStaticIp(ip, mask, gw).Value);
}
