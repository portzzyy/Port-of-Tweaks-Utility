using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Probes;

/// <summary>Read-only list of PCI devices with their MSI and interrupt affinity/priority registry values.</summary>
public static class PciDevices
{
    public static List<PciDevice> List()
    {
        var rows = Wmi.Query(Wmi.Cimv2, "SELECT Name, DeviceID, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE DeviceID LIKE 'PCI\\\\%'");
        var list = new List<PciDevice>();
        foreach (var r in rows)
        {
            var id = r.Str("DeviceID");
            var name = r.Str("Name") ?? id ?? "";
            if (id is null || !PciIds.IsValid(id) || PciIds.IsInfrastructure(name)) continue;
            list.Add(Read(id, name, r.Str("PNPClass") ?? "", r.Int("ConfigManagerErrorCode") != 22));
        }
        return list.OrderBy(d => d.PnpClass).ThenBy(d => d.Name).ToList();
    }

    /// <summary>Present non-PCI devices this app may turn off (PCI devices are listed with their interrupt settings).</summary>
    public static List<PnpDevice> Disableable()
    {
        var rows = Wmi.Query(Wmi.Cimv2, "SELECT Name, DeviceID, PNPClass, ConfigManagerErrorCode, Present FROM Win32_PnPEntity");
        return rows
            .Where(r => r.Bool("Present") != false)
            .Select(r => (Id: r.Str("DeviceID") ?? "", Name: r.Str("Name") ?? "", Cls: r.Str("PNPClass") ?? "", Code: r.Int("ConfigManagerErrorCode")))
            .Where(r => !r.Id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) && r.Name.Length > 0 && DeviceRules.CanDisable(r.Id, r.Cls))
            .Select(r => new PnpDevice(r.Id, r.Name, r.Cls, r.Code != 22))
            .OrderBy(d => d.PnpClass == "System" ? 0 : 1).ThenBy(d => d.PnpClass).ThenBy(d => d.Name)
            .ToList();
    }

    /// <summary>Class and disabled state (Device Manager problem code 22) of one present PCI device, or null.</summary>
    public static (string PnpClass, bool Disabled)? Status(string id)
    {
        if (!DeviceRules.IsInstanceId(id)) return null;
        var escaped = id.Replace(@"\", @"\\");
        var r = Wmi.Query(Wmi.Cimv2, $"SELECT PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE DeviceID = '{escaped}'").FirstOrDefault();
        return r is null ? null : (r.Str("PNPClass") ?? "", r.Int("ConfigManagerErrorCode") == 22);
    }

    public static PciDevice Read(string id, string name, string pnpClass, bool enabled)
    {
        bool? msi = null; int? limit = null, priority = null, policy = null; ulong? mask = null;
        try
        {
            using var im = Registry.LocalMachine.OpenSubKey(PciIds.InterruptKey(id));
            using (var m = im?.OpenSubKey("MessageSignaledInterruptProperties"))
            {
                if (m?.GetValue("MSISupported") is int s) msi = s != 0;
                if (m?.GetValue("MessageNumberLimit") is int l) limit = l;
            }
            using (var a = im?.OpenSubKey("Affinity Policy"))
            {
                if (a?.GetValue("DevicePriority") is int p) priority = p;
                if (a?.GetValue("DevicePolicy") is int d) policy = d;
                var written = a?.GetValue("AssignmentSetOverride");
                if ((written is int n ? BitConverter.GetBytes(n) : written is long big ? BitConverter.GetBytes(big) : written) is byte[] b && b.Length > 0)
                {
                    var buf = new byte[8];
                    Array.Copy(b, buf, Math.Min(8, b.Length));
                    mask = BitConverter.ToUInt64(buf, 0);
                }
            }
        }
        catch { /* not readable: shown as unknown */ }
        return new PciDevice(id, name, pnpClass, enabled, msi, limit, priority, policy, mask);
    }
}
