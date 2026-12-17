using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Task Manager's enable/disable state for a startup entry:
/// HKCU|HKLM \Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\{Run,Run32,StartupFolder}.
/// 12-byte REG_BINARY; first byte even (02/06) = enabled, odd (03) = disabled; a missing value means enabled.
/// The Run entry itself is never touched, so nothing is deleted.
/// </summary>
public sealed class StartupApprovedProvider : ISettingProvider
{
    public string Kind => "startup.approved";

    private const string Base = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private static (RegistryKey Root, string Key, string Name) Location(TweakTarget target)
    {
        var parts = target.Id.Split('|', 3);
        if (parts.Length != 3) throw new InvalidDataException($"Bad startup target '{target.Id}'.");
        var root = parts[0] switch
        {
            "HKCU" => Registry.CurrentUser,
            "HKLM" => Registry.LocalMachine,
            _ => throw new InvalidDataException($"Bad hive '{parts[0]}'."),
        };
        if (parts[1] is not ("Run" or "Run32" or "StartupFolder")) throw new InvalidDataException($"Bad startup key '{parts[1]}'.");
        if (TweakCatalog.IsForbidden(parts[2])) throw new InvalidOperationException("Security and anti-cheat startup entries are never changed.");
        return (root, Base + parts[1], parts[2]);
    }

    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => target.Id.StartsWith("HKLM|", StringComparison.Ordinal);

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var (root, key, name) = Location(target);
        using var k = root.OpenSubKey(key);
        return k?.GetValue(name) is byte[] b ? SettingValue.Of(Convert.ToHexString(b)) : SettingValue.Absent;
    }

    /// <summary>args.mode "enable" turns a disabled entry back on (first byte 02); default disables (03).</summary>
    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        var enable = t.ArgString("mode") == "enable";
        var bytes = current.Exists ? Convert.FromHexString(current.Value!) : new byte[12];
        if (bytes.Length == 0) bytes = new byte[12];
        var isDisabled = current.Exists && (bytes[0] & 1) == 1;
        if (enable ? !isDisabled : isDisabled) return current; // already in the wanted state
        var changed = (byte[])bytes.Clone();
        changed[0] = enable ? (byte)0x02 : (byte)0x03;
        return SettingValue.Of(Convert.ToHexString(changed));
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var (root, key, name) = Location(target);
        if (value.Exists)
        {
            using var k = root.CreateSubKey(key, writable: true);
            k.SetValue(name, Convert.FromHexString(value.Value!), RegistryValueKind.Binary);
        }
        else
        {
            using var k = root.OpenSubKey(key, writable: true);
            k?.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!value.Exists) return "Starts with Windows";
        var b = Convert.FromHexString(value.Value!);
        return b.Length > 0 && (b[0] & 1) == 1 ? "Disabled at startup" : "Starts with Windows";
    }
}

/// <summary>
/// A standardized network adapter keyword (e.g. *EEE) via the documented NetAdapter PowerShell cmdlets.
/// Target id is the adapter's Name. Writing needs admin and briefly restarts the adapter.
/// </summary>
public sealed class NetAdapterAdvancedProvider : ISettingProvider
{
    public string Kind => "net.advanced";

    private static string Quote(string s) => Tweaker.Core.PowerShellText.Quote(s);

    private static string Keyword(TweakDefinition t)
    {
        var k = t.ArgString("keyword") ?? throw new InvalidDataException("Missing 'keyword'.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(k, @"^\*?[A-Za-z0-9]+$")) throw new InvalidDataException($"Bad keyword '{k}'.");
        return k;
    }

    // One listing of every adapter option answers all network rows (instead of one PowerShell per row).
    internal static readonly ReadCache Options = new(() => ReadCache.Parse(
        RunPowerShell("Get-NetAdapterAdvancedProperty -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + \"`t\" + $_.RegistryKeyword + \"`t\" + [string]@($_.RegistryValue)[0] }"), 2));

    internal static string RunPowerShell(string script)
    {
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("powershell.exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start PowerShell.");
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(60_000)) { p.Kill(); throw new TimeoutException("PowerShell didn't respond within 60 seconds."); }
        if (p.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"PowerShell exit code {p.ExitCode}" : stderr.Trim());
        return stdout.Trim();
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var v = Options.Get($"{target.Id}|{Keyword(t)}");
        if (v is null) throw new NotSupportedException("This adapter's driver doesn't offer the setting.");
        return SettingValue.Of(v);
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of(t.ArgString("value") ?? throw new InvalidDataException("Missing 'value'."));

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var v = value.Value ?? throw new InvalidDataException("A value is required.");
        if (!int.TryParse(v, CultureInfo.InvariantCulture, out _)) throw new InvalidDataException($"Bad value '{v}'.");
        Options.Clear();
        RunPowerShell($"Set-NetAdapterAdvancedProperty -Name {Quote(target.Id)} -RegistryKeyword {Quote(Keyword(t))} -RegistryValue {v} -ErrorAction Stop");
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        // The name Device Manager shows for the keyword; 0/1 are Off/On for the standardized on/off keywords.
        var name = t.ArgString("label") ?? (Keyword(t) == "*EEE" ? "Energy-Efficient Ethernet" : Keyword(t));
        return value.Value switch
        {
            "0" => $"{name}: Off",
            "1" => $"{name}: On",
            null => "unknown",
            var v => $"{name} = {v}",
        };
    }
}

/// <summary>Clears DirectX and GPU driver shader caches. Files in use are skipped; caches rebuild automatically.</summary>
public sealed class ShaderCacheAction : IActionProvider
{
    public string Kind => "cache.shader";

    public static IReadOnlyList<string> Folders()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var localLow = Path.Combine(Path.GetDirectoryName(local) ?? local, "LocalLow");
        return new[]
        {
            Path.Combine(local, "D3DSCache"),
            Path.Combine(local, "NVIDIA", "DXCache"),
            Path.Combine(local, "NVIDIA", "GLCache"),
            Path.Combine(localLow, "NVIDIA", "PerDriverVersion", "DXCache"),
            Path.Combine(local, "AMD", "DxCache"),
            Path.Combine(local, "AMD", "DxcCache"),
            Path.Combine(local, "AMD", "VkCache"),
        }.Where(Directory.Exists).ToList();
    }

    private static long Size(string dir)
    {
        long total = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            try { total += new FileInfo(f).Length; } catch { /* vanished or locked */ }
        return total;
    }

    public string Describe()
    {
        var folders = Folders();
        if (folders.Count == 0) return "No shader caches found";
        var bytes = folders.Sum(Size);
        return $"{bytes / 1024d / 1024:0} MB in {folders.Count} cache folder{(folders.Count == 1 ? "" : "s")}";
    }

    public string Run(Action<string> progress)
    {
        int deleted = 0, skipped = 0;
        foreach (var dir in Folders())
        {
            progress($"Clearing {dir}");
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
            {
                try { File.Delete(f); deleted++; }
                catch { skipped++; }
            }
        }
        return $"Deleted {deleted} file{(deleted == 1 ? "" : "s")}" + (skipped > 0 ? $", skipped {skipped} in use." : ".");
    }
}
