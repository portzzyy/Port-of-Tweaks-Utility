using System.Collections.ObjectModel;
using System.ComponentModel;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed record NetChoiceVm(NetPropertyVm Property, string Label, string Value, bool IsCurrent);

public sealed class NetPropertyVm(NetAdapterVm adapter, NetProperty p)
{
    public NetAdapterVm Adapter { get; } = adapter;
    public NetProperty Property { get; } = p;
    public string Name => Property.DisplayName;
    public string Current => string.IsNullOrEmpty(Property.DisplayValue) ? "(not set)" : Property.DisplayValue;
    public bool Editable => Property.ValidRegistry.Count > 1 && Property.ValidRegistry.Count == Property.ValidDisplay.Count
                            && !NetIds.ReadOnlyKeywords.Contains(Property.Keyword) && NetIds.IsKeyword(Property.Keyword);
    public bool ReadOnly => !Editable;
    public IReadOnlyList<NetChoiceVm> Choices => Editable
        ? Property.ValidDisplay.Select((d, i) => new NetChoiceVm(this, d, Property.ValidRegistry[i], Property.ValidRegistry[i] == Property.RegistryValue)).ToList()
        : [];
    /// <summary>Short note for options gamers ask about, from the standard keyword's documented purpose.</summary>
    public string Hint => Property.Keyword.ToUpperInvariant() switch
    {
        "*INTERRUPTMODERATION" => "Off = each packet handled right away (lower latency, more CPU).",
        "*EEE" or "ADVANCEDEEE" or "ENABLEGREENETHERNET" or "POWERSAVINGMODE" or "GIGALITE" or "LOWPOWERENABLE" =>
            "Power saving. Off avoids wake-up delays and link drops.",
        "*FLOWCONTROL" => "Pause frames when a buffer fills. Usually leave on.",
        "*SPEEDDUPLEX" => "Leave on Auto Negotiation unless the link is wrong; a bad choice drops the connection.",
        "*JUMBOPACKET" => "Leave off for internet gaming; every device on the path must support it.",
        "ROAMNEEDINDICATETH" => "Lower = Wi-Fi stays on its access point longer instead of hunting for a better one.",
        "*WAKEONMAGICPACKET" or "*WAKEONPATTERN" or "WAKEONPATTERN" or "S5WAKEONLAN" => "Lets the network wake the PC.",
        _ => "",
    };
    public bool HasHint => Hint.Length > 0;
}

public sealed class NetAdapterVm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public required NetAdapterDetail Adapter { get; init; }
    public List<NetPropertyVm> Properties { get; set; } = [];
    public string Title => $"{Adapter.Alias} · {Adapter.Description}";
    public string Subtitle => $"{Adapter.Kind} · {Adapter.Status}";
    public string DnsText => Adapter.DnsIsAutomatic
        ? $"Automatic{(Adapter.Dns.Count > 0 ? $" ({string.Join(", ", Adapter.Dns)})" : "")}"
        : string.Join(", ", Adapter.Dns);
    public string CurrentDnsValue => Adapter.DnsIsAutomatic ? "auto" : string.Join(",", Adapter.Dns);
    public IReadOnlyList<DnsChoiceVm> DnsChoices =>
        NetIds.DnsPresets.Select(p => new DnsChoiceVm(this, p.Name, p.Servers, p.Servers == CurrentDnsValue)).ToList();

    public string IpText => Adapter.Dhcp
        ? $"Automatic (DHCP){(Adapter.Address is { } a ? $" · now {a}/{Adapter.Prefix} via {Adapter.Gateway ?? "no gateway"}" : " · no address yet")}"
        : $"Static {Adapter.Address}/{Adapter.Prefix}, gateway {Adapter.Gateway}";
    public bool IsDhcp => Adapter.Dhcp;
    public bool IsStatic => !Adapter.Dhcp;

    // The static IP form starts filled with what the adapter has now, so "Set static" keeps the same address.
    private string? _ipAddress, _ipMask, _ipGateway;
    public string IpAddress { get => _ipAddress ?? Adapter.Address ?? ""; set { _ipAddress = value; PropertyChanged?.Invoke(this, new(nameof(IpAddress))); } }
    public string IpMask { get => _ipMask ?? (Adapter.Prefix?.ToString() ?? "24"); set { _ipMask = value; PropertyChanged?.Invoke(this, new(nameof(IpMask))); } }
    public string IpGateway { get => _ipGateway ?? Adapter.Gateway ?? ""; set { _ipGateway = value; PropertyChanged?.Invoke(this, new(nameof(IpGateway))); } }

    private string _customDns = "";
    public string CustomDns { get => _customDns; set { _customDns = value; PropertyChanged?.Invoke(this, new(nameof(CustomDns))); } }
}

