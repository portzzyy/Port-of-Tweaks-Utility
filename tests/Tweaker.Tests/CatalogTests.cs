using Tweaker.Core.Model;
using Tweaker.Core.Tweaks;

namespace Tweaker.Tests;

public class CatalogTests
{
    private static readonly TweakCatalog Catalog = TweakCatalog.LoadEmbedded();

    [Fact]
    public void Policy_keys_are_written_with_administrator_rights()
    {
        // A non-elevated process can only read HKCU\...\Policies, so without this the switch fails.
        var wrong = Tweaker.Core.Tweaks.TweakCatalog.LoadEmbedded().Tweaks
            .Where(t => t.Provider.StartsWith("registry.") && t.Provider != "registry.reset" && !t.RequiresAdmin
                        && t.Args.GetRawText().Contains(@"\\Policies\\", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Id);
        Assert.Empty(wrong);
    }

    [Fact]
    public void Embedded_catalog_is_valid() => Assert.Empty(TweakCatalog.Validate(Catalog));

    [Fact]
    public void Every_entry_has_evidence_risk_and_source_and_settings_have_verify_and_revert()
    {
        Assert.NotEmpty(Catalog.Tweaks);
        Assert.All(Catalog.Tweaks, t =>
        {
            Assert.InRange(t.Risk, 0, 3);
            Assert.False(string.IsNullOrWhiteSpace(t.Source), t.Id);
            Assert.DoesNotContain("needs_verification", t.Source);
            if (t.IsApplicable)
            {
                Assert.False(string.IsNullOrWhiteSpace(t.Verify), t.Id);
                Assert.False(string.IsNullOrWhiteSpace(t.Revert), t.Id);
                Assert.False(string.IsNullOrWhiteSpace(t.Test), t.Id);
            }
            else Assert.NotEmpty(t.Steps);
        });
    }

    [Fact]
    public void Only_risk_zero_can_be_applied_and_every_risk_level_has_guidance()
    {
        Assert.All(Catalog.Applicable, t => Assert.Equal(0, t.Risk));
        foreach (var risk in new[] { 1, 2, 3 })
            Assert.Contains(Catalog.Guides, g => g.Risk == risk);
    }

    [Fact]
    public void Spec_seed_items_are_covered()
    {
        string[] expected =
        [
            "mouse.disable-acceleration", "mouse.default-speed", "display.max-refresh", "power.balanced-for-amd-multi-ccd",
            "windows.game-mode-on", "graphics.hags", "network.disable-eee", "startup.disable-entry", "cache.clear-shader",
            "guide.frame-cap-vrr", "guide.usb-polling", "guide.overlays", "guide.xmp-expo", "guide.rebar", "guide.memory-slots",
            "guide.fan-curves", "guide.clear-cmos", "guide.amd-pbo-co", "guide.ram-timings", "guide.gpu-undervolt",
            "guide.bios-update", "guide.intel-vmin", "guide.laptop-performance", "guide.drivers",
        ];
        foreach (var id in expected) Assert.NotNull(Catalog.Find(id));
    }

    [Fact]
    public void Every_provider_exists()
    {
        var settings = Tweaker.Apply.ProviderRegistry.Create();
        var actions = Tweaker.Apply.ProviderRegistry.CreateActions();
        Assert.All(Catalog.Applicable, t =>
            Assert.True(t.Kind == TweakKind.Action ? actions.ContainsKey(t.Provider) : settings.ContainsKey(t.Provider), t.Provider));
    }

    [Fact]
    public void Myths_load_and_cover_the_spec_list()
    {
        var myths = TweakCatalog.LoadMyths();
        Assert.True(myths.Count >= 10);
        foreach (var topic in new[] { "DNS", "timer resolution", "Registry cleaners", "Secure Boot", "CPU cores", "Intel 13th/14th", "Debloating" })
            Assert.Contains(myths, m => m.Title.Contains(topic, StringComparison.OrdinalIgnoreCase));
        Assert.All(myths, m => Assert.False(string.IsNullOrWhiteSpace(m.Why)));
    }

    [Theory]
    [InlineData("{\"hive\":\"HKLM\",\"key\":\"SOFTWARE\\\\Policies\\\\Microsoft\\\\Windows Defender\",\"name\":\"DisableAntiSpyware\",\"value\":1}")]
    [InlineData("{\"hive\":\"HKLM\",\"key\":\"SOFTWARE\\\\Policies\\\\Microsoft\\\\Windows\\\\WindowsUpdate\\\\AU\",\"name\":\"NoAutoUpdate\",\"value\":1}")]
    [InlineData("{\"hive\":\"HKLM\",\"key\":\"SYSTEM\\\\CurrentControlSet\\\\Control\\\\DeviceGuard\",\"name\":\"EnableVirtualizationBasedSecurity\",\"value\":0}")]
    [InlineData("{\"hive\":\"HKLM\",\"key\":\"SYSTEM\\\\CurrentControlSet\\\\Control\\\\Session Manager\\\\Memory Management\",\"name\":\"FeatureSettingsOverride\",\"value\":3}")]
    [InlineData("{\"hive\":\"HKLM\",\"key\":\"SOFTWARE\\\\Microsoft\\\\Windows\\\\CurrentVersion\\\\Policies\\\\System\",\"name\":\"EnableLUA\",\"value\":0}")]
    [InlineData("{\"service\":\"vgc\",\"start\":4}")]
    public void Spec_rule_6_areas_are_rejected(string args)
    {
        var json = $$"""
            { "version": 1, "tweaks": [ {
              "id": "evil", "title": "t", "description": "d", "evidence": "documented", "risk": 0,
              "applies_when": ["always"], "provider": "registry.dword", "args": {{args}},
              "read": "r", "apply": "a", "verify": "v", "revert": "u", "test": "t", "source": "s" } ] }
            """;
        var ex = Assert.Throws<InvalidDataException>(() => TweakCatalog.Parse(json));
        Assert.Contains("rule 6", ex.Message);
    }

    [Fact]
    public void Entry_without_a_real_source_is_rejected()
    {
        const string json = """
            { "version": 1, "tweaks": [ {
              "id": "x", "title": "t", "description": "d", "evidence": "documented", "risk": 0,
              "applies_when": ["always"], "provider": "mouse.speed", "args": {},
              "read": "r", "apply": "a", "verify": "v", "revert": "u", "test": "t", "source": "needs_verification" } ] }
            """;
        Assert.Throws<InvalidDataException>(() => TweakCatalog.Parse(json));
    }

    [Fact]
    public void Applicable_entry_above_risk_zero_is_rejected()
    {
        const string json = """
            { "version": 1, "tweaks": [ {
              "id": "x", "kind": "setting", "title": "t", "description": "d", "evidence": "documented", "risk": 2,
              "applies_when": ["always"], "provider": "mouse.speed", "args": {},
              "read": "r", "apply": "a", "verify": "v", "revert": "u", "test": "t", "source": "s" } ] }
            """;
        Assert.Throws<InvalidDataException>(() => TweakCatalog.Parse(json));
    }

    [Fact]
    public void Anecdotal_entry_must_be_optional()
    {
        const string json = """
            { "version": 1, "tweaks": [ {
              "id": "x", "title": "t", "description": "d", "evidence": "anecdotal", "risk": 0,
              "applies_when": ["always"], "provider": "mouse.speed", "args": {},
              "read": "r", "apply": "a", "verify": "v", "revert": "u", "test": "t", "source": "s" } ] }
            """;
        Assert.Throws<InvalidDataException>(() => TweakCatalog.Parse(json));
    }

    [Fact]
    public void Unknown_condition_is_rejected()
    {
        const string json = """
            { "version": 1, "tweaks": [ {
              "id": "x", "title": "t", "description": "d", "evidence": "documented", "risk": 0,
              "applies_when": ["moon.full"], "provider": "mouse.speed", "args": {},
              "read": "r", "apply": "a", "verify": "v", "revert": "u", "test": "t", "source": "s" } ] }
            """;
        Assert.Throws<InvalidDataException>(() => TweakCatalog.Parse(json));
    }
}

public class ConditionTests
{
    private static TweakDefinition Def(params string[] applies) => new() { Id = "t", AppliesWhen = [.. applies] };

