using System.Text;
using Tweaker.Core;

namespace Tweaker.Probes;

/// <summary>Where the app writes its own files. These are the only places it writes in milestone 1.</summary>
public static class AppPaths
{
    public static string LogFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.FolderName, "logs");

    /// <summary>Documents\Port of Tweaks Util, falling back to LocalAppData or Temp if Documents isn't writable.</summary>
    public static string ReportFolder()
    {
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     Path.GetTempPath(),
                 })
        {
            if (string.IsNullOrEmpty(root)) continue;
            try
            {
                var dir = Path.Combine(root, Product.FolderName);
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch { /* e.g. Documents redirected to an unavailable share, or blocked by Controlled Folder Access */ }
        }
        return Environment.CurrentDirectory;
    }
}

/// <summary>Human-readable local log of every read. Never leaves the machine.</summary>
public sealed class FileLog : IDisposable
{
    private readonly StreamWriter? _writer;
    private readonly Lock _gate = new();
    public string Path { get; } = "(logging unavailable)";

    public FileLog()
    {
        try
        {
            var dir = AppPaths.LogFolder;
            Directory.CreateDirectory(dir);
            Path = System.IO.Path.Combine(dir, $"potu-{DateTime.Now:yyyyMMdd}.log");
            _writer = new StreamWriter(Path, append: true, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch
        {
            _writer = null; // logging must never stop the tool
        }
    }

    public void Write(string line)
    {
        lock (_gate)
        {
            try { _writer?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}"); }
            catch { /* disk full etc.: keep going */ }
        }
    }

    public void Dispose()
    {
        lock (_gate) _writer?.Dispose();
    }
}
