using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>Shared registry location parsing for the providers below.</summary>
internal static class RegLocation
{
    public static RegistryKey Root(TweakDefinition t) => t.ArgString("hive") switch
    {
        "HKCU" => Registry.CurrentUser,
        "HKLM" => Registry.LocalMachine,
        "HKU" => Registry.Users,
        var h => throw new InvalidDataException($"Unsupported hive '{h}'."),
    };

    public static string Key(TweakDefinition t) => t.ArgString("key") ?? throw new InvalidDataException("Missing 'key'.");
}

/// <summary>
/// Several REG_DWORD values under one key, changed together (e.g. the three activity-history policies).
/// Stored as "Name=1;Other=-" where "-" means the value didn't exist, so undo deletes exactly what it added.
/// A null value in the catalog means "delete this value"; undo writes the recorded number back.
/// args: { hive, key, values: { Name: int, ... }, applied_label, default_label }
/// </summary>
public sealed class RegistryMultiProvider : ISettingProvider
{
    public string Kind => "registry.multi";

    /// <summary>A wanted value: a number (REG_DWORD) or text (REG_SZ). "{threads}" is this PC's logical processor count.</summary>
    private static List<(string Name, string? Want, bool IsText)> Values(TweakDefinition t)
    {
        if (t.Args.ValueKind != JsonValueKind.Object || !t.Args.TryGetProperty("values", out var v) || v.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Missing 'values'.");
        return v.EnumerateObject().Select(p => p.Value.ValueKind switch
        {
            JsonValueKind.Null => (p.Name, (string?)null, false),
            JsonValueKind.String when p.Value.GetString() == "{threads}" => (p.Name, Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture), false),
            JsonValueKind.String => (p.Name, p.Value.GetString(), true),
            _ => (p.Name, p.Value.GetInt32().ToString(CultureInfo.InvariantCulture), false),
        }).ToList();
    }

    private static string Encode(IEnumerable<(string Name, string? Value)> pairs) =>
        string.Join(';', pairs.Select(p => $"{p.Name}={p.Value ?? "-"}"));

