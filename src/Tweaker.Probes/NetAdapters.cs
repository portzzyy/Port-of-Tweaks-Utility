using System.Diagnostics;
using System.Text.Json;
using Tweaker.Core.Tweaks;

namespace Tweaker.Probes;

/// <summary>Read-only: physical Ethernet and Wi-Fi adapters, every Advanced-tab option, and their IPv4 DNS servers.</summary>
public static class NetAdapters
{
    private const string Script = """
        $out = @()
        foreach ($a in Get-NetAdapter -Physical | Where-Object { $_.Status -ne 'Not Present' -and $_.InterfaceDescription -notmatch 'Bluetooth' }) {
          $props = @(Get-NetAdapterAdvancedProperty -Name $a.Name -ErrorAction SilentlyContinue | ForEach-Object {
            [pscustomobject]@{ D = $_.DisplayName; K = $_.RegistryKeyword; V = [string]$_.DisplayValue; R = [string](@($_.RegistryValue)[0]);
                               VD = @($_.ValidDisplayValues | ForEach-Object { [string]$_ }); VR = @($_.ValidRegistryValues | ForEach-Object { [string]$_ }) } })
          $dns = @((Get-DnsClientServerAddress -InterfaceAlias $a.Name -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses)
          $ns = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\$($a.InterfaceGuid)" -ErrorAction SilentlyContinue).NameServer
          $ipif = Get-NetIPInterface -InterfaceAlias $a.Name -AddressFamily IPv4 -ErrorAction SilentlyContinue
          $ip = Get-NetIPAddress -InterfaceAlias $a.Name -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.PrefixOrigin -ne 'WellKnown' } | Select-Object -First 1
          $gw = Get-NetRoute -InterfaceAlias $a.Name -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Select-Object -First 1
          $out += [pscustomobject]@{ A = $a.Name; Desc = $a.InterfaceDescription; M = [string]$a.PhysicalMediaType; S = [string]$a.Status;
                                     P = $props; Dns = $dns; Auto = [string]::IsNullOrWhiteSpace($ns);
                                     Dhcp = ([string]$ipif.Dhcp -ne 'Disabled'); Ip = [string]$ip.IPAddress; Pfx = [int]$ip.PrefixLength; Gw = [string]$gw.NextHop }
        }
        ConvertTo-Json -InputObject @($out) -Depth 5 -Compress
        """;

    public static List<NetAdapterDetail> List()
    {
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("powershell.exe"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", Script }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start PowerShell.");
        var json = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(60_000)) { p.Kill(); throw new TimeoutException("Reading network adapters took too long."); }
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        static List<string> Strings(JsonElement e) =>
            e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => x.ToString()).ToList() : [];
        return doc.RootElement.EnumerateArray().Select(a => new NetAdapterDetail(
            a.GetProperty("A").GetString() ?? "",
            a.GetProperty("Desc").GetString() ?? "",
            (a.GetProperty("M").GetString() ?? "").Contains("802.11") ? "Wi-Fi" : "Ethernet",
            a.GetProperty("S").GetString() ?? "",
            a.GetProperty("P").EnumerateArray().Select(x => new NetProperty(
                x.GetProperty("D").GetString() ?? "", x.GetProperty("K").GetString() ?? "",
                x.GetProperty("V").GetString() ?? "", x.GetProperty("R").GetString() ?? "",
                Strings(x.GetProperty("VD")), Strings(x.GetProperty("VR")))).ToList(),
            Strings(a.GetProperty("Dns")),
            a.GetProperty("Auto").GetBoolean(),
            a.GetProperty("Dhcp").GetBoolean(),
            NullIfEmpty(a.GetProperty("Ip").GetString()),
            a.GetProperty("Pfx").GetInt32() is var px and > 0 ? px : null,
            NullIfEmpty(a.GetProperty("Gw").GetString()))).ToList();
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) || s == "0.0.0.0" ? null : s;


}
