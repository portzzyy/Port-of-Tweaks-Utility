namespace Tweaker.Apply;

/// <summary>
/// Reads that would otherwise start one PowerShell per setting (Get-AppxPackage, Get-NetAdapterAdvancedProperty) are
/// answered from one listing that is taken once and kept for a few seconds. Any write clears it, so a read after a
/// change always sees the new state. This is what keeps the Tweaks tab from waiting on 100+ PowerShell start-ups.
/// </summary>
internal sealed class ReadCache
{
    private readonly Func<Dictionary<string, string>> _load;
    private readonly object _gate = new();
    private Dictionary<string, string>? _data;
    private DateTime _at;

    private static readonly List<ReadCache> All = [];

    public ReadCache(Func<Dictionary<string, string>> load)
    {
        _load = load;
        lock (All) All.Add(this);
    }

    /// <summary>
    /// Forget every cached listing. A write done by the elevated helper runs in another process, so this
    /// process would otherwise "verify" against the old value and roll the change back.
    /// </summary>
    public static void ClearAll()
    {
        lock (All) foreach (var c in All) c.Clear();
    }

    public string? Get(string key)
    {
        lock (_gate)
        {
            if (_data is null || DateTime.UtcNow - _at > TimeSpan.FromSeconds(15)) { _data = _load(); _at = DateTime.UtcNow; }
            return _data.TryGetValue(key, out var v) ? v : null;
        }
    }

    public void Clear() { lock (_gate) _data = null; }

    /// <summary>Parses "key TAB value" lines into a case-insensitive map (first line wins).</summary>
    public static Dictionary<string, string> Parse(string output, int keyParts)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length < keyParts + 1) continue;
            map.TryAdd(string.Join('|', p.Take(keyParts)), p[keyParts]);
        }
        return map;
    }
}
