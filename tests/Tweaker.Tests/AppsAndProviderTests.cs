using Tweaker.Core.Model;
using System.Text.Json;
using Tweaker.Apply;
using Tweaker.Core.Apps;
using Tweaker.Core.Tweaks;

namespace Tweaker.Tests;

public class AppCatalogTests
{
    [Fact]
    public void App_list_loads_with_safe_unique_ids()
    {
        var apps = AppCatalog.Load();
        Assert.True(apps.Count >= 30);
        Assert.All(apps, a => Assert.True(AppCatalog.IsSafeId(a.Id), a.Id));
        Assert.Contains(apps, a => a.Id == "Valve.Steam");
    }

    [Theory]
    [InlineData("Valve.Steam", true)]
    [InlineData("Microsoft.VCRedist.2015+.x64", true)]
    [InlineData("evil; rm -rf", false)]
    [InlineData("--source", false)]
    [InlineData("", false)]
    public void Ids_with_shell_or_flag_characters_are_rejected(string id, bool ok) => Assert.Equal(ok, AppCatalog.IsSafeId(id));

    [Fact]
    public void Winget_refuses_ids_not_on_the_list()
    {
        var w = new Winget(AppCatalog.Load());
        Assert.Throws<InvalidOperationException>(() => w.Install("Some.RandomApp", _ => { }));
    }

    [Theory]
    [InlineData("  ██████████▒▒▒▒  40%", null)]
    [InlineData("-", null)]
    [InlineData("----------", null)]
    [InlineData("Successfully installed", "Successfully installed")]
    [InlineData("Downloading https://example/setup.exe\r  Starting package install...", "Starting package install...")]
    public void Progress_noise_is_filtered(string raw, string? expected) => Assert.Equal(expected, AppCatalog.CleanOutputLine(raw));
}

public class NewProviderTests
{
    private static TweakDefinition Def(string args) => new() { Id = "t", Args = JsonDocument.Parse(args).RootElement };

    [Fact]
    public void Kv_string_changes_only_its_own_entry()
    {
        var p = new RegistryKvStringProvider();
        var t = Def("""{ "entry": "SwapEffectUpgradeEnable", "value": "1" }""");
        Assert.Equal("AutoHDREnable=1;SwapEffectUpgradeEnable=1;",
            p.Desired(t, TweakTarget.System, SettingValue.Of("AutoHDREnable=1;")).Value);
        Assert.Equal("SwapEffectUpgradeEnable=1;AutoHDREnable=1;",
            p.Desired(t, TweakTarget.System, SettingValue.Of("SwapEffectUpgradeEnable=0;AutoHDREnable=1;")).Value);
        var already = SettingValue.Of("SwapEffectUpgradeEnable=1;");
        Assert.Equal(already, p.Desired(t, TweakTarget.System, already));
        Assert.Equal("SwapEffectUpgradeEnable=1;", p.Desired(t, TweakTarget.System, SettingValue.Absent).Value);
    }

    [Fact]
    public void Multi_value_desired_lists_every_value()
    {
        var p = new RegistryMultiProvider();
        var t = Def("""{ "values": { "A": 0, "B": 0 }, "applied_label": "Off" }""");
        var desired = p.Desired(t, TweakTarget.System, SettingValue.Absent);
        Assert.Equal("A=0;B=0", desired.Value);
        Assert.Equal("Off", p.Describe(t, desired));
    }

