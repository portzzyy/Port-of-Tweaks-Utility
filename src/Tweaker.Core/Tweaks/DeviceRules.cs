using System.Text.RegularExpressions;

namespace Tweaker.Core.Tweaks;

/// <summary>A Device Manager device that can be turned off.</summary>
public sealed record PnpDevice(string InstanceId, string Name, string PnpClass, bool Enabled)
{
    public string Note => DeviceRules.Note(InstanceId, PnpClass);
}

/// <summary>Which Device Manager devices the app may turn off, and what turning them off does.</summary>
public static partial class DeviceRules
{
    [GeneratedRegex(@"^[A-Za-z0-9_]+\\[A-Za-z0-9&_.\-{}#]+\\[A-Za-z0-9&_.\-{}#]+$")]
    private static partial Regex InstancePattern();

    public static bool IsInstanceId(string id) => InstancePattern().IsMatch(id) && !id.Contains("..", StringComparison.Ordinal);

    /// <summary>Whole classes that are fine to turn off: they only affect the feature itself.</summary>
    public static readonly HashSet<string> AllowedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Net", "MEDIA", "Bluetooth", "Camera", "Image", "AudioEndpoint", "MidiEndpoint", "WPD", "Printer", "PrintQueue",
        "USBDevice", "Sensor", "SmartCardReader", "Biometric", "Infrared", "Modem", "Ports",
    };

    /// <summary>
    /// System devices optimizers commonly turn off, by device-id prefix. Everything else in the System class (timers,
    /// interrupt controller, PCI bridges, ACPI, Hyper-V/VBS) stays protected.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> AllowedSystemDevices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [@"ACPI\PNP0103\"] = "High Precision Event Timer. Windows picks its timer itself; turning HPET off rarely changes anything on modern PCs (see Myths) and on some it raises DPC latency. Test with LatencyMon before and after.",
        [@"ACPI\PNP0800\"] = "The motherboard beeper. Nothing else uses it.",
        [@"ROOT\COMPOSITEBUS\"] = "Enumerates composite devices such as some headsets and mixed-reality kits. Turn it back on if a device stops appearing.",
        [@"ROOT\VDRVROOT\"] = "Needed to open ISO and VHD files by double-clicking them.",
        [@"ROOT\NDISVIRTUALBUS\"] = "Creates virtual network adapters used by some VPNs and virtual machines.",
        [@"ROOT\RDPBUS\"] = "Needed to redirect devices (audio, printers, drives) in Remote Desktop sessions.",
        [@"ROOT\UMBUS\"] = "User-mode device bus used by some printers, scanners and sensors.",
        [@"ROOT\AMDLOG\"] = "AMD Crash Defender: collects GPU crash data for AMD.",
        [@"ROOT\AMDXE\"] = "AMD controller emulation, used by AMD Link streaming.",
    };

    public static bool CanDisable(string instanceId, string pnpClass)
    {
        if (!IsInstanceId(instanceId)) return false;
        if (TweakCatalog.IsForbidden(instanceId)) return false; // TPM, security, anti-cheat
        if (AllowedSystemDevices.Keys.Any(k => instanceId.StartsWith(k, StringComparison.OrdinalIgnoreCase))) return true;
        return AllowedClasses.Contains(pnpClass);
    }

    public static string Note(string instanceId, string pnpClass) =>
        AllowedSystemDevices.FirstOrDefault(k => instanceId.StartsWith(k.Key, StringComparison.OrdinalIgnoreCase)).Value
        ?? pnpClass switch
        {
            "Net" => "Network adapter. Turning off the one you're connected with drops your internet.",
            "MEDIA" or "AudioEndpoint" => "Audio device. Off = it disappears from Sound settings.",
            "Bluetooth" => "Bluetooth. Off = Bluetooth headsets, controllers and mice stop working.",
            "Camera" or "Image" => "Camera or scanner.",
            _ => "",
        };
}
