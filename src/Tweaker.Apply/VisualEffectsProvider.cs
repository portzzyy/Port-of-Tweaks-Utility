using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Performance Options > Visual Effects > "Adjust for best performance". Windows stores that choice across several
/// values; this reads all of them into one snapshot string ("name=value;...", "-" = not set) so undo restores each
/// exactly. The values are the ones the Performance Options dialog itself writes.
/// </summary>
public sealed class VisualEffectsProvider : ISettingProvider
{
    public string Kind => "visual.effects";

    // (key name, hive path, value name, kind)
    private static readonly (string Id, string Key, string Name, RegistryValueKind Kind, string BestPerformance)[] Parts =
    [
        ("vfx", @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", RegistryValueKind.DWord, "2"),
        ("mask", @"Control Panel\Desktop", "UserPreferencesMask", RegistryValueKind.Binary, "9012038010000000"),
        ("minanim", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", RegistryValueKind.String, "0"),
        ("taskanim", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", RegistryValueKind.DWord, "0"),
        ("lvshadow", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", RegistryValueKind.DWord, "0"),
        ("lvalpha", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", RegistryValueKind.DWord, "0"),
        ("peek", @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", RegistryValueKind.DWord, "0"),
        ("thumb", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "IconsOnly", RegistryValueKind.DWord, "0"),
    ];

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    private static string ReadOne((string Id, string Key, string Name, RegistryValueKind Kind, string Best) p)
    {
        using var k = Registry.CurrentUser.OpenSubKey(p.Key);
        return k?.GetValue(p.Name) switch
        {
            null => "-",
            int i => i.ToString(CultureInfo.InvariantCulture),
            byte[] b => Convert.ToHexString(b).ToLowerInvariant(),
            var o => o.ToString() ?? "-",
        };
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target) =>
        SettingValue.Of(string.Join(";", Parts.Select(p => $"{p.Id}={ReadOne(p)}")));

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of(string.Join(";", Parts.Select(p => $"{p.Id}={p.BestPerformance}")));

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var map = (value.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2)).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
        foreach (var p in Parts)
        {
            if (!map.TryGetValue(p.Id, out var v)) continue;
            if (v == "-")
            {
                using var k = Registry.CurrentUser.OpenSubKey(p.Key, writable: true);
                k?.DeleteValue(p.Name, throwOnMissingValue: false);
                continue;
            }
            using var key = Registry.CurrentUser.CreateSubKey(p.Key, writable: true);
            switch (p.Kind)
            {
                case RegistryValueKind.DWord: key.SetValue(p.Name, int.Parse(v, CultureInfo.InvariantCulture), RegistryValueKind.DWord); break;
                case RegistryValueKind.Binary: key.SetValue(p.Name, Convert.FromHexString(v), RegistryValueKind.Binary); break;
                default: key.SetValue(p.Name, v, RegistryValueKind.String); break;
            }
        }
        // Tell running programs (Explorer, DWM) that user settings changed; most effects fully apply after signing out and in.
        SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "WindowMetrics", 2, 2000, out _);
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (value.Value == string.Join(";", Parts.Select(p => $"{p.Id}={p.BestPerformance}"))) return "Visual effects: best performance (all effects off)";
        var vfx = (value.Value ?? "").Split(';').FirstOrDefault(x => x.StartsWith("vfx=", StringComparison.Ordinal))?[4..];
        return vfx switch
        {
            "2" => "Visual effects: best performance chosen, some effects still on",
            "1" => "Visual effects: best appearance",
            "0" => "Visual effects: let Windows choose",
            "3" => "Visual effects: custom",
            "-" or null => "Visual effects: Windows default",
            var v => $"Visual effects: {v}",
        };
    }
}