    [Fact]
    public void Multi_value_null_deletes_the_value_and_undo_puts_it_back()
    {
        const string key = @"Software\PortOfTweaksTests\MultiDelete";
        var p = new RegistryMultiProvider();
        var t = Def("""{ "hive": "HKCU", "key": "Software\\PortOfTweaksTests\\MultiDelete", "values": { "Sub\\Pri": null } }""");
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key + @"\Sub")) k.SetValue("Pri", 35);
            var before = p.Read(t, TweakTarget.System);
            var desired = p.Desired(t, TweakTarget.System, before);
            p.Write(t, TweakTarget.System, desired);
            Assert.Equal(desired, p.Read(t, TweakTarget.System));
            p.Write(t, TweakTarget.System, before);
            Assert.Equal(before, p.Read(t, TweakTarget.System));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\PortOfTweaksTests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Multi_value_with_existing_keys_only_leaves_a_missing_key_alone()
    {
        var p = new RegistryMultiProvider();
        var t = Def("""{ "hive": "HKCU", "key": "Software\\PortOfTweaksTests\\NoSuchKey", "existing_keys_only": true, "values": { "Sub\\CPU": "x" } }""");
        Assert.Equal("Sub\\CPU=-", p.Desired(t, TweakTarget.System, SettingValue.Absent).Value);
    }

    [Fact]
    public void Multi_value_threads_means_the_logical_processor_count()
    {
        var p = new RegistryMultiProvider();
        var t = Def("""{ "hive": "HKCU", "key": "Software\\PortOfTweaksTests", "values": { "Workers": "{threads}" } }""");
        Assert.Equal($"Workers={Environment.ProcessorCount}", p.Desired(t, TweakTarget.System, SettingValue.Absent).Value);
    }

    [Fact]
    public void Multi_value_driver_key_round_trips_binary_and_other_types()
    {
        var p = new RegistryMultiProvider();
        var t = Def("""{ "hive": "HKCU", "key": "Software\\PortOfTweaksTests\\{gpu}", "values": { "Queue": "hex:31,00", "Mode": 0 } }""");
        var card = new TweakTarget("0001", "card");
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\PortOfTweaksTests\0001"))
                k.SetValue("Mode", "old text", Microsoft.Win32.RegistryValueKind.String);
            var before = p.Read(t, card);
            Assert.Equal("Queue=-;Mode=sz:old text", before.Value);
            p.Write(t, card, p.Desired(t, card, before));
            Assert.Equal(p.Desired(t, card, before), p.Read(t, card));
            p.Write(t, card, before);
            Assert.Equal(before, p.Read(t, card));
            Assert.Throws<InvalidDataException>(() => p.Read(t, new TweakTarget("..\\x", "bad")));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\PortOfTweaksTests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Protected_area_check_skips_only_the_amd_runtime_power_value()
    {
        Assert.False(TweakCatalog.IsForbidden("PP_RTPMComputeF1Latency"));
        Assert.True(TweakCatalog.IsForbidden("TPM"));
        Assert.True(TweakCatalog.IsForbidden("PP_RTPMComputeF1Latency TPM"));
    }

    [Fact]
    public void String_provider_uses_labels()
    {
        var p = new RegistryStringProvider();
        var t = Def("""{ "name": "Flags", "value": "506", "labels": { "506": "Shortcut off", "510": "Shortcut on" } }""");
        Assert.Equal("Shortcut off", p.Describe(t, SettingValue.Of("506")));
        Assert.Equal("Flags = 999", p.Describe(t, SettingValue.Of("999")));
    }

    [Fact]
    public void Sticky_keys_clears_only_the_hotkey_bit()
    {
        var p = new RegistryStringProvider();
        var t = Def("""{ "name": "Flags", "clear_bit": 4, "absent_default": 510, "off_label": "Off", "on_label": "On" }""");
        Assert.Equal("506", p.Desired(t, TweakTarget.System, SettingValue.Of("510")).Value);
        Assert.Equal("506", p.Desired(t, TweakTarget.System, SettingValue.Absent).Value);
        var alreadyOff = SettingValue.Of("2");
        Assert.Equal(alreadyOff, p.Desired(t, TweakTarget.System, alreadyOff));
        Assert.Equal("Off", p.Describe(t, alreadyOff));
        Assert.Equal("On", p.Describe(t, SettingValue.Of("510")));
    }

    [Fact]
    public void Appx_provider_refuses_protected_apps_and_unsafe_names()
    {
        var p = new AppxPackageProvider();
        Assert.Throws<InvalidOperationException>(() => p.Read(new TweakDefinition { Id = "d" }, new TweakTarget("Microsoft.WindowsStore", "")));
        Assert.Throws<InvalidOperationException>(() => p.Read(new TweakDefinition { Id = "d" }, new TweakTarget("x'; Remove-Item C:\\", "")));
        Assert.Throws<InvalidOperationException>(() => p.Read(new TweakDefinition { Id = "d" }, new TweakTarget("Microsoft.Windows.StartMenuExperienceHost", "")));
        Assert.Throws<InvalidOperationException>(() => p.Read(new TweakDefinition { Id = "d" }, new TweakTarget("Microsoft.VCLibs.140.00", "")));
    }

    [Theory]
    [InlineData("SpotifyAB.SpotifyMusic", false, false, true)]
    [InlineData("Microsoft.BingNews", false, false, true)]
    [InlineData("Microsoft.WindowsStore", false, false, false)]
    [InlineData("Microsoft.XboxGamingOverlay", false, false, false)]
    [InlineData("Microsoft.SecHealthUI", false, false, false)]
    [InlineData("Microsoft.Windows.ShellExperienceHost", false, false, false)]
    [InlineData("Microsoft.NET.Native.Framework.2.2", false, false, false)]
    [InlineData("Microsoft.ApplicationCompatibilityEnhancements", false, false, false)]
    [InlineData("SomeVendor.SomeApp", true, false, false)]   // Windows says NonRemovable
    [InlineData("SomeVendor.OtherApp", false, true, false)]  // system-signed
    public void Store_app_removal_rules(string name, bool nonRemovable, bool system, bool expected) =>
        Assert.Equal(expected, TweakCatalog.IsRemovableApp(new InstalledApp(name, name + "_1.0_x64__abc", null, NonRemovable: nonRemovable, IsSystem: system)));

    [Fact]
    public void Debloat_list_never_contains_protected_apps()
    {
        var list = TweakCatalog.LoadDebloatList();
        Assert.NotEmpty(list);
        Assert.All(TweakCatalog.NeverRemove, n => Assert.False(list.ContainsKey(n), n));
    }
}
