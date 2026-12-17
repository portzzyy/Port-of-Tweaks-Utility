using System.Diagnostics;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Startup type of one listed service. Read from the service's registry key (Start, DelayedAutostart);
/// changed with the documented `sc.exe config &lt;name&gt; start= ...`, which also handles protected service keys.
/// Values: "2" Automatic, "2d" Automatic (delayed), "3" Manual, "4" Disabled.
/// </summary>
public sealed class ServiceStartProvider : ISettingProvider
{
    public string Kind => "service.start";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static ListedService Service(TweakDefinition t, TweakTarget target) =>
        ServiceList.Find(t, target.Id) ?? throw new InvalidOperationException($"'{target.Id}' isn't on this list.");

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var s = Service(t, target);
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{s.Name}")
                      ?? throw new NotSupportedException("This service isn't installed on this PC.");
        var start = k.GetValue("Start") as int? ?? throw new NotSupportedException("This service has no startup type.");
        return SettingValue.Of(start == 2 && k.GetValue("DelayedAutostart") is int d && d != 0 ? "2d" : start.ToString());
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of(t.ArgString("value") ?? "4");

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var s = Service(t, target);
        var mode = value.Value switch
        {
            "2" => "auto", "2d" => "delayed-auto", "3" => "demand", "4" => "disabled",
            _ => throw new InvalidOperationException($"Unknown startup type '{value.Value}'."),
        };
        using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("sc.exe"))
        {
            ArgumentList = { "config", s.Name, "start=", mode },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start sc.exe.");
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(15_000);
        if (p.ExitCode != 0) throw new InvalidOperationException($"sc.exe couldn't change it: {output.Trim()}");

        // Disabling stops the service now; putting an automatic type back starts it now, so the user doesn't have to reboot
        // (for example after turning Print Spooler back on to print). Best effort: the startup type is what the journal verifies.
        if (value.Value == "4") RunSc("stop", s.Name);
        else if (value.Value is "2" or "2d") RunSc("start", s.Name);
    }

    private static void RunSc(string verb, string service)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("sc.exe"))
            {
                ArgumentList = { verb, service },
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            p?.StandardOutput.ReadToEnd();
            p?.WaitForExit(20_000);
        }
        catch { /* already stopped/running, or protected: not an error */ }
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value switch
    {
        "2" => "Automatic", "2d" => "Automatic (delayed start)", "3" => "Manual", "4" => "Disabled",
        null => "unknown", var v => $"Start = {v}",
    };
}

/// <summary>
/// Microsoft Defender real-time protection, via the documented Get-MpComputerStatus / Set-MpPreference.
/// Tamper Protection blocks this change by design; the user has to turn it off in Windows Security first.
/// </summary>
public sealed class DefenderRealtimeProvider : ISettingProvider
{
    public string Kind => "defender.realtime";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var s = NetAdapterAdvancedProvider.RunPowerShell("$s = Get-MpComputerStatus; \"$($s.RealTimeProtectionEnabled)|$($s.IsTamperProtected)\"").Trim();
        var parts = s.Split('|');
        if (parts.Length != 2) throw new InvalidOperationException("Windows Security didn't report its status.");
        return SettingValue.Of(parts[0].Equals("True", StringComparison.OrdinalIgnoreCase) ? "On" : "Off");
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of("Off");

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var tamper = NetAdapterAdvancedProvider.RunPowerShell("(Get-MpComputerStatus).IsTamperProtected").Trim();
        if (tamper.Equals("True", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Tamper Protection is on, so Windows blocks this. Turn it off in Windows Security > Virus & threat protection > Manage settings > Tamper Protection, then try again.");
        var disable = value.Value == "Off" ? "$true" : "$false";
        NetAdapterAdvancedProvider.RunPowerShell($"Set-MpPreference -DisableRealtimeMonitoring {disable} -ErrorAction Stop");
    }

    public string Describe(TweakDefinition t, SettingValue value) => $"Real-time protection: {value.Value ?? "unknown"}";
}
