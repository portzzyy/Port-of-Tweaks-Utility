using System.Globalization;
using System.Management;

namespace Tweaker.Probes;

/// <summary>Thin read-only WMI helper. Missing properties come back as null instead of throwing.</summary>
internal static class Wmi
{
    public const string Cimv2 = @"root\cimv2";
    public const string Storage = @"root\Microsoft\Windows\Storage";
    public const string StandardCimv2 = @"root\StandardCimv2";
    public const string RootWmi = @"root\wmi";

    public static List<Dictionary<string, object?>> Query(string scope, string wql)
    {
        var rows = new List<Dictionary<string, object?>>();
        using var searcher = new ManagementObjectSearcher(scope, wql);
        searcher.Options.Timeout = TimeSpan.FromSeconds(20);
        using var results = searcher.Get();
        foreach (var o in results)
        {
            using (o)
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in o.Properties) row[p.Name] = p.Value;
                rows.Add(row);
            }
        }
        return rows;
    }

    public static string? Str(this Dictionary<string, object?> r, string key)
    {
        var s = r.TryGetValue(key, out var v) ? v?.ToString()?.Trim() : null;
        return string.IsNullOrEmpty(s) ? null : s;
    }

    public static long? Long(this Dictionary<string, object?> r, string key)
    {
        if (!r.TryGetValue(key, out var v) || v is null) return null;
        try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return null; }
    }

    public static int? Int(this Dictionary<string, object?> r, string key)
    {
        var l = r.Long(key);
        return l is null || l > int.MaxValue || l < int.MinValue ? null : (int)l;
    }

    public static bool? Bool(this Dictionary<string, object?> r, string key) =>
        r.TryGetValue(key, out var v) && v is bool b ? b : null;

    public static IReadOnlyList<int> IntArray(this Dictionary<string, object?> r, string key)
    {
        if (!r.TryGetValue(key, out var v) || v is not Array a) return [];
        var list = new List<int>();
        foreach (var x in a)
            try { list.Add(Convert.ToInt32(x, CultureInfo.InvariantCulture)); } catch { /* skip odd values */ }
        return list;
    }
}
