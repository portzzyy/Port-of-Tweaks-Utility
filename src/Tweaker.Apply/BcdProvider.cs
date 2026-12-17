using System.Diagnostics;
using System.Text.RegularExpressions;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// One boolean option of the current boot entry, via the documented bcdedit /set and /deletevalue commands.
/// Only option names on a fixed list can be changed; Secure Boot, test signing, hypervisor and
/// integrity-check options are not on it (rule 6).
/// </summary>
public sealed partial class BcdOptionProvider : ISettingProvider
{
    public string Kind => "bcd.option";

    private static readonly HashSet<string> Allowed = ["disabledynamictick", "useplatformtick", "tscsyncpolicy"];

    [GeneratedRegex(@"^\s*(\S+)\s+(.+?)\s*$")]
    private static partial Regex Line();

    private static string Option(TweakDefinition t)
    {
        var name = t.ArgString("option") ?? "";
        if (!Allowed.Contains(name)) throw new InvalidOperationException($"'{name}' isn't a boot option this app changes.");
        return name;
    }

    private static string Run(string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("bcdedit.exe"), args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start bcdedit.");
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(15_000);
        if (p.ExitCode != 0)
            // Without administrator rights bcdedit doesn't always say "denied", so check the token too.
            throw new InvalidOperationException(!ProcessElevator.IsProcessElevated() || output.Contains("denied", StringComparison.OrdinalIgnoreCase)
                ? "Windows only lets administrators read boot settings. Run Port of Tweaks Util as administrator to see and change this."
                : $"bcdedit failed: {output.Trim()}");
        return output;
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var name = Option(t);
        foreach (var raw in Run("/enum {current}").Split('\n'))
        {
            var m = Line().Match(raw);
            if (m.Success && m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                return SettingValue.Of(Normalize(m.Groups[2].Value));
        }
        return SettingValue.Absent;
    }

    private static readonly HashSet<string> Yes = ["yes", "ja", "oui", "s\u00ed", "si", "s\u00ec", "sim", "tak", "ano", "evet", "\u0434\u0430", "\u306f\u3044", "\u662f", "\uc608"];
    private static readonly HashSet<string> No = ["no", "nein", "non", "n\u00e3o", "nie", "ne", "hay\u0131r", "\u043d\u0435\u0442", "\u3044\u3044\u3048", "\u5426", "\uc544\ub2c8\uc694"];

    /// <summary>bcdedit prints on/off options translated ("Ja", "Oui"), but the app writes and compares "yes"/"no".</summary>
    public static string Normalize(string value)
    {
        var v = value.Trim().ToLowerInvariant();
        return Yes.Contains(v) ? "yes" : No.Contains(v) ? "no" : v;
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of(t.ArgString("value") ?? "yes");

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var name = Option(t);
        if (!value.Exists) Run($"/deletevalue {{current}} {name}");
        else
        {
            var words = name == "tscsyncpolicy" ? new[] { "default", "legacy", "enhanced" } : new[] { "yes", "no" };
            var v = words.Contains(value.Value) ? value.Value : throw new InvalidOperationException($"Boot option values are {string.Join(", ", words)}.");
            Run($"/set {{current}} {name} {v}");
        }
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        !value.Exists ? $"{t.ArgString("option")}: not set (Windows default)" : $"{t.ArgString("option")}: {value.Value}";
}