public sealed record DnsChoiceVm(NetAdapterVm Adapter, string Label, string Value, bool IsCurrent);

public sealed partial class MainViewModel
{
    public ObservableCollection<NetAdapterVm> NetAdapterRows { get; } = [];

    private string _netStatus = "";
    public string NetStatus { get => _netStatus; private set => Set(ref _netStatus, value); }

    public async Task LoadNetAdaptersAsync()
    {
        NetStatus = "Reading network adapters…";
        List<NetAdapterDetail> list;
        try { list = await Task.Run(NetAdapters.List); }
        catch (Exception ex) { NetStatus = $"Couldn't read network adapters: {ex.Message}"; return; }
        NetAdapterRows.Clear();
        foreach (var a in list)
        {
            var vm = new NetAdapterVm { Adapter = a };
            vm.Properties = a.Properties.OrderBy(p => p.DisplayName).Select(p => new NetPropertyVm(vm, p)).ToList();
            NetAdapterRows.Add(vm);
        }
        NetStatus = list.Count == 0 ? "No Ethernet or Wi-Fi adapters found."
            : "Pick a value to change it. Each change saves the old value (undo from Changes), asks for admin once, and the adapter reconnects for a few seconds.";
    }

    private Task ApplyNetAsync(string tweakId, TweakTarget target, SettingValue value, string title) =>
        RunAsync(title, report => _engine!.Apply(Def(tweakId)!, target, Inventory!, report, value).Success)
            .ContinueWith(_ => App.Current.Dispatcher.Invoke(() => _ = LoadNetAdaptersAsync()));

    public Task SetNetOptionAsync(NetChoiceVm c) =>
        ApplyNetAsync("net.adapter-option",
            new TweakTarget(NetIds.PropertyTarget(c.Property.Adapter.Adapter.Alias, c.Property.Property.Keyword), $"{c.Property.Adapter.Adapter.Alias}: {c.Property.Name}"),
            SettingValue.Of(c.Value), $"{c.Property.Name} → {c.Label} ({c.Property.Adapter.Adapter.Alias})");

    /// <summary>
    /// Static IPv4. With DHCP off, Windows also stops getting DNS servers from the router, so when DNS is automatic
    /// the servers the router handed out are pinned too, keeping name lookups working.
    /// </summary>
    public Task SetStaticIpAsync(NetAdapterVm a, string value) =>
        RunAsync($"Static IP {value.Replace("/", " / ")} ({a.Adapter.Alias})", report =>
        {
            var ok = _engine!.Apply(Def("net.ipv4-address")!, new TweakTarget(a.Adapter.Alias, $"{a.Adapter.Alias} IPv4"), Inventory!, report, SettingValue.Of(value)).Success;
            if (ok && a.Adapter.DnsIsAutomatic)
            {
                var keep = a.Adapter.Dns.Count > 0 ? string.Join(",", a.Adapter.Dns.Take(2)) : value.Split('/')[2];
                if (NetIds.NormalizeDns(keep) is { } dns && dns != "auto")
                {
                    report(new EngineStep(StepKind.Working, $"DHCP is off, so pinning the DNS servers the router gave ({dns.Replace(",", ", ")})", DateTimeOffset.Now));
                    ok &= _engine.Apply(Def("net.dns-ipv4")!, new TweakTarget(a.Adapter.Alias, $"{a.Adapter.Alias} DNS"), Inventory!, report, SettingValue.Of(dns)).Success;
                }
            }
            return ok;
        }).ContinueWith(_ => App.Current.Dispatcher.Invoke(() => _ = LoadNetAdaptersAsync()));

    public Task SetDhcpAsync(NetAdapterVm a) =>
        ApplyNetAsync("net.ipv4-address", new TweakTarget(a.Adapter.Alias, $"{a.Adapter.Alias} IPv4"), SettingValue.Of("dhcp"), $"Automatic IP (DHCP) ({a.Adapter.Alias})");

    public Task SetDnsAsync(NetAdapterVm a, string value, string label) =>
        ApplyNetAsync("net.dns-ipv4", new TweakTarget(a.Adapter.Alias, $"{a.Adapter.Alias} DNS"),
            SettingValue.Of(value), $"DNS → {label} ({a.Adapter.Alias})");
}
