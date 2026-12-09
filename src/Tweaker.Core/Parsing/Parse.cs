using System.Globalization;
using Tweaker.Core.Model;

namespace Tweaker.Core.Parsing;

/// <summary>Pure parsers for values the probes read. Kept here so they are unit-tested.</summary>
public static class Parse
{
    /// <summary>CIM DATETIME, e.g. "20231015000000.000000-000". Only the date part is used.</summary>
    public static DateOnly? CimDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 8) return null;
        return DateOnly.TryParseExact(value[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;
    }

    /// <summary>ISO date as returned by MSFT_NetAdapter.DriverDate, e.g. "2023-05-12".</summary>
    public static DateOnly? IsoDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;
    }

    /// <summary>PCI vendor from a PnP device id such as PCI\VEN_10DE&amp;DEV_2684...</summary>
    public static string? GpuVendor(string? pnpDeviceId, string? fallbackName)
    {
        var id = pnpDeviceId?.ToUpperInvariant() ?? "";
        if (id.Contains("VEN_10DE")) return "NVIDIA";
        if (id.Contains("VEN_1002")) return "AMD";
        if (id.Contains("VEN_8086")) return "Intel";
        var n = fallbackName ?? "";
        if (n.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
        if (n.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || n.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (n.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel";
        return null;
    }

    // SMBIOS System Enclosure "Chassis Type" codes (DMTF SMBIOS spec, type 3).
    private static readonly HashSet<int> LaptopChassis = [8, 9, 10, 11, 14, 30, 31, 32];
    private static readonly HashSet<int> DesktopChassis = [3, 4, 5, 6, 7, 13, 15, 16, 24, 35, 36];

    public static ChassisInfo Chassis(IReadOnlyList<int> codes, bool? hasBattery)
    {
        if (codes.Any(LaptopChassis.Contains))
            return new(ChassisKind.Laptop, codes, hasBattery, "SMBIOS chassis type");
        if (codes.Any(DesktopChassis.Contains))
            return new(ChassisKind.Desktop, codes, hasBattery, "SMBIOS chassis type");
        // Many DIY boards report "Other"/"Unknown". A battery hints at a laptop, but a USB UPS can also show
        // up as a battery, so this stays Unknown rather than guessing Desktop.
        if (hasBattery == true)
            return new(ChassisKind.Laptop, codes, hasBattery, "battery present (chassis type not conclusive)");
        return new(ChassisKind.Unknown, codes, hasBattery, "chassis type not conclusive");
    }

    /// <summary>SMBIOS memory type (Win32_PhysicalMemory.SMBIOSMemoryType).</summary>
    public static string? MemoryGeneration(int? smbiosType) => smbiosType switch
    {
        24 => "DDR3",
        26 => "DDR4",
        34 => "DDR5",
        _ => null,
    };

    public static string? StorageMediaType(int? v) => v switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", 0 => "Unspecified", _ => null };

    public static string? StorageBusType(int? v) => v switch
    {
        1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 7 => "USB", 8 => "RAID", 9 => "iSCSI", 10 => "SAS",
        11 => "SATA", 12 => "SD", 14 => "Virtual", 16 => "Storage Spaces", 17 => "NVMe", _ => v is null ? null : $"Other ({v})",
    };

    public static string? StorageHealth(int? v) => v switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", 5 => "Unknown", _ => null };

    /// <summary>NDIS_PHYSICAL_MEDIUM from MSFT_NetAdapter.NdisPhysicalMedium, with a description fallback.</summary>
    public static string NetworkKind(int? ndisPhysicalMedium, string? description)
    {
        switch (ndisPhysicalMedium)
        {
            case 14: return "Ethernet";
            case 9: return "Wi-Fi";
            case 10: return "Bluetooth";
        }
        var d = description ?? "";
        if (d.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) || d.Contains("Wireless", StringComparison.OrdinalIgnoreCase)
            || d.Contains("802.11", StringComparison.OrdinalIgnoreCase)) return "Wi-Fi";
        if (d.Contains("Ethernet", StringComparison.OrdinalIgnoreCase) || d.Contains("GbE", StringComparison.OrdinalIgnoreCase)) return "Ethernet";
        return "Other";
    }

    /// <summary>
    /// Microcode from HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0 "Update Revision".
    /// For Intel the revision is commonly read from the high DWORD. This interpretation is marked
    /// needs_verification in the report: compare with HWiNFO or CPU-Z before relying on it.
    /// </summary>
    public static (string? Raw, string? Interpreted) Microcode(byte[]? value, string? manufacturer)
    {
        if (value is null || value.Length == 0) return (null, null);
        var raw = Convert.ToHexString(value);
        string? interp = null;
        if (value.Length >= 8 && (manufacturer?.Contains("Intel", StringComparison.OrdinalIgnoreCase) ?? false))
            interp = "0x" + BitConverter.ToUInt32(value, 4).ToString("X", CultureInfo.InvariantCulture);
        return (raw, interp);
    }
}
