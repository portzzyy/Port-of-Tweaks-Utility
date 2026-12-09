using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tweaker.Core.Tweaks;

/// <summary>A Windows service a "services" tweak can switch, from the built-in catalog.</summary>
public sealed record ListedService(string Name, string Label, string Note);

public static partial class ServiceList
{
    [GeneratedRegex(@"^[A-Za-z0-9_.\-]{1,80}$")]
    private static partial Regex SafeName();

    /// <summary>Services this app never changes, whatever the catalog says (anti-cheat and core Windows).</summary>
    public static readonly HashSet<string> NeverTouch = new(StringComparer.OrdinalIgnoreCase)
    {
        "vgc", "vgk", "FACEIT", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "Steam Client Service",
        "RpcSs", "DcomLaunch", "LSM", "SamSs", "EventLog", "Winmgmt", "PlugPlay", "Power", "BFE", "mpssvc",
        "CryptSvc", "Dhcp", "Dnscache", "nsi", "AudioSrv", "AudioEndpointBuilder", "Schedule", "ProfSvc", "UserManager",
        "TextInputManagementService", "WinDefend", "SecurityHealthService", "wscsvc", "TrustedInstaller",
    };

    public static IReadOnlyList<ListedService> For(TweakDefinition t)
    {
        if (t.Args.ValueKind != JsonValueKind.Object || !t.Args.TryGetProperty("services", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];
        return arr.EnumerateArray()
            .Select(v => new ListedService(
                v.GetProperty("name").GetString() ?? "",
                v.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "",
                v.TryGetProperty("note", out var n) ? n.GetString() ?? "" : ""))
            .Where(s => SafeName().IsMatch(s.Name) && !NeverTouch.Contains(s.Name))
            .ToList();
    }

    public static ListedService? Find(TweakDefinition t, string name) =>
        For(t).FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
