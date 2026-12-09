using Tweaker.Apply;
using Tweaker.Core.Model;
using Tweaker.Core.Parsing;
using Tweaker.Core.Tweaks;

namespace Tweaker.Tests;

public class StartupPageTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" -silent", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Program Files\\SteelSeries\\GG\\SteelSeriesGGEZ.exe -dataPath=x", "C:\\Program Files\\SteelSeries\\GG\\SteelSeriesGGEZ.exe")]
    [InlineData("C:\\Users\\me\\Startup\\Notes.lnk", "C:\\Users\\me\\Startup\\Notes.lnk")]
    [InlineData("", null)]
    public void Executable_path_is_found(string command, string? expected) => Assert.Equal(expected, StartupCommand.ExecutablePath(command));

    [Fact]
    public void Enable_mode_flips_a_disabled_entry_back_and_leaves_enabled_ones()
    {
        var p = new StartupApprovedProvider();
        var enable = new TweakDefinition { Id = "e", Args = System.Text.Json.JsonDocument.Parse("""{ "mode": "enable" }""").RootElement };
        var t = new TweakTarget("HKCU|Run|App", "App");
        Assert.Equal("020000000102030405060708", p.Desired(enable, t, SettingValue.Of("030000000102030405060708")).Value);
        var on = SettingValue.Of("020000000000000000000000");
        Assert.Equal(on, p.Desired(enable, t, on));
        Assert.Equal(SettingValue.Absent, p.Desired(enable, t, SettingValue.Absent));
    }

    [Theory]
    [InlineData("HKCU|Run32|App")]            // Run32 only exists for all users
    [InlineData("HKCU|StartupFolder|..\\x.lnk")]
    [InlineData("HKLM|Run|SecurityHealth")]   // rule 6
    [InlineData("HKXX|Run|App")]
    public void Delete_provider_refuses_bad_or_protected_targets(string id) =>
        Assert.ThrowsAny<Exception>(() => new StartupEntryProvider().Read(new TweakDefinition { Id = "d" }, new TweakTarget(id, "")));

    [Fact]
    public void Protected_entries_are_shown_but_not_targetable()
    {
        var e = new StartupEntry("Registry · all users", "SecurityHealth", @"C:\WINDOWS\system32\SecurityHealthSystray.exe");
        Assert.True(Conditions.IsProtectedStartup(e));
        Assert.NotNull(Conditions.StartupTarget(e)); // location parses...
        Assert.Empty(Conditions.Targets(new TweakDefinition { Target = "startup" }, new SystemInventory { StartupEntries = [e] })); // ...but is never offered
    }

    [Fact]
    public void Delete_requires_admin_only_for_all_users_entries()
    {
        var p = new StartupEntryProvider();
        Assert.True(p.RequiresAdmin(new TweakDefinition(), new TweakTarget("HKLM|Run|App", "")));
        Assert.False(p.RequiresAdmin(new TweakDefinition(), new TweakTarget("HKCU|Run|App", "")));
    }
}
