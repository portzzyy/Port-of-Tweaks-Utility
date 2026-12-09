using System.Text.Json;

namespace Tweaker.Core.Tweaks;

/// <summary>
/// One registry value a "regvalues" tweak watches, with its Windows default. Default null = the value doesn't
/// exist on a clean install. Used by the Kernel tab to spot values other tools changed and put the default back.
/// </summary>
public sealed record WatchedValue(string Hive, string Key, string Name, int? Default, string Label, string Note)
{
    /// <summary>Target id: "HKLM|key|name". Only ids that come from the built-in catalog are ever written.</summary>
    public string Id => $"{Hive}|{Key}|{Name}";
}

public static class RegistryValueList
{
    public static IReadOnlyList<WatchedValue> For(TweakDefinition t)
    {
        if (t.Args.ValueKind != JsonValueKind.Object || !t.Args.TryGetProperty("values", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];
        return arr.EnumerateArray().Select(v => new WatchedValue(
            v.GetProperty("hive").GetString() ?? "HKLM",
            v.GetProperty("key").GetString() ?? "",
            v.GetProperty("name").GetString() ?? "",
            v.TryGetProperty("default", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : null,
            v.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "",
            v.TryGetProperty("note", out var n) ? n.GetString() ?? "" : "")).ToList();
    }

    public static WatchedValue? Find(TweakDefinition t, string targetId) => For(t).FirstOrDefault(v => v.Id == targetId);
}
