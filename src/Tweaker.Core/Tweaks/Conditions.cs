using Tweaker.Core.Health;
using Tweaker.Core.Model;

namespace Tweaker.Core.Tweaks;

/// <summary>What a tweak acts on: the whole system (""), one monitor, one network adapter or one startup entry.</summary>
public sealed record TweakTarget(string Id, string Label)
{
    public static readonly TweakTarget System = new("", "");
}

/// <summary>Named conditions used by applies_when / blocked_when, evaluated against the inventory.</summary>
public static class Conditions
{
    public static readonly IReadOnlySet<string> Known = new HashSet<string>
    {
        "always", "display.below_max_refresh", "cpu.amd", "cpu.amd_multi_ccd", "cpu.intel_13_14_desktop",
        "power.high_or_ultimate", "chassis.laptop", "chassis.desktop", "memory.below_rated", "memory.partial_slots",
        "gpu.nvidia", "gpu.amd", "gpu.intel", "windows11", "windows10", "storage.ssd", "storage.hdd",
    };

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Debloat = new(TweakCatalog.LoadDebloatList);

    public static IReadOnlyList<TweakTarget> Targets(TweakDefinition t, SystemInventory inv) => t.Target switch
    {
        "display" => inv.Displays.Select(d => new TweakTarget(d.DeviceName, d.MonitorName ?? d.DeviceName)).ToList(),
        "adapter" => inv.NetworkAdapters
            .Where(n => n.Kind == "Ethernet" && n.Name is not null)
            .Select(n => new TweakTarget(n.Name!, n.Description ?? n.Name!)).ToList(),
        "startup" => StartupTargets(inv),
        // Only apps on the curated debloat list that are installed for this user. Target id = package name.
        "appx" => inv.InstalledApps
            .Where(a => Debloat.Value.ContainsKey(a.Name))
            .OrderBy(a => Debloat.Value[a.Name])
            .Select(a => new TweakTarget(a.Name, Debloat.Value[a.Name])).ToList(),
        // One row per AMD card, targeting that card's driver settings. Target id = class subkey ("0000").
        "amdgpu" => inv.Gpus.Where(g => g is { IsPhysical: true, Vendor: "AMD", DriverKey: not null })
            .Select(g => new TweakTarget(g.DriverKey!, g.Name ?? "AMD graphics")).ToList(),
        "hosts" => [], // edited on the Hosts page, never offered as a tweak row
        "pcidevice" or "netprop" or "netdns" or "netip" => [], // set per device / adapter on the Devices tab
        "service" => ServiceList.For(t).Select(sv => new TweakTarget(sv.Name, sv.Label)).ToList(),
        "regvalues" => RegistryValueList.For(t).Select(v => new TweakTarget(v.Id, v.Label)).ToList(),
        _ => [TweakTarget.System],
    };

    /// <summary>
    /// Startup entries the startup tweak may act on. Target id is "HIVE|KEY|ValueName", where KEY is the
    /// StartupApproved subkey (Run, Run32 or StartupFolder). Security and anti-cheat entries are never offered.
    /// </summary>
    private static List<TweakTarget> StartupTargets(SystemInventory inv) =>
        inv.StartupEntries.Where(e => !IsProtectedStartup(e)).Select(StartupTarget).OfType<TweakTarget>().ToList();

    /// <summary>Security and anti-cheat startup entries (product rule 6) are shown but never changed.</summary>
    public static bool IsProtectedStartup(StartupEntry e) => TweakCatalog.IsForbidden(e.Name + " " + e.Command);

    /// <summary>"HIVE|KEY|ValueName" for a startup entry, where KEY is Run, Run32 or StartupFolder.</summary>
    public static TweakTarget? StartupTarget(StartupEntry e)
    {
        var (hive, key, name) = e.Location switch
        {
            "Registry · just you" => ("HKCU", "Run", e.Name),
            "Registry · all users" => ("HKLM", "Run", e.Name),
            "Registry · all users (32-bit)" => ("HKLM", "Run32", e.Name),
            "Startup folder · just you" => ("HKCU", "StartupFolder", Path.GetFileName(e.Command)),
            "Startup folder · all users" => ("HKLM", "StartupFolder", Path.GetFileName(e.Command)),
            _ => ("", "", ""),
        };
        return hive.Length > 0 ? new TweakTarget($"{hive}|{key}|{name}", e.Name) : null;
    }

