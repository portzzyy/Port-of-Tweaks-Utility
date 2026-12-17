using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// IPv4 address of one adapter: "dhcp" (automatic, from the router) or "address/prefix/gateway" (static), using the
/// documented New-NetIPAddress / Remove-NetIPAddress / Set-NetIPInterface cmdlets. DNS servers are a separate setting.
/// </summary>
public sealed class StaticIpProvider : ISettingProvider
{
    public string Kind => "net.ipv4";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Quote(string s) => Tweaker.Core.PowerShellText.Quote(s);

    private static string Alias(TweakTarget target) =>
        NetIds.IsAlias(target.Id) ? target.Id : throw new InvalidOperationException("Bad adapter name.");

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var a = Quote(Alias(target));
        var r = NetAdapterAdvancedProvider.RunPowerShell(
            $"$i = Get-NetIPInterface -InterfaceAlias {a} -AddressFamily IPv4 -ErrorAction Stop; " +
            "if ([string]$i.Dhcp -ne 'Disabled') { 'dhcp' } else { " +
            $"$ip = Get-NetIPAddress -InterfaceAlias {a} -AddressFamily IPv4 -PrefixOrigin Manual -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            $"$gw = Get-NetRoute -InterfaceAlias {a} -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "\"$($ip.IPAddress)/$($ip.PrefixLength)/$($gw.NextHop)\" }");
        return SettingValue.Of(r.Trim());
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current; // set on the Network tab

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var a = Quote(Alias(target));
        var v = value.Value ?? throw new InvalidOperationException("A value is required.");
        // Clear what's there first: manual addresses and the default route on this adapter.
        var clear = $"Get-NetIPAddress -InterfaceAlias {a} -AddressFamily IPv4 -PrefixOrigin Manual -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false; " +
                    $"Get-NetRoute -InterfaceAlias {a} -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Remove-NetRoute -Confirm:$false; ";
        if (v == "dhcp")
        {
            NetAdapterAdvancedProvider.RunPowerShell(clear +
                $"Set-NetIPInterface -InterfaceAlias {a} -AddressFamily IPv4 -Dhcp Enabled -ErrorAction Stop; " +
                $"Restart-NetAdapter -Name {a} -Confirm:$false");
            return;
        }
        var parts = v.Split('/');
        if (parts.Length != 3) throw new InvalidOperationException("Bad static IP value.");
        var (norm, problem) = NetIds.NormalizeStaticIp(parts[0], parts[1], parts[2]);
        if (norm is null) throw new InvalidOperationException(problem);
        var p = norm.Split('/');
        NetAdapterAdvancedProvider.RunPowerShell(clear +
            $"Set-NetIPInterface -InterfaceAlias {a} -AddressFamily IPv4 -Dhcp Disabled -ErrorAction Stop; " +
            $"New-NetIPAddress -InterfaceAlias {a} -AddressFamily IPv4 -IPAddress {Quote(p[0])} -PrefixLength {int.Parse(p[1])} -DefaultGateway {Quote(p[2])} -ErrorAction Stop | Out-Null");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value switch
    {
        "dhcp" => "Automatic (DHCP from the router)",
        null => "unknown",
        var v when v.Split('/') is [var ip, var pfx, var gw] => $"Static {ip}/{pfx}, gateway {gw}",
        var v => v,
    };
}
