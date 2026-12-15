namespace Tweaker.Core;

/// <summary>User-facing product identity. Code namespaces stay "Tweaker.*".</summary>
public static class Product
{
    public const string Name = "Port of Tweaks Util";
    public const string ShortName = "PoTU";

    /// <summary>Folder name used under Documents (reports) and %LOCALAPPDATA% (logs).</summary>
    public const string FolderName = "Port of Tweaks Util";

    private static string? _dataFolder;

    /// <summary>The folder holding the exe the user started. Set this first if the program runs from somewhere else.</summary>
    public static string AppFolder { get; set; } = AppContext.BaseDirectory;

    /// <summary>
    /// Where the app keeps its own data (change journal, backups, logs, settings). Portable first: a "Data" folder next to
    /// the executable, so the app can run from a USB stick. Falls back to %LOCALAPPDATA% when that folder can't be written
    /// (read-only media, Program Files), and keeps using the old %LOCALAPPDATA% folder if it already holds a change log
    /// and no portable "Data" folder exists yet, so an existing undo history isn't orphaned.
    /// </summary>
    public static string DataFolder => _dataFolder ??= ResolveDataFolder();

    private static string ResolveDataFolder()
    {
        var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
        var portable = Path.Combine(AppFolder, "Data");
        try
        {
            if (!Directory.Exists(portable) && File.Exists(Path.Combine(legacy, "changes.jsonl"))) return legacy;
            Directory.CreateDirectory(portable);
            var probe = Path.Combine(portable, ".write-test");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return portable;
        }
        catch
        {
            return legacy;
        }
    }
}
