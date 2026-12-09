using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tweaker.Core.Apps;

public sealed record AppEntry(string Id, string Name, string Category, string Description);

/// <summary>The curated list of apps the Apps page can install. Only ids in this list are ever passed to winget.</summary>
public static partial class AppCatalog
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.+\-_]*$")]
    private static partial Regex SafeId();

    public static bool IsSafeId(string id) => SafeId().IsMatch(id);

    public static IReadOnlyList<AppEntry> Load()
    {
        using var stream = typeof(AppCatalog).Assembly.GetManifestResourceStream("apps.json")
                           ?? throw new InvalidOperationException("apps.json resource missing");
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var list = new List<AppEntry>();
        foreach (var a in doc.RootElement.GetProperty("apps").EnumerateArray())
        {
            var e = new AppEntry(
                a.GetProperty("id").GetString() ?? "",
                a.GetProperty("name").GetString() ?? "",
                a.GetProperty("category").GetString() ?? "Other",
                a.GetProperty("description").GetString() ?? "");
            if (!IsSafeId(e.Id)) throw new InvalidDataException($"Unsafe app id '{e.Id}'.");
            list.Add(e);
        }
        var dup = list.GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidDataException($"Duplicate app id '{dup.Key}'.");
        return list;
    }

    /// <summary>Removes winget's progress-bar and spinner noise so only meaningful lines reach the activity log.</summary>
    public static string? CleanOutputLine(string? raw)
    {
        if (raw is null) return null;
        var line = raw.Trim();
        var cr = line.LastIndexOf('\r');
        if (cr >= 0) line = line[(cr + 1)..].Trim();
        if (line.Length == 0) return null;
        if (line is "-" or "\\" or "|" or "/") return null;                       // spinner
        if (line.Contains('█') || line.Contains('▒')) return null;               // progress bar
        if (line.All(c => c is '-' or '=' or ' ')) return null;                  // separators
        return line;
    }
}
