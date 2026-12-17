using System.Diagnostics;
using System.Net.NetworkInformation;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Nagle's algorithm and delayed ACK for one adapter: TcpAckFrequency = 1 and TCPNoDelay = 1 under
/// Tcpip\Parameters\Interfaces\{adapter GUID}. Value "on" (both set) or absent (Windows defaults). TCP only.
/// </summary>
public sealed class TcpNagleProvider : ISettingProvider
{
    public string Kind => "tcp.nagle";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Quote(string s) => Tweaker.Core.PowerShellText.Quote(s);

    private static string KeyScript(TweakTarget target)
    {
        if (!NetIds.IsAlias(target.Id)) throw new InvalidOperationException("Bad adapter name.");
        return $"$g = (Get-NetAdapter -Name {Quote(target.Id)} -ErrorAction Stop).InterfaceGuid; " +
               "$k = \"HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\$g\"; ";
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var r = NetAdapterAdvancedProvider.RunPowerShell(KeyScript(target) +
            "if (-not (Test-Path -LiteralPath $k)) { 'none' } else { $p = Get-ItemProperty $k -ErrorAction SilentlyContinue; \"$($p.TcpAckFrequency)|$($p.TCPNoDelay)\" }").Trim();
        // Adapters with no TCP/IP of their own (some virtual and teamed ones) have no key, so there is nothing to set.
        if (r == "none") throw new NotSupportedException("This adapter has no TCP/IP settings of its own.");
        return r == "|" ? SettingValue.Absent : r == "1|1" ? SettingValue.Of("on") : SettingValue.Of(r);
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of("on");

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        string body;
        if (!value.Exists) body = "Remove-ItemProperty $k -Name TcpAckFrequency, TCPNoDelay -ErrorAction SilentlyContinue";
        else if (value.Value == "on") body = "Set-ItemProperty $k -Name TcpAckFrequency -Value 1 -Type DWord; Set-ItemProperty $k -Name TCPNoDelay -Value 1 -Type DWord";
        else
        {
            // Restoring an earlier "ack|nodelay" pair someone else set.
            var parts = (value.Value ?? "").Split('|');
            if (parts.Length != 2 || !parts.All(x => x.Length == 0 || int.TryParse(x, out _))) throw new InvalidOperationException("Bad value.");
            body = (parts[0].Length > 0 ? $"Set-ItemProperty $k -Name TcpAckFrequency -Value {parts[0]} -Type DWord; " : "Remove-ItemProperty $k -Name TcpAckFrequency -ErrorAction SilentlyContinue; ")
                 + (parts[1].Length > 0 ? $"Set-ItemProperty $k -Name TCPNoDelay -Value {parts[1]} -Type DWord" : "Remove-ItemProperty $k -Name TCPNoDelay -ErrorAction SilentlyContinue");
        }
        NetAdapterAdvancedProvider.RunPowerShell(KeyScript(target) + body);
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value switch
    {
        null => "Windows default (delayed ACK, Nagle on)",
        "on" => "ACK every packet, Nagle off",
        var v => $"TcpAckFrequency|TCPNoDelay = {v}",
    };
}

/// <summary>Read-only latency test: 20 pings to the default gateway and to 1.1.1.1, reporting average, worst and jitter.</summary>
public sealed class LatencyTestAction : IActionProvider
{
    public string Kind => "net.latency-test";

    public string Describe() => "20 pings each to your router and to 1.1.1.1";

    public string Run(Action<string> progress)
    {
        var gateway = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().GatewayAddresses)
            .Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
        var results = new List<string>();
        foreach (var (name, host) in new[] { ("Router", gateway?.ToString()), ("Internet (1.1.1.1)", "1.1.1.1") })
        {
            if (host is null) { results.Add($"{name}: no gateway found"); continue; }
            progress($"Pinging {name} {host} 20 times");
            using var ping = new Ping();
            var times = new List<long>();
            var lost = 0;
            for (var i = 0; i < 20; i++)
            {
                try
                {
                    var r = ping.Send(host, 1000);
                    if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); else lost++;
                }
                catch (PingException) { lost++; }
                Thread.Sleep(100);
            }
            if (times.Count == 0) { results.Add($"{name}: no replies"); continue; }
            var jitter = times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Average();
            results.Add($"{name}: avg {times.Average():0} ms, worst {times.Max()} ms, jitter {jitter:0.#} ms, lost {lost}/20");
        }
        return string.Join(" · ", results);
    }
}

/// <summary>Builds Windows' own Wi-Fi report (netsh wlan show wlanreport, administrator) and opens it.</summary>
public sealed class WlanReportAction : IActionProvider
{
    public string Kind => "net.wlan-report";

    private static string ReportPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WlanReport", "wlan-report-latest.html");

    public string Describe() => File.Exists(ReportPath) ? $"Last report: {File.GetLastWriteTime(ReportPath):d MMM HH:mm}" : "No report yet";

    public string Run(Action<string> progress)
    {
        progress("netsh wlan show wlanreport");
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("netsh.exe"), "wlan show wlanreport")
        {
            UseShellExecute = true, Verb = ProcessElevator.IsProcessElevated() ? "" : "runas", WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start netsh.");
            p.WaitForExit(120_000);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("You declined the administrator prompt, so no report was made.");
        }
        if (!File.Exists(ReportPath)) throw new InvalidOperationException("Windows didn't create a report (no Wi-Fi adapter?).");
        Process.Start(new ProcessStartInfo(ReportPath) { UseShellExecute = true })?.Dispose();
        return $"Report opened: {ReportPath}";
    }
}