    [Fact]
    public void Display_condition_is_per_monitor()
    {
        var inv = new SystemInventory
        {
            Displays =
            [
                new DisplayInfo(@"\\.\DISPLAY1", "Fast", true, 2560, 1440, 60, 165, 165),
                new DisplayInfo(@"\\.\DISPLAY2", "Office", false, 1920, 1080, 59, 60, 60),
            ],
        };
        var def = new TweakDefinition { Id = "d", Target = "display", AppliesWhen = ["display.below_max_refresh"] };
        var targets = Conditions.Targets(def, inv);
        Assert.Equal(2, targets.Count);
        Assert.True(Conditions.Check(def, inv, targets[0]).Applies);
        Assert.False(Conditions.Check(def, inv, targets[1]).Applies);
    }

    [Fact]
    public void Amd_power_plan_needs_two_ccds_and_a_high_plan()
    {
        var def = Def("cpu.amd_multi_ccd", "power.high_or_ultimate");
        var inv = new SystemInventory
        {
            Cpu = new CpuInfo("AMD Ryzen 9 7950X3D", "AuthenticAMD", 16, 32, 4200, false, 2, null, null),
            Power = new PowerInfo(Tweaker.Core.Health.Interpret.HighPerformance, "High performance"),
        };
        Assert.True(Conditions.Check(def, inv, TweakTarget.System).Applies);

        inv.Cpu = inv.Cpu with { L3CacheDomains = 1 };
        var (applies, reason) = Conditions.Check(def, inv, TweakTarget.System);
        Assert.False(applies);
        Assert.Contains("two CCDs", reason);
    }

