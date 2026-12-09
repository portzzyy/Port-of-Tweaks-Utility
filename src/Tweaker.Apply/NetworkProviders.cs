using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Any option on a network adapter's Advanced tab (Device Manager > adapter > Properties > Advanced), via the
/// documented Get/Set-NetAdapterAdvancedProperty. Target id "alias|keyword"; value = the option's registry value.
/// Only values the driver lists as valid are written.
/// </summary>
public sealed class NetAdapterPropertyProvider : ISettingProvider
{
    public string Kind => "net.property";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var (alias, keyword) = NetIds.ParsePropertyTarget(target.Id);
        var v = NetAdapterAdvancedProvider.RunPowerShell(
            $"$p = Get-NetAdapterAdvancedProperty -Name {Quote(alias)} -RegistryKeyword {Quote(keyword)} -ErrorAction SilentlyContinue; " +
            "if ($null -eq $p) { 'UNSUPPORTED' } else { [string](@($p.RegistryValue)[0]) }");
        if (v == "UNSUPPORTED") throw new NotSupportedException("This adapter's driver doesn't offer the option.");
        return SettingValue.Of(v);
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current; // picked on the Devices tab

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var (alias, keyword) = NetIds.ParsePropertyTarget(target.Id);
        var v = value.Value ?? throw new InvalidOperationException("A value is required.");
        NetAdapterAdvancedProvider.RunPowerShell(
            $"$p = Get-NetAdapterAdvancedProperty -Name {Quote(alias)} -RegistryKeyword {Quote(keyword)} -ErrorAction Stop; " +
            $"$valid = @($p.ValidRegistryValues | ForEach-Object {{ [string]$_ }}); " +
            $"if ($valid.Count -gt 0 -and $valid -notcontains {Quote(v)}) {{ throw 'The driver does not allow that value.' }}; " +
            $"Set-NetAdapterAdvancedProperty -Name {Quote(alias)} -RegistryKeyword {Quote(keyword)} -RegistryValue {Quote(v)} -ErrorAction Stop");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Exists ? $"value {value.Value}" : "not set";
}

/// <summary>IPv4 DNS servers of one adapter: "auto" (from the router / DHCP) or "a.b.c.d[,e.f.g.h]".</summary>
public sealed class DnsServersProvider : ISettingProvider
{
    public string Kind => "net.dns";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    private static string Alias(TweakTarget target) =>
        NetIds.IsAlias(target.Id) ? target.Id : throw new InvalidOperationException("Bad adapter name.");

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var a = Alias(target);
        var r = NetAdapterAdvancedProvider.RunPowerShell(
            $"$n = Get-NetAdapter -Name {Quote(a)} -ErrorAction Stop; " +
            "$ns = (Get-ItemProperty \"HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\$($n.InterfaceGuid)\" -ErrorAction SilentlyContinue).NameServer; " +
            "if ([string]::IsNullOrWhiteSpace($ns)) { 'auto' } else { ($ns -split '[ ,]' | Where-Object { $_ }) -join ',' }");
        return SettingValue.Of(r.Trim());
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var a = Alias(target);
        var v = NetIds.NormalizeDns(value.Value ?? "") ?? throw new InvalidOperationException("Enter one or two IPv4 addresses, like 1.1.1.1, 1.0.0.1.");
        var set = v == "auto"
            ? $"Set-DnsClientServerAddress -InterfaceAlias {Quote(a)} -ResetServerAddresses -ErrorAction Stop"
            : $"Set-DnsClientServerAddress -InterfaceAlias {Quote(a)} -ServerAddresses @({string.Join(",", v.Split(',').Select(Quote))}) -ErrorAction Stop";
        NetAdapterAdvancedProvider.RunPowerShell(set + "; Clear-DnsClientCache");
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        value.Value == "auto" ? "Automatic (router / ISP)"
        : NetIds.DnsPresets.FirstOrDefault(p => p.Servers == value.Value).Name is { } n ? $"{n} ({value.Value!.Replace(",", ", ")})"
        : value.Value?.Replace(",", ", ") ?? "unknown";
}
