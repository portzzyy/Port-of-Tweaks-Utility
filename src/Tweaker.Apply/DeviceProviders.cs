using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Apply;

/// <summary>
/// MSI mode for one PCI device: Interrupt Management\MessageSignaledInterruptProperties\MSISupported
/// (Microsoft Learn: "Enabling Message-Signaled Interrupts in the Registry"). Value "1", "0" or absent.
/// </summary>
public sealed class MsiModeProvider : ISettingProvider
{
    public string Kind => "irq.msi";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Key(TweakTarget target) => PciIds.InterruptKey(target.Id) + @"\MessageSignaledInterruptProperties";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        using var k = Registry.LocalMachine.OpenSubKey(Key(target));
        return k?.GetValue("MSISupported") is int v ? SettingValue.Of(v.ToString(CultureInfo.InvariantCulture)) : SettingValue.Absent;
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current; // chosen on the Devices tab

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        if (value.Exists)
        {
            if (value.Value is not ("0" or "1")) throw new InvalidOperationException("MSISupported is 0 or 1.");
            using var k = Registry.LocalMachine.CreateSubKey(Key(target), writable: true);
            k.SetValue("MSISupported", int.Parse(value.Value, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
        }
        else
        {
            using var k = Registry.LocalMachine.OpenSubKey(Key(target), writable: true);
            k?.DeleteValue("MSISupported", throwOnMissingValue: false);
        }
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value switch
    {
        "1" => "MSI mode: on",
        "0" => "MSI mode: off (line-based)",
        _ => "MSI mode: driver default",
    };
}

/// <summary>Interrupt Management\Affinity Policy\DevicePriority (Microsoft Learn: "Interrupt Affinity and Priority").</summary>
public sealed class InterruptPriorityProvider : ISettingProvider
{
    public string Kind => "irq.priority";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Key(TweakTarget target) => PciIds.InterruptKey(target.Id) + @"\Affinity Policy";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        using var k = Registry.LocalMachine.OpenSubKey(Key(target));
        return k?.GetValue("DevicePriority") is int v ? SettingValue.Of(v.ToString(CultureInfo.InvariantCulture)) : SettingValue.Absent;
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        if (value.Exists)
        {
            if (!int.TryParse(value.Value, out var p) || p is < 0 or > 3) throw new InvalidOperationException("DevicePriority is 0 to 3.");
            using var k = Registry.LocalMachine.CreateSubKey(Key(target), writable: true);
            k.SetValue("DevicePriority", p, RegistryValueKind.DWord);
        }
        else
        {
            using var k = Registry.LocalMachine.OpenSubKey(Key(target), writable: true);
            k?.DeleteValue("DevicePriority", throwOnMissingValue: false);
        }
    }

    public static string Label(int? p) => p switch
    {
        1 => "Low", 2 => "Normal", 3 => "High", 0 => "Undefined", _ => "Default",
    };

    public string Describe(TweakDefinition t, SettingValue value) =>
        "Interrupt priority: " + Label(value.Exists && int.TryParse(value.Value, out var p) ? p : null);
}

/// <summary>
/// Interrupt Management\Affinity Policy\DevicePolicy + AssignmentSetOverride: which CPU cores handle the
/// device's interrupts. Value "policy:maskhex" (DevicePolicy 4 = IrqPolicySpecifiedProcessors), or absent.
/// </summary>
public sealed class InterruptAffinityProvider : ISettingProvider
{
    public string Kind => "irq.affinity";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Key(TweakTarget target) => PciIds.InterruptKey(target.Id) + @"\Affinity Policy";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        using var k = Registry.LocalMachine.OpenSubKey(Key(target));
        var policy = k?.GetValue("DevicePolicy") as int?;
        // Other tools write this as a number; reading it too means Undo puts it back instead of losing it.
        var bytes = k?.GetValue("AssignmentSetOverride") switch
        {
            byte[] b => b,
            int n => BitConverter.GetBytes(n),
            long n => BitConverter.GetBytes(n),
            _ => null,
        };
        if (policy is null && bytes is null) return SettingValue.Absent;
        ulong mask = 0;
        if (bytes is { Length: > 0 })
        {
            var buf = new byte[8];
            Array.Copy(bytes, buf, Math.Min(8, bytes.Length));
            mask = BitConverter.ToUInt64(buf, 0);
        }
        return SettingValue.Of($"{policy?.ToString(CultureInfo.InvariantCulture) ?? ""}:{(bytes is null ? "" : mask.ToString("x", CultureInfo.InvariantCulture))}");
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        using var k = Registry.LocalMachine.CreateSubKey(Key(target), writable: true);
        if (!value.Exists)
        {
            k.DeleteValue("DevicePolicy", throwOnMissingValue: false);
            k.DeleteValue("AssignmentSetOverride", throwOnMissingValue: false);
            return;
        }
        var parts = (value.Value ?? "").Split(':');
        if (parts.Length != 2) throw new InvalidOperationException("Affinity value is 'policy:mask'.");
        if (parts[0].Length > 0) k.SetValue("DevicePolicy", int.Parse(parts[0], CultureInfo.InvariantCulture), RegistryValueKind.DWord);
        else k.DeleteValue("DevicePolicy", throwOnMissingValue: false);
        if (parts[1].Length > 0)
        {
            var mask = ulong.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (mask == 0) throw new InvalidOperationException("Pick at least one core.");
            k.SetValue("AssignmentSetOverride", BitConverter.GetBytes(mask), RegistryValueKind.Binary);
        }
        else k.DeleteValue("AssignmentSetOverride", throwOnMissingValue: false);
    }

    public static string Label(int? policy, ulong? mask)
    {
        if (policy != 4 || mask is not { } m || m == 0) return "Windows decides";
        var cores = Enumerable.Range(0, 64).Where(i => (m & (1UL << i)) != 0).ToList();
        return cores.Count == 1 ? $"CPU {cores[0]}" : $"CPUs {string.Join(", ", cores)}";
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!value.Exists) return "Interrupt CPU: Windows decides";
        var parts = value.Value!.Split(':');
        int? policy = int.TryParse(parts[0], out var p) ? p : null;
        ulong? mask = parts.Length > 1 && ulong.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var m) ? m : null;
        return "Interrupt CPU: " + Label(policy, mask);
    }
}

/// <summary>Turns a device off or on with pnputil /disable-device and /enable-device. Protected classes are refused.</summary>
public sealed class DeviceEnabledProvider : ISettingProvider
{
    public string Kind => "device.enabled";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static (string PnpClass, bool Disabled) Status(string id) =>
        PciDevices.Status(id) ?? throw new InvalidOperationException("The device isn't present.");

    public SettingValue Read(TweakDefinition t, TweakTarget target) =>
        SettingValue.Of(Status(target.Id).Disabled ? "Disabled" : "Enabled");

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var cls = Status(target.Id).PnpClass;
        if (value.Value == "Disabled" && !DeviceRules.CanDisable(target.Id, cls))
            throw new InvalidOperationException($"This {cls} device is never turned off by this app.");
        var verb = value.Value == "Disabled" ? "/disable-device" : "/enable-device";
        using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("pnputil.exe"))
        {
            ArgumentList = { verb, target.Id },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start pnputil.");
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(30_000);
        if (p.ExitCode != 0 && p.ExitCode != 3010) throw new InvalidOperationException($"pnputil failed: {output.Trim()}");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value ?? "unknown";
}