    [Fact]
    public void Startup_targets_skip_security_and_anti_cheat_entries()
    {
        var inv = new SystemInventory
        {
            StartupEntries =
            [
                new StartupEntry("Registry · all users", "SecurityHealth", @"C:\WINDOWS\system32\SecurityHealthSystray.exe"),
                new StartupEntry("Registry · all users", "Riot Vanguard", @"C:\Program Files\Riot Vanguard\vgtray.exe"),
                new StartupEntry("Registry · just you", "Discord", @"C:\Users\me\AppData\Local\Discord\Update.exe"),
                new StartupEntry("Startup folder · just you", "Notes", @"C:\Users\me\Startup\Notes.lnk"),
            ],
        };
        var targets = Conditions.Targets(new TweakDefinition { Id = "s", Target = "startup" }, inv);
        Assert.Equal(["HKCU|Run|Discord", "HKCU|StartupFolder|Notes.lnk"], targets.Select(t => t.Id));
    }

    [Fact]
    public void Laptop_and_pc_sections_see_different_guides()
    {
        var catalog = TweakCatalog.LoadEmbedded();
        var desktop = new SystemInventory { Chassis = new ChassisInfo(ChassisKind.Desktop, [3], false, "test") };
        var laptop = desktop.AsChassis(ChassisKind.Laptop);
        bool Shows(string id, SystemInventory inv) => Conditions.Check(catalog.Find(id)!, inv, TweakTarget.System).Applies;

        Assert.True(Shows("guide.laptop-performance", laptop));
        Assert.False(Shows("guide.laptop-performance", desktop));
        Assert.True(Shows("guide.rebar", desktop));
        Assert.False(Shows("guide.rebar", laptop));
        Assert.Equal(ChassisKind.Desktop, desktop.Chassis!.Kind); // the original isn't changed
    }

    [Fact]
    public void Xmp_guide_shows_only_when_ram_is_below_rated()
    {
        var def = Def("memory.below_rated");
        var slow = new SystemInventory { Memory = new MemoryInfo(4, [new MemoryModule("A", "DIMM 1", 16L << 30, null, "F5-6000J3038F16G", 4800, 4800, "DDR5")]) };
        var fast = new SystemInventory { Memory = new MemoryInfo(4, [new MemoryModule("A", "DIMM 1", 16L << 30, null, "F5-6000J3038F16G", 4800, 6000, "DDR5")]) };
        Assert.True(Conditions.Check(def, slow, TweakTarget.System).Applies);
        Assert.False(Conditions.Check(def, fast, TweakTarget.System).Applies);
    }
}

public class StartupApprovedTests
{
    private static readonly Tweaker.Apply.StartupApprovedProvider P = new();
    private static readonly TweakDefinition Def = new() { Id = "s" };
    private static readonly TweakTarget T = new("HKCU|Run|App", "App");

    [Fact]
    public void Missing_value_means_enabled_and_disabling_sets_first_byte_03()
    {
        var desired = P.Desired(Def, T, SettingValue.Absent);
        Assert.Equal("03" + new string('0', 22), desired.Value);
        Assert.Equal("Disabled at startup", P.Describe(Def, desired));
        Assert.Equal("Starts with Windows", P.Describe(Def, SettingValue.Absent));
    }

    [Fact]
    public void Existing_bytes_are_kept_except_the_flag_and_disabled_stays_put()
    {
        var enabled = SettingValue.Of("020000000102030405060708");
        Assert.Equal("030000000102030405060708", P.Desired(Def, T, enabled).Value);
        var disabled = SettingValue.Of("030000000102030405060708");
        Assert.Equal(disabled, P.Desired(Def, T, disabled));
    }

    [Fact]
    public void Protected_targets_are_refused() =>
        Assert.Throws<InvalidOperationException>(() => P.Read(Def, new TweakTarget("HKLM|Run|SecurityHealth", "")));
}
