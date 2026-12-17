using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Tweaker.Probes;

/// <summary>
/// Current and maximum PCIe link of one device, read with the documented Get-PnpDeviceProperty
/// (DEVPKEY_PciDevice_CurrentLinkSpeed / CurrentLinkWidth / MaxLinkSpeed / MaxLinkWidth). Read-only; null if Windows doesn't report it.
/// </summary>
public static partial class PcieLink
{
    [GeneratedRegex(@"^[A-Za-z0-9&_\\\-\.\{\}]+$")]
    private static partial Regex SafeId();

    private static string? Gen(int? code) => code switch
    {
        1 => "1.0", 2 => "2.0", 3 => "3.0", 4 => "4.0", 5 => "5.0", 6 => "6.0", _ => null,
    };

    // Asked from Windows' device manager directly: starting PowerShell for these four numbers took about two seconds.
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
    private static extern int LocateDevNode(out uint devInst, string deviceId, int flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern int GetDevNodeProperty(uint devInst, in PropertyKey key, out uint type, out int value, ref int size, int flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(uint id)
    {
        public Guid Category = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"); // DEVPKEY_PciDevice_*
        public uint Id = id;
    }

    public static string? Read(string pnpDeviceId)
    {
        if (!SafeId().IsMatch(pnpDeviceId)) return null;
        try
        {
            if (LocateDevNode(out var node, pnpDeviceId, 0) != 0) return null;
            int? Get(uint id)
            {
                var size = sizeof(int);
                return GetDevNodeProperty(node, new PropertyKey(id), out _, out var v, ref size, 0) == 0 ? v : null;
            }
            var (cs, cw, ms, mw) = (Get(9), Get(10), Get(11), Get(12));
            if (Gen(cs) is not { } now || cw is null) return null;
            var max = Gen(ms) is { } g && mw is int w ? $" (max PCIe {g} x{w})" : "";
            return $"PCIe {now} x{cw}{max}";
        }
        catch { return null; }
    }
}
