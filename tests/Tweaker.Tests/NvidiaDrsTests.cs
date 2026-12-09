using Tweaker.Apply;
using Tweaker.Core.Tweaks;
using Xunit;

namespace Tweaker.Tests;

public class NvidiaDrsTests
{
    private static readonly TweakCatalog Catalog = TweakCatalog.LoadEmbedded();

    [Fact]
    public void Every_nvidia_setting_reads_without_error_or_reports_no_driver()
    {
        // Read-only: on a PC with an NVIDIA driver this talks to NVAPI; elsewhere the provider says "not supported".
        var p = new NvidiaDrsProvider();
        foreach (var t in Catalog.Applicable.Where(t => t.Provider == "nvidia.drs"))
        {
            try
            {
                var v = p.Read(t, TweakTarget.System);
                Assert.False(string.IsNullOrWhiteSpace(p.Describe(t, v)));
            }
            catch (NotSupportedException) { /* no NVIDIA driver on this machine */ }
        }
    }

    [Fact]
    public void Shader_cache_counts_as_already_on_when_the_driver_default_applies()
    {
        var t = Catalog.Find("nvidia.shader-cache-on")!;
        Assert.Equal(SettingValue.Absent, new NvidiaDrsProvider().Desired(t, TweakTarget.System, SettingValue.Absent));
        var pstate = Catalog.Find("nvidia.power-max-performance")!;
        Assert.Equal(SettingValue.Of("1"), new NvidiaDrsProvider().Desired(pstate, TweakTarget.System, SettingValue.Absent));
    }
}
