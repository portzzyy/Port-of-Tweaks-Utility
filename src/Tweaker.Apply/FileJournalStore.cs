using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tweaker.Core;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Change log in %LOCALAPPDATA%\Port of Tweaks Util\changes.jsonl. One JSON event per line, append-only,
/// flushed to disk before returning so a crash right after can always be recovered from.
/// </summary>
public sealed class FileJournalStore(string? path = null) : IJournalStore
{
    public string Path { get; } = path ?? DefaultPath;

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.FolderName, "changes.jsonl");

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Lock _gate = new();

    public void Append(JournalEvent e)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var line = JsonSerializer.Serialize(e, Options) + "\n";
            using var fs = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.Read);
            var bytes = Encoding.UTF8.GetBytes(line);
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
    }

    public IReadOnlyList<JournalEvent> ReadAll()
    {
        lock (_gate)
        {
            if (!File.Exists(Path)) return [];
            var events = new List<JournalEvent>();
            foreach (var line in File.ReadLines(Path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (JsonSerializer.Deserialize<JournalEvent>(line, Options) is { } e) events.Add(e);
                }
                catch (JsonException)
                {
                    // A line cut short by a crash mid-write is skipped; the event before it still describes the change.
                }
            }
            return events;
        }
    }
}
