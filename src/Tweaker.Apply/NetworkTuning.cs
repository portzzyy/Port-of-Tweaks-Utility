using System.ComponentModel;
using System.Diagnostics;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Global TCP/IP settings, read with Get-NetTCPSetting / Get-NetOffloadGlobalSetting and set with the documented
/// `netsh interface tcp set global`. Arg "param": "autotuning" (Receive Window Auto-Tuning) or "rss" (Receive Side Scaling).
/// </summary>
public sealed class TcpGlobalProvider : ISettingProvider
{
    public string Kind => "tcp.global";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["autotuning"] = ["normal", "disabled", "highlyrestricted", "restricted", "experimental"],
        ["rss"] = ["enabled", "disabled"],
        ["ecn"] = ["enabled", "disabled"],
        ["rsc"] = ["enabled", "disabled"],
        ["congestion"] = ["cubic", "bbr2", "newreno", "ctcp", "dctcp"],
    };

    private static string Param(TweakDefinition t) =>
        t.ArgString("param") is { } p && Allowed.ContainsKey(p) ? p : throw new InvalidDataException("Unknown TCP setting.");

    // All five settings come from one PowerShell start-up instead of one each.
    private static readonly ReadCache Settings = new(() => ReadCache.Parse(
        NetAdapterAdvancedProvider.RunPowerShell(
            "$t = Get-NetTCPSetting -SettingName Internet; $o = Get-NetOffloadGlobalSetting; " +
            "\"autotuning`t$($t.AutoTuningLevelLocal)\"; \"ecn`t$($t.EcnCapability)\"; \"congestion`t$($t.CongestionProvider)\"; " +
            "\"rss`t$($o.ReceiveSideScaling)\"; \"rsc`t$($o.ReceiveSegmentCoalescing)\""), 1));

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var p = Param(t);
        var v = Settings.Get(p) ?? throw new InvalidOperationException("Windows didn't report this setting.");
        // Get-NetTCPSetting may not name every congestion provider (BBR2 is newer than the cmdlet); netsh does.
        if (p == "congestion" && !Allowed[p].Contains(v.Trim().ToLowerInvariant())) v = CongestionFromNetsh() ?? v;
        return SettingValue.Of(v.Trim().ToLowerInvariant());
    }

    private static string? CongestionFromNetsh()
    {
        // The label is translated by Windows, the provider name after the colon is not.
        var m = System.Text.RegularExpressions.Regex.Match(
            NetAdapterAdvancedProvider.RunPowerShell("netsh int tcp show supplemental template=internet"),
            @":\s*(bbr2|cubic|newreno|ctcp|dctcp)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of(t.ArgString("value") ?? throw new InvalidDataException("Missing 'value'."));

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        Settings.Clear();
        var p = Param(t);
        var v = (value.Value ?? "").ToLowerInvariant();
        if (!Allowed[p].Contains(v)) throw new InvalidOperationException($"'{value.Value}' isn't a valid value.");
        string[] args = p switch
        {
            "autotuning" => ["interface", "tcp", "set", "global", $"autotuninglevel={v}"],
            "congestion" => ["interface", "tcp", "set", "supplemental", "template=internet", $"congestionprovider={v}"],
            "ecn" => ["interface", "tcp", "set", "global", $"ecncapability={v}"],
            _ => ["interface", "tcp", "set", "global", $"{p}={v}"], // rss / rsc
        };
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("netsh.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start netsh.");
        var output = proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
        proc.WaitForExit(15_000);
        if (proc.ExitCode != 0) throw new InvalidOperationException($"netsh failed: {output.Trim()}");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value switch
    {
        null or "" => "unknown",
        "bbr2" => "BBR2", "cubic" => "CUBIC", "newreno" => "NewReno", "ctcp" => "CTCP", "dctcp" => "DCTCP",
        var v => char.ToUpperInvariant(v[0]) + v[1..],
    };
}

/// <summary>
/// One-off network repair jobs from the command prompt, run elevated with fixed commands (never from user input).
/// "flushdns", "renew" or "reset" (the classic winsock + TCP/IP reset, release/renew and DNS flush).
/// </summary>
public sealed class NetworkRepairAction(string job) : IActionProvider
{
    public string Kind => "net.repair." + job;

    public static IEnumerable<NetworkRepairAction> All() => new[] { "flushdns", "renew", "reset", "arp" }.Select(j => new NetworkRepairAction(j));

    private string[] Commands => job switch
    {
        "flushdns" => ["ipconfig /flushdns"],
        "arp" => ["netsh interface ip delete arpcache"],
        "renew" => ["ipconfig /release", "ipconfig /renew", "ipconfig /flushdns"],
        "reset" => ["netsh winsock reset", "netsh int ip reset", "ipconfig /release", "ipconfig /renew", "ipconfig /flushdns"],
        _ => throw new InvalidOperationException("Unknown network job."),
    };

    public string Describe() => string.Join(" → ", Commands);

    public string Run(Action<string> progress)
    {
        foreach (var c in Commands) progress(c);
        var needsAdmin = job != "flushdns";
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("cmd.exe"), "/c " + string.Join(" & ", Commands))
        {
            WorkingDirectory = Environment.SystemDirectory, // cmd looks here first for netsh and ipconfig
            UseShellExecute = needsAdmin, Verb = needsAdmin && !ProcessElevator.IsProcessElevated() ? "runas" : "",
            CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start the command prompt.");
            if (!p.WaitForExit(120_000)) throw new TimeoutException("The commands took longer than 2 minutes.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("You declined the administrator prompt, so nothing was run.");
        }
        return job == "reset" ? "Network stack reset. Restart Windows to finish." : "Done.";
    }
}
