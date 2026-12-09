using System.Text.RegularExpressions;

namespace Tweaker.Core.Tweaks;

/// <summary>A PCI device and its interrupt settings, as the registry has them right now.</summary>
public sealed record PciDevice(
    string InstanceId,
    string Name,
    string PnpClass,
    bool Enabled,
    bool? MsiSupported,
    int? MessageLimit,
    int? DevicePriority,
    int? DevicePolicy,
    ulong? AffinityMask)
{
    /// <summary>Classes this app never disables: boot storage, USB controllers (keyboard and mouse), chipset,
    /// security processors (TPM / PSP), graphics and the system itself.</summary>
    public static readonly HashSet<string> ProtectedFromDisable =
        new(StringComparer.OrdinalIgnoreCase) { "System", "SecurityDevices", "SCSIAdapter", "HDC", "USB", "Display", "Processor", "Computer", "Firmware", "Keyboard", "Mouse", "HIDClass" };

    public bool CanDisable => !ProtectedFromDisable.Contains(PnpClass) && DeviceRules.CanDisable(InstanceId, PnpClass);
}

public static partial class PciIds
{
    // PCI\VEN_xxxx&DEV_xxxx&SUBSYS_xxxxxxxx&REV_xx\<instance>
    [GeneratedRegex(@"^PCI\\VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}[0-9A-Z&_]*\\[0-9A-Z&_]+$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    public static bool IsValid(string id) => Pattern().IsMatch(id);

    public static string InterruptKey(string id) =>
        IsValid(id) ? $@"SYSTEM\CurrentControlSet\Enum\{id}\Device Parameters\Interrupt Management"
                    : throw new InvalidOperationException($"'{id}' isn't a PCI device id.");

    /// <summary>Bridges and ports route interrupts for other devices; tuning them does nothing useful.</summary>
    public static bool IsInfrastructure(string name) =>
        name.Contains("bridge", StringComparison.OrdinalIgnoreCase) || name.Contains("Switch Port", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Root Port", StringComparison.OrdinalIgnoreCase) || name.Contains("Root Complex", StringComparison.OrdinalIgnoreCase);
}