    public static bool Evaluate(string condition, SystemInventory inv, TweakTarget target) => condition switch
    {
        "always" => true,
        "display.below_max_refresh" =>
            inv.Displays.FirstOrDefault(d => d.DeviceName == target.Id) is { CurrentHz: int cur, MaxHzAtCurrentResolution: int max }
            && max > cur + 1,
        "cpu.amd" => CpuRules.IsAmd(inv.Cpu?.Manufacturer ?? inv.Cpu?.Name),
        "cpu.amd_multi_ccd" => CpuRules.IsAmd(inv.Cpu?.Manufacturer ?? inv.Cpu?.Name) && inv.Cpu?.L3CacheDomains > 1,
        "cpu.intel_13_14_desktop" => CpuRules.IsIntel13or14GenDesktop(inv.Cpu?.Name),
        "power.high_or_ultimate" => Interpret.IsHighOrUltimate(inv.Power?.ActiveSchemeGuid),
        "chassis.laptop" => inv.Chassis?.Kind == ChassisKind.Laptop,
        "chassis.desktop" => inv.Chassis?.Kind == ChassisKind.Desktop,
        "memory.below_rated" => inv.Memory?.Modules.Any(m =>
            m.ConfiguredSpeedMTs is int c && MemorySpeed.FromPartNumber(m.PartNumber, m.Generation) is { } h
            && MemorySpeed.BelowRated(c, h.SpeedMTs)) == true,
        "memory.partial_slots" => inv.Memory is { SlotCount: int s, Modules.Count: > 0 } m2 && m2.Modules.Count < s,
        "gpu.nvidia" => inv.Gpus.Any(g => g.IsPhysical && g.Vendor == "NVIDIA"),
        "gpu.amd" => inv.Gpus.Any(g => g.IsPhysical && g.Vendor == "AMD"),
        "gpu.intel" => inv.Gpus.Any(g => g.IsPhysical && g.Vendor == "Intel"),
        "windows11" => inv.Os?.Build >= 22000,
        "windows10" => inv.Os?.Build is >= 10240 and < 22000,
        "storage.ssd" => inv.Disks.Any(d => d.MediaType == "SSD"),
        "storage.hdd" => inv.Disks.Any(d => d.MediaType == "HDD"),
        _ => false,
    };

    /// <summary>Whether the tweak applies, and a plain-language reason when it doesn't.</summary>
    public static (bool Applies, string? Reason) Check(TweakDefinition t, SystemInventory inv, TweakTarget target)
    {
        var blocked = t.BlockedWhen.FirstOrDefault(c => Evaluate(c, inv, target));
        if (blocked is not null) return (false, Explain(blocked, blocked: true));
        var missing = t.AppliesWhen.FirstOrDefault(c => !Evaluate(c, inv, target));
        if (missing is not null) return (false, Explain(missing, blocked: false));
        return (true, null);
    }

    private static string Explain(string condition, bool blocked) => (condition, blocked) switch
    {
        ("chassis.laptop", true) => "Not for laptops. See the laptop guide instead.",
        ("display.below_max_refresh", false) => "Already running at its highest refresh rate.",
        ("cpu.amd_multi_ccd", false) => "Only for AMD processors with two CCDs. Yours has one, so core parking doesn't apply.",
        ("cpu.amd", false) => "Only for AMD processors.",
        ("cpu.intel_13_14_desktop", false) => "Only for Intel 13th/14th-gen desktop processors.",
        ("power.high_or_ultimate", false) => "Your power plan isn't High or Ultimate Performance, so there's nothing to fix.",
        ("memory.below_rated", false) => "Your RAM already runs at its rated speed (or the rating can't be read from the part number).",
        ("memory.partial_slots", false) => "All memory slots are filled.",
        ("chassis.laptop", false) => "Only for laptops.",
        ("gpu.nvidia", false) => "Only for NVIDIA graphics cards.",
        ("gpu.amd", false) => "Only for AMD graphics cards.",
        ("gpu.intel", false) => "Only for Intel graphics.",
        ("windows11", false) => "Only on Windows 11.",
        ("windows10", false) => "Only on Windows 10.",
        ("storage.ssd", false) => "Only for PCs with an SSD.",
        ("storage.hdd", false) => "Only for PCs with a hard drive (HDD).",
        _ => blocked ? $"Blocked on this PC ({condition})." : $"Doesn't apply to this PC ({condition}).",
    };
}