    private static Dictionary<string, string?> Decode(string? s) =>
        (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .ToDictionary(x => x[0], x => x.Length > 1 && x[1] != "-" ? x[1] : null, StringComparer.OrdinalIgnoreCase);

    /// <summary>A value name may include sub-key parts ("Desktop\\Wallpaper"); the last part is the value, the rest extends the key.</summary>
    private static (string SubKey, string Value) Split(TweakDefinition t, string name)
    {
        var key = t.ArgString("key") ?? "";
        var full = key.Length > 0 ? key + "\\" + name : name;
        var i = full.LastIndexOf('\\');
        return i < 0 ? ("", full) : (full[..i], full[(i + 1)..]);
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var root = RegLocation.Root(t);
        return SettingValue.Of(Encode(Values(t).Select(v =>
        {
            var (sub, name) = Split(t, v.Name);
            using var k = root.OpenSubKey(sub);
            return (v.Name, k?.GetValue(name) switch
            {
                int i => i.ToString(CultureInfo.InvariantCulture),
                string str when v.IsText => str,
                _ => (string?)null,
            });
        })));
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of(Encode(Values(t).Select(v => (v.Name, SkipsMissingKey(t, v.Name) ? null : v.Want))));

    /// <summary>With "existing_keys_only", a value whose key this Windows doesn't have is left alone, not created.</summary>
    private static bool SkipsMissingKey(TweakDefinition t, string name)
    {
        if (!(t.Args.TryGetProperty("existing_keys_only", out var only) && only.ValueKind == JsonValueKind.True)) return false;
        using var k = RegLocation.Root(t).OpenSubKey(Split(t, name).SubKey);
        return k is null;
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var wanted = Decode(value.Value);
        var root = RegLocation.Root(t);
        foreach (var (full, _, isText) in Values(t))
        {
            var (sub, name) = Split(t, full);
            if (wanted.TryGetValue(full, out var v) && v is not null)
            {
                using var k = root.CreateSubKey(sub, writable: true);
                if (isText) k.SetValue(name, v, RegistryValueKind.String);
                else k.SetValue(name, int.Parse(v, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
            }
            else
            {
                using var k = root.OpenSubKey(sub, writable: true);
                k?.DeleteValue(name, throwOnMissingValue: false);
            }
        }
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        value == Desired(t, TweakTarget.System, value)
            ? t.ArgString("applied_label") ?? "Applied"
            : t.ArgString("default_label") ?? "Windows default";
}

/// <summary>A REG_SZ value (e.g. Sticky Keys Flags). args: { hive, key, name, value, labels: { value: label } }</summary>
public sealed class RegistryStringProvider : ISettingProvider
{
    public string Kind => "registry.string";

    private static string Name(TweakDefinition t) => t.ArgString("name") ?? throw new InvalidDataException("Missing 'name'.");

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        using var k = RegLocation.Root(t).OpenSubKey(RegLocation.Key(t));
        return k?.GetValue(Name(t)) is string s ? SettingValue.Of(s) : SettingValue.Absent;
    }

    /// <summary>
    /// With "clear_bit", the value is a number stored as text and only that bit is turned off, keeping every other
    /// option (e.g. Sticky Keys Flags: clear SKF_HOTKEYACTIVE = 4 so Shift x5 stops opening the prompt).
    /// "absent_default" is the number Windows uses when the value is missing.
    /// </summary>
    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        if (t.ArgInt("clear_bit") is int bit)
        {
            var now = int.TryParse(current.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : t.ArgInt("absent_default") ?? 0;
            if ((now & bit) == 0) return current;
            return SettingValue.Of((now & ~bit).ToString(CultureInfo.InvariantCulture));
        }
        return SettingValue.Of(t.ArgString("value") ?? throw new InvalidDataException("Missing 'value'."));
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        if (value.Exists)
        {
            using var k = RegLocation.Root(t).CreateSubKey(RegLocation.Key(t), writable: true);
            k.SetValue(Name(t), value.Value ?? "", RegistryValueKind.String);
        }
        else
        {
            using var k = RegLocation.Root(t).OpenSubKey(RegLocation.Key(t), writable: true);
            k?.DeleteValue(Name(t), throwOnMissingValue: false);
        }
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (t.ArgInt("clear_bit") is int bit)
        {
            var n = int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : t.ArgInt("absent_default") ?? 0;
            return (n & bit) == 0 ? t.ArgString("off_label") ?? "Off" : t.ArgString("on_label") ?? "On";
        }
        if (!value.Exists) return "Not set (Windows default)";
        if (t.Args.ValueKind == JsonValueKind.Object && t.Args.TryGetProperty("labels", out var labels)
            && labels.ValueKind == JsonValueKind.Object && labels.TryGetProperty(value.Value!, out var label))
            return label.GetString() ?? value.Value!;
        return $"{Name(t)} = {value.Value}";
    }
}

/// <summary>
/// One key=value entry inside a semicolon-separated registry string, keeping the other entries intact.
/// Used for DirectX's per-user settings string (HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings),
/// which Settings > Display > Graphics also writes (e.g. "SwapEffectUpgradeEnable=1;AutoHDREnable=1;").
/// args: { hive, key, name, entry, value, absent_label }
/// </summary>
public sealed class RegistryKvStringProvider : ISettingProvider
{
    public string Kind => "registry.kvstring";

    private static string Name(TweakDefinition t) => t.ArgString("name") ?? throw new InvalidDataException("Missing 'name'.");
    private static string Entry(TweakDefinition t) => t.ArgString("entry") ?? throw new InvalidDataException("Missing 'entry'.");

    private static List<KeyValuePair<string, string>> Parse(string? s) =>
        (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .Select(x => new KeyValuePair<string, string>(x[0], x.Length > 1 ? x[1] : ""))
            .ToList();

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        using var k = RegLocation.Root(t).OpenSubKey(RegLocation.Key(t));
        return k?.GetValue(Name(t)) is string s ? SettingValue.Of(s) : SettingValue.Absent;
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        var entry = Entry(t);
        var want = t.ArgString("value") ?? throw new InvalidDataException("Missing 'value'.");
        var pairs = Parse(current.Value);
        var i = pairs.FindIndex(p => p.Key.Equals(entry, StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && pairs[i].Value == want) return current;
        if (i >= 0) pairs[i] = new(pairs[i].Key, want);
        else pairs.Add(new(entry, want));
        return SettingValue.Of(string.Concat(pairs.Select(p => $"{p.Key}={p.Value};")));
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        if (value.Exists)
        {
            using var k = RegLocation.Root(t).CreateSubKey(RegLocation.Key(t), writable: true);
            k.SetValue(Name(t), value.Value ?? "", RegistryValueKind.String);
        }
        else
        {
            using var k = RegLocation.Root(t).OpenSubKey(RegLocation.Key(t), writable: true);
            k?.DeleteValue(Name(t), throwOnMissingValue: false);
        }
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        var entry = Parse(value.Value).FirstOrDefault(p => p.Key.Equals(Entry(t), StringComparison.OrdinalIgnoreCase));
        return entry.Key is null
            ? t.ArgString("absent_label") ?? "Not set (Windows default)"
            : entry.Value == "1" ? "On" : entry.Value == "0" ? "Off" : entry.Value;
    }
}

/// <summary>
/// Removes a preinstalled Store app for the current user only (Remove-AppxPackage, no admin, nothing deprovisioned).
/// The original value is the app's install folder, so undo re-registers it from there (Add-AppxPackage -Register).
/// Only apps on the curated debloat list can ever be touched.
/// </summary>
public sealed partial class AppxPackageProvider : ISettingProvider
{
    public string Kind => "appx.package";

    [GeneratedRegex(@"^[A-Za-z0-9.\-_]+$")]
    private static partial Regex SafeName();

    private static string Package(TweakTarget target)
    {
        if (!SafeName().IsMatch(target.Id) || !TweakCatalog.IsRemovableName(target.Id))
            throw new InvalidOperationException($"'{target.Id}' is a protected Windows app, so it can't be changed.");
        return target.Id;
    }

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    // One listing of installed apps answers every debloat row (instead of one PowerShell per app).
    private static readonly ReadCache Installed = new(() => ReadCache.Parse(
        NetAdapterAdvancedProvider.RunPowerShell("Get-AppxPackage | ForEach-Object { $_.Name + \"`t\" + $_.InstallLocation }"), 1));

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var loc = Installed.Get(Package(target));
        return string.IsNullOrWhiteSpace(loc) ? SettingValue.Absent : SettingValue.Of(loc);
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Absent;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        Installed.Clear();
        var name = Package(target);
        if (!value.Exists)
        {
            NetAdapterAdvancedProvider.RunPowerShell($"$p = Get-AppxPackage -Name {Quote(name)}; if ($p | Where-Object {{ $_.NonRemovable -or $_.SignatureKind -eq 'System' }}) {{ throw 'Windows marks this app as non-removable.' }}; $p | Remove-AppxPackage -ErrorAction Stop");
            return;
        }
        var manifest = Path.Combine(value.Value!, "AppxManifest.xml");
        if (!File.Exists(manifest))
            throw new InvalidOperationException("The app's files are no longer on this PC. Reinstall it from the Microsoft Store instead.");
        NetAdapterAdvancedProvider.RunPowerShell($"Add-AppxPackage -DisableDevelopmentMode -Register {Quote(manifest)} -ErrorAction Stop");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Exists ? "Installed" : "Removed";
}
