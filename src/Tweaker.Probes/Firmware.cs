using System.Runtime.InteropServices;
using Microsoft.Win32;
using Tweaker.Core.Model;

namespace Tweaker.Probes;

/// <summary>
/// Read-only firmware facts a normal user can see: boot mode, Secure Boot state, TPM, and the size of each
/// GPU's largest memory window (BAR), which shows whether Resizable BAR is on.
/// </summary>
internal static class Firmware
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFirmwareType(out uint type);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_First_Log_Conf(out IntPtr logConf, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Next_Res_Des(out IntPtr resDes, IntPtr current, uint resourceId, out uint resourceType, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Res_Des_Data_Size(out uint size, IntPtr resDes, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Res_Des_Data(IntPtr resDes, byte[] buffer, uint size, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Free_Res_Des_Handle(IntPtr resDes);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Free_Log_Conf_Handle(IntPtr logConf);

    private const uint AllocLogConf = 2, ResTypeMem = 1, ResTypeMemLarge = 7;

    public static FirmwareInfo Read(IEnumerable<GpuInfo> gpus)
    {
        string? mode = GetFirmwareType(out var t) ? t switch { 1 => "Legacy BIOS (CSM)", 2 => "UEFI", _ => null } : null;

        bool? secureBoot = null;
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
            if (k?.GetValue("UEFISecureBootEnabled") is int v) secureBoot = v != 0;

        string? tpm = null;
        try
        {
            tpm = Wmi.Query(Wmi.Cimv2, "SELECT Name FROM Win32_PnPEntity WHERE PNPClass = 'SecurityDevices'")
                .Select(r => r.Str("Name")).FirstOrDefault(n => n?.Contains("Trusted Platform", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch { /* unknown */ }

        var bars = gpus.Where(g => g.IsPhysical && g.PnpDeviceId is not null)
            .Select(g => new GpuBar(g.Name ?? "GPU", LargestMemoryRange(g.PnpDeviceId!), g.VramBytes)).ToList();
        return new FirmwareInfo(mode, secureBoot, tpm, bars);
    }

    /// <summary>Largest memory range Windows assigned to the device (bytes), from its allocated resources.</summary>
    private static long? LargestMemoryRange(string deviceId)
    {
        if (CM_Locate_DevNodeW(out var dn, deviceId, 0) != 0) return null;
        if (CM_Get_First_Log_Conf(out var lc, dn, AllocLogConf) != 0) return null;
        long largest = 0;
        try
        {
            foreach (var type in new[] { ResTypeMem, ResTypeMemLarge })
            {
                var cur = lc;
                var owned = false;
                while (CM_Get_Next_Res_Des(out var rd, cur, type, out _, 0) == 0)
                {
                    if (owned) CM_Free_Res_Des_Handle(cur);
                    if (CM_Get_Res_Des_Data_Size(out var size, rd, 0) == 0 && size >= 24)
                    {
                        var buf = new byte[size];
                        if (CM_Get_Res_Des_Data(rd, buf, size, 0) == 0)
                        {
                            // MEM_DES / MEM_LARGE_DES: Count, Type (DWORDs), then Alloc_Base and Alloc_End (QWORDs).
                            var start = BitConverter.ToUInt64(buf, 8);
                            var end = BitConverter.ToUInt64(buf, 16);
                            if (end > start) largest = Math.Max(largest, (long)Math.Min(end - start + 1, long.MaxValue));
                        }
                    }
                    cur = rd;
                    owned = true;
                }
                if (owned) CM_Free_Res_Des_Handle(cur);
            }
        }
        finally { CM_Free_Log_Conf_Handle(lc); }
        return largest > 0 ? largest : null;
    }
}
