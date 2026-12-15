using Tweaker.Apply;
using Tweaker.Core.Tweaks;
using Xunit;

namespace Tweaker.Tests;

public class TweakSectionTests
{
    private static readonly TweakCatalog Catalog = TweakCatalog.LoadEmbedded();
    private static readonly string[] Sections = ["windows", "gpu", "power", "storage", "network", "devices", "services", "timers", "browser", "registry_kernel", "privacy", "repair", "debloat"];

    [Fact]
    public void Every_tweak_on_the_tweaks_page_has_a_tab_and_says_where_it_lives_in_windows()
    {
        foreach (var t in Catalog.Applicable.Where(t => t.Target is not ("startup" or "hosts" or "appx" or "pcidevice" or "netprop" or "netdns" or "netip")))
        {
            Assert.True(Sections.Contains(t.Section), $"{t.Id}: section '{t.Section}'");
            Assert.False(string.IsNullOrWhiteSpace(t.Where), $"{t.Id}: no 'where'");
        }
    }

    [Fact]
    public void Open_targets_are_only_the_kinds_the_window_launches()
    {
        foreach (var t in Catalog.Applicable.Where(t => t.Open.Length > 0))
            Assert.True(t.Open.StartsWith("ms-settings:") || t.Open.EndsWith(".cpl") || t.Open is "devmgmt.msc" or "services.msc" or "control.exe folders" or "windowsdefender://threatsettings"
                        || t.Open.StartsWith("regedit:HKEY_"), $"{t.Id}: '{t.Open}'");
    }

    [Fact]
    public void Kernel_tab_only_resets_to_defaults_and_never_sets_pack_values()
    {
        var kernel = Catalog.Applicable.Where(t => t.Section == "registry_kernel" && t.Provider == "registry.reset").ToList();
        Assert.NotEmpty(kernel);
        Assert.All(Catalog.Applicable.Where(t => t.Section == "registry_kernel"), t => Assert.False(t.Recommend));
        var values = kernel.SelectMany(RegistryValueList.For).ToList();
        Assert.Equal(values.Count, values.Select(v => v.Id).Distinct().Count());
        Assert.Contains(values, v => v.Name == "Win32PrioritySeparation" && v.Default == 2);
        
        Assert.DoesNotContain(values, v => v.Name == "NetworkThrottlingIndex"); // lives on the Network tab
    }

    [Fact]
    public void Reset_provider_refuses_values_that_are_not_on_the_list()
    {
        var t = Catalog.Applicable.First(t => t.Provider == "registry.reset");
        var p = new RegistryResetProvider();
        Assert.Throws<InvalidOperationException>(() => p.Read(t, new TweakTarget(@"HKLM|SYSTEM\CurrentControlSet\Services\WinDefend|Start", "")));
    }

    [Fact]
    public void Boot_option_provider_only_changes_listed_options()
    {
        var bad = new TweakDefinition { Id = "x", Args = System.Text.Json.JsonDocument.Parse("{\"option\":\"testsigning\"}").RootElement };
        Assert.Throws<InvalidOperationException>(() => new BcdOptionProvider().Write(bad, TweakTarget.System, SettingValue.Of("yes")));
    }

    [Fact]
    public void Power_settings_use_well_formed_guids()
    {
        foreach (var t in Catalog.Applicable.Where(t => t.Provider == "power.setting"))
        {
            Assert.Matches("^[0-9a-f-]{36}$", t.ArgString("subgroup") ?? "");
            Assert.Matches("^[0-9a-f-]{36}$", t.ArgString("setting") ?? "");
            Assert.NotNull(t.ArgInt("value"));
        }
    }
}

public class Rule6OverrideTests
{
    [Fact]
    public void Only_the_overrides_the_user_asked_for_are_exempt_from_rule_6()
    {
        Assert.Equal(new HashSet<string> { "update.automatic-updates-off", "security.realtime-protection-off", "update.services-off", "update.exclude-drivers", "update.no-auto-reboot", "security.smartscreen-off", "security.cloud-protection-off", "security.uac-never-notify", "security.memory-integrity-off" }, TweakCatalog.UserOverrides);
        var bad = new TweakCatalog { Tweaks = [new TweakDefinition { Id = "security.secureboot-off", Kind = TweakKind.Setting, Provider = "registry.dword", Title = "x", Source = "x" }] };
        Assert.Contains(TweakCatalog.Validate(bad), e => e.Contains("rule 6"));
    }

    [Fact]
    public void Anti_cheat_and_core_services_can_never_be_listed()
    {
        var t = new TweakDefinition
        {
            Id = "s", Args = System.Text.Json.JsonDocument.Parse(
                "{\"services\":[{\"name\":\"vgc\"},{\"name\":\"EasyAntiCheat\"},{\"name\":\"WinDefend\"},{\"name\":\"RpcSs\"},{\"name\":\"DiagTrack\"},{\"name\":\"bad name;\"}]}").RootElement,
        };
        Assert.Equal(["DiagTrack"], ServiceList.For(t).Select(s => s.Name).ToArray());
    }

    [Fact]
    public void Shipped_service_list_contains_no_protected_service()
    {
        var t = TweakCatalog.LoadEmbedded().Find("services.disable")!;
        var listed = ServiceList.For(t);
        Assert.True(listed.Count >= 15);
        Assert.DoesNotContain(listed, s => TweakCatalog.IsForbidden(s.Name) || ServiceList.NeverTouch.Contains(s.Name));
    }
}
