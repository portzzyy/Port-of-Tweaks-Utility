using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Tweaker.Core.Tweaks;

/// <summary>One option on a network adapter's Advanced tab, with the values the driver allows.</summary>
public sealed record NetProperty(string DisplayName, string Keyword, string DisplayValue, string RegistryValue,
    IReadOnlyList<string> ValidDisplay, IReadOnlyList<string> ValidRegistry);

public sealed record NetAdapterDetail(string Alias, string Description, string Kind, string Status,
    IReadOnlyList<NetProperty> Properties, IReadOnlyList<string> Dns, bool DnsIsAutomatic,
    bool Dhcp = true, string? Address = null, int? Prefix = null, string? Gateway = null);

public static partial class NetIds
{
    [GeneratedRegex(@"^[A-Za-z0-9 _\-.()#*]{1,80}$")]
    private static partial Regex AliasPattern();

    [GeneratedRegex(@"^\*?[A-Za-z0-9_]{1,64}$")]
    private static partial Regex KeywordPattern();

    /// <summary>Options that would cut the connection or change the adapter's identity are shown but never changed.</summary>
    public static readonly HashSet<string> ReadOnlyKeywords = new(StringComparer.OrdinalIgnoreCase) { "NetworkAddress", "RegVlanid", "VlanID" };

    public static bool IsAlias(string a) => AliasPattern().IsMatch(a);
    public static bool IsKeyword(string k) => KeywordPattern().IsMatch(k);

    /// <summary>Target id for one adapter option: "alias|keyword".</summary>
    public static string PropertyTarget(string alias, string keyword) =>
        IsAlias(alias) && IsKeyword(keyword) ? $"{alias}|{keyword}" : throw new InvalidOperationException("Bad adapter or option name.");

    public static (string Alias, string Keyword) ParsePropertyTarget(string id)
    {
        var i = id.LastIndexOf('|');
        if (i <= 0) throw new InvalidOperationException("Bad adapter option id.");
        var (a, k) = (id[..i], id[(i + 1)..]);
        if (!IsAlias(a) || !IsKeyword(k)) throw new InvalidOperationException("Bad adapter or option name.");
        if (ReadOnlyKeywords.Contains(k)) throw new InvalidOperationException("This option is never changed by the app.");
        return (a, k);
    }

    /// <summary>"auto" or a comma list of IPv4 addresses (1-2). Returns null when the text isn't valid.</summary>
    public static string? NormalizeDns(string value)
    {
        var v = value.Trim();
        if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) return "auto";
        var parts = v.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 2) return null;
        foreach (var p in parts)
            if (!IPAddress.TryParse(p, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || p.Count(c => c == '.') != 3) return null;
        return string.Join(",", parts);
    }

    /// <summary>
    /// Validates a static IPv4 setup and returns "address/prefix/gateway", or a plain-language problem.
    /// The mask can be a prefix length (24) or dotted (255.255.255.0). The gateway must be in the same subnet.
    /// </summary>
    public static (string? Value, string? Problem) NormalizeStaticIp(string address, string mask, string gateway)
    {
        static uint? Ip(string s) =>
            IPAddress.TryParse(s.Trim(), out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && s.Trim().Count(c => c == '.') == 3
                ? (uint)ip.GetAddressBytes().Aggregate(0L, (a, b) => (a << 8) | b) : null;

        var a = Ip(address);
        if (a is null) return (null, "Enter an IPv4 address, like 192.168.1.50.");
        int prefix;
        var m = mask.Trim().TrimStart('/');
        if (int.TryParse(m, out var p) && p is >= 8 and <= 30) prefix = p;
        else if (Ip(m) is uint dotted && dotted != 0 && (~dotted & (~dotted + 1)) == 0)
            prefix = 32 - (int)System.Numerics.BitOperations.TrailingZeroCount(dotted);
        else return (null, "Enter the subnet as 24 or 255.255.255.0.");
        if (prefix is < 8 or > 30) return (null, "Use a subnet between /8 and /30.");
        var netMask = uint.MaxValue << (32 - prefix);
        var g = Ip(gateway);
        if (g is null) return (null, "Enter the gateway (your router), like 192.168.1.1.");
        if ((a & netMask) != (g & netMask)) return (null, "The gateway isn't in the same subnet as the address.");
        var host = a.Value & ~netMask;
        if (host == 0 || host == ~netMask) return (null, "That address is the network or broadcast address. Pick another.");
        if (a == g) return (null, "The address can't be the same as the gateway.");
        return ($"{address.Trim()}/{prefix}/{gateway.Trim()}", null);
    }

    /// <summary>Well-known public DNS services (IPv4), as published by each provider.</summary>
    public static readonly IReadOnlyList<(string Name, string Servers)> DnsPresets =
    [
        ("Automatic (router / ISP)", "auto"),
        ("Cloudflare", "1.1.1.1,1.0.0.1"),
        ("Google", "8.8.8.8,8.8.4.4"),
        ("Quad9", "9.9.9.9,149.112.112.112"),
    ];
}
