using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// One setting of the active power plan (plugged-in value), via the documented powercfg commands.
/// Same place as Control Panel > Power Options > Change plan settings > Change advanced power settings.
/// </summary>
public sealed partial class PowerSettingProvider : ISettingProvider
{
    public string Kind => "power.setting";

    [GeneratedRegex(@"^[0-9a-fA-F\-]{36}$")]
    private static partial Regex Guid();

    [GeneratedRegex(@"Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)")]
    private static partial Regex AcIndex();

    private static (string Sub, string Setting) Ids(TweakDefinition t)
    {
        var sub = t.ArgString("subgroup") ?? "";
        var setting = t.ArgString("setting") ?? "";
        if (!Guid().IsMatch(sub) || !Guid().IsMatch(setting)) throw new InvalidDataException("Power setting GUIDs are missing or malformed.");
        return (sub, setting);
    }

    private static string PowerCfg(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("powercfg.exe", args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start powercfg.");
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit(15_000);
        if (p.ExitCode != 0) throw new InvalidOperationException($"powercfg failed: {(error + output).Trim()}");
        return output;
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var (sub, setting) = Ids(t);
        var m = AcIndex().Match(PowerCfg($"/query SCHEME_CURRENT {sub} {setting}"));
        return m.Success ? SettingValue.Of(int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture))
                         : throw new NotSupportedException("This power plan doesn't expose that setting.");
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of((t.ArgInt("value") ?? throw new InvalidDataException("Missing 'value'.")).ToString(CultureInfo.InvariantCulture));

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        if (!value.Exists) return; // a plan setting always has a value
        var (sub, setting) = Ids(t);
        var v = int.Parse(value.Value!, CultureInfo.InvariantCulture);
        PowerCfg($"/setacvalueindex SCHEME_CURRENT {sub} {setting} {v}");
        PowerCfg("/setactive SCHEME_CURRENT"); // re-apply the plan so the new value takes effect now
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        !value.Exists ? "Not available in this power plan"
        : t.Args.TryGetProperty("labels", out var labels) && labels.TryGetProperty(value.Value!, out var l)
            ? $"{l.GetString()} (plugged in)" : $"Index {value.Value} (plugged in)";
}

/// <summary>
/// Puts a watched registry value back to its Windows default (or removes it when Windows doesn't ship it).
/// Only values listed in the built-in catalog entry can be touched.
/// </summary>
public sealed class RegistryResetProvider : ISettingProvider
{
    public string Kind => "registry.reset";

    private static WatchedValue Value(TweakDefinition t, TweakTarget target) =>
        RegistryValueList.Find(t, target.Id) ?? throw new InvalidOperationException($"'{target.Id}' isn't on this tweak's list.");

    private static RegistryKey Root(WatchedValue v) => v.Hive switch
    {
        "HKLM" => Registry.LocalMachine,
        "HKCU" => Registry.CurrentUser,
        _ => throw new InvalidDataException($"Unsupported hive '{v.Hive}'."),
    };

    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => Value(t, target).Hive == "HKLM";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var v = Value(t, target);
        using var k = Root(v).OpenSubKey(v.Key);
        return k?.GetValue(v.Name) switch
        {
            null => SettingValue.Absent,
            int i => SettingValue.Of(i.ToString(CultureInfo.InvariantCulture)),
            var other => SettingValue.Of(other.ToString() ?? ""),
        };
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        var v = Value(t, target);
        return v.Default is int d ? SettingValue.Of(d.ToString(CultureInfo.InvariantCulture)) : SettingValue.Absent;
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var v = Value(t, target);
        if (value.Exists)
        {
            using var k = Root(v).CreateSubKey(v.Key, writable: true);
            if (int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) k.SetValue(v.Name, n, RegistryValueKind.DWord);
            else k.SetValue(v.Name, value.Value ?? "", RegistryValueKind.String); // restoring a non-DWORD someone else wrote
        }
        else
        {
            using var k = Root(v).OpenSubKey(v.Key, writable: true);
            k?.DeleteValue(v.Name, throwOnMissingValue: false);
        }
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!value.Exists) return "Not set (Windows default)";
        return value.Value!;
    }
}
