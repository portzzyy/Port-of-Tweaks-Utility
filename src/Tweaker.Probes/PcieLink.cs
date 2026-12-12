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

    public static string? Read(string pnpDeviceId)
    {
        if (!SafeId().IsMatch(pnpDeviceId)) return null;
        var script =
            "$id='" + pnpDeviceId + "'; foreach($k in 'CurrentLinkSpeed','CurrentLinkWidth','MaxLinkSpeed','MaxLinkWidth'){ " +
            "$v=(Get-PnpDeviceProperty -InstanceId $id -KeyName ('DEVPKEY_PciDevice_'+$k) -ErrorAction SilentlyContinue).Data; \"$k=$v\" }";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell.exe")
            {
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", script },
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(8_000)) { try { p.Kill(true); } catch { } return null; }
            int? Get(string key) => Regex.Match(output, key + @"=(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
            var (cs, cw, ms, mw) = (Get("CurrentLinkSpeed"), Get("CurrentLinkWidth"), Get("MaxLinkSpeed"), Get("MaxLinkWidth"));
            if (Gen(cs) is not { } now || cw is null) return null;
            var max = Gen(ms) is { } g && mw is int w ? $" (max PCIe {g} x{w})" : "";
            return $"PCIe {now} x{cw}{max}";
        }
        catch { return null; }
    }
}
