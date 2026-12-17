using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tweaker.Apply;

/// <summary>A folder (or file pattern) a cleaner category empties. Admin roots are cleaned by the elevated helper.</summary>
public sealed record CleanRoot(string Path, bool NeedsAdmin, string Pattern = "*", int MinAgeHours = 0, bool Recursive = true);

public sealed record CleanCategory(string Id, string Title, string Description, bool DefaultOn, IReadOnlyList<CleanRoot> Roots, bool IsRecycleBin = false)
{
    public bool AnyAdmin => Roots.Any(r => r.NeedsAdmin);
}

/// <summary>Size found by Analyze. Unreadable = folders Windows wouldn't let a normal user list.</summary>
public sealed record CleanMeasure(long Bytes, int Files, bool Unreadable);

/// <summary>
/// Deletes junk files. Cleaning can't be undone, so: fixed folders only (never a path from the UI), no following
/// junctions or symlinks out of a folder, files in use are skipped, and temp folders keep anything from the last day.
/// Not offered on purpose: Windows Update caches (rule 6), Prefetch (deleting it slows app starts; see Myths),
/// browser cookies, history and passwords (that's personal data, not junk).
/// </summary>
public static class Cleaner
{
    public const string HelperArgument = "--elevated-clean";

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string SystemDrive => Path.GetPathRoot(WinDir) ?? @"C:\";

    public static IReadOnlyList<CleanCategory> Categories() =>
    [
        new("user-temp", "Your temporary files",
            "Files apps leave in your Temp folder. Anything changed in the last 24 hours is kept, in case a setup is still using it.",
            true, [new(Path.GetTempPath(), false, MinAgeHours: 24)]),
        new("windows-temp", "Windows temporary files",
            "Windows' own Temp folder. Anything from the last 24 hours is kept. Needs administrator permission.",
            true, [new(Path.Combine(WinDir, "Temp"), true, MinAgeHours: 24)]),
        new("error-reports", "Error reports",
            "Copies of crash reports Windows already sent or queued (Windows Error Reporting). The crash history in the event log stays.",
            true,
            [
                new(Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive"), false),
                new(Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue"), false),
                new(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive"), true),
                new(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue"), true),
            ]),
        new("crash-dumps", "Crash dumps",
            "Memory dumps from app and Windows crashes. Off by default: keep them while you're tracking down crashes, because WinDbg and support teams need them.",
            false,
            [
                new(Path.Combine(Local, "CrashDumps"), false),
                new(Path.Combine(WinDir, "Minidump"), true),
                new(WinDir, true, "MEMORY.DMP", Recursive: false),
                new(Path.Combine(WinDir, "LiveKernelReports"), true, "*.dmp"),
            ]),
        new("thumbnails", "Thumbnail cache",
            "File Explorer's picture previews. Explorer rebuilds them as you browse, so folders of images load slower once. Files Explorer has open are skipped.",
            false, [new(Path.Combine(Local, @"Microsoft\Windows\Explorer"), false, "thumbcache_*.db", Recursive: false)]),
        new("browser-cache", "Browser caches",
            "Cached web files for Chrome, Edge, Brave and Firefox. Close the browser first. Sign-ins, cookies, history and passwords are not touched. Pages load slower once afterwards.",
            false, BrowserCacheRoots()),
        new("driver-installers", "Driver installer leftovers",
            "Setup files NVIDIA and AMD installers unpack to C:\\NVIDIA and C:\\AMD. Installed drivers don't run from these folders. Needs administrator permission.",
            false,
            [
                new(Path.Combine(SystemDrive, "NVIDIA"), true),
                new(Path.Combine(SystemDrive, "AMD"), true),
            ]),
        new("recycle-bin", "Recycle Bin",
            "Permanently deletes what's in the Recycle Bin on every drive. Off by default because it's your files.",
            false, [], IsRecycleBin: true),
    ];

    private static List<CleanRoot> BrowserCacheRoots()
    {
        var roots = new List<CleanRoot>();
        foreach (var userData in new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data" })
        {
            var dir = Path.Combine(Local, userData);
            if (!Directory.Exists(dir)) continue;
            foreach (var profile in SafeDirs(dir).Where(p => Path.GetFileName(p) is "Default" || Path.GetFileName(p).StartsWith("Profile ", StringComparison.Ordinal)))
                foreach (var cache in new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache" })
                    roots.Add(new(Path.Combine(profile, cache), false));
        }
        var ff = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(ff))
            roots.AddRange(SafeDirs(ff).Select(p => new CleanRoot(Path.Combine(p, "cache2"), false)));
        return roots;
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir); } catch { return []; }
    }

    // ---------------- Analyze ----------------

    public static CleanMeasure Measure(CleanCategory c)
    {
        if (c.IsRecycleBin) return RecycleBinSize();
        long bytes = 0; var files = 0; var unreadable = false;
        foreach (var root in c.Roots)
        {
            if (!Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var f in Files(root))
                {
                    bytes += f.Length;
                    files++;
                }
            }
            catch (UnauthorizedAccessException) { unreadable = true; }
        }
        return new(bytes, files, unreadable);
    }

    /// <summary>Files under a root that are old enough, without walking into junctions or symlinked folders.</summary>
    private static IEnumerable<FileInfo> Files(CleanRoot root)
    {
        var cutoff = DateTime.UtcNow.AddHours(-root.MinAgeHours);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = root.Recursive,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            IgnoreInaccessible = true,
        };
        var dir = new DirectoryInfo(root.Path);
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield break;
        // Probe access once so a locked-down folder reports "needs admin" instead of looking empty.
        _ = dir.EnumerateFileSystemInfos().FirstOrDefault();
        foreach (var f in dir.EnumerateFiles(root.Pattern, options))
            if (root.MinAgeHours == 0 || f.LastWriteTimeUtc < cutoff)
                yield return f;
    }

    // ---------------- Clean ----------------

    public sealed record CleanResult(long BytesFreed, int Deleted, int Skipped);

    /// <summary>Cleans the roots this process may clean: user roots, plus admin roots when already elevated.</summary>
    public static CleanResult Clean(CleanCategory c, bool includeAdminRoots, Action<string> progress)
    {
        if (c.IsRecycleBin) return EmptyRecycleBin(progress);
        long freed = 0; int deleted = 0, skipped = 0;
        foreach (var root in c.Roots.Where(r => includeAdminRoots || !r.NeedsAdmin))
        {
            if (!Directory.Exists(root.Path)) continue;
            progress($"Cleaning {root.Path}{(root.Pattern == "*" ? "" : "\\" + root.Pattern)}");
            List<FileInfo> files;
            try { files = Files(root).ToList(); }
            catch (UnauthorizedAccessException) { progress("  Skipped: Windows didn't allow access to this folder."); continue; }
            foreach (var f in files)
            {
                try
                {
                    var len = f.Length;
                    // Shared folders: delete only what is really there, never through a junction slipped in since.
                    if (root.NeedsAdmin)
                    {
                        if (!ExactDelete.TryDelete(f.FullName)) { skipped++; continue; }
                    }
                    else
                    {
                        if (f.IsReadOnly) f.IsReadOnly = false;
                        f.Delete();
                    }
                    freed += len; deleted++;
                }
                catch { skipped++; } // in use, or permission denied: leave it
            }
            if (root.Recursive && root.Pattern == "*") RemoveEmptyFolders(root.Path, root.NeedsAdmin);
        }
        return new(freed, deleted, skipped);
    }

    private static void RemoveEmptyFolders(string root, bool shared)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        // Deepest first, so parents empty out after their children. The root itself always stays.
        foreach (var d in Directory.EnumerateDirectories(root, "*", options).OrderByDescending(d => d.Length).ToList())
        {
            try
            {
                if (Directory.EnumerateFileSystemEntries(d).Any()) continue;
                if (shared) ExactDelete.TryDelete(d);
                else Directory.Delete(d);
            }
            catch { /* in use or not allowed */ }
        }
    }

    /// <summary>
    /// Asks for admin once and cleans the admin-only folders of the given categories. Only category ids cross
    /// the process boundary; the helper looks the folders up itself, so it can't be pointed at anything else.
    /// </summary>
    public static CleanResult CleanElevated(string exePath, IReadOnlyList<string> categoryIds)
    {
        var resultFile = Path.Combine(Path.GetTempPath(), $"potu-clean-{Guid.NewGuid():N}.txt");
        var psi = new ProcessStartInfo(exePath, $"{HelperArgument} {string.Join(',', categoryIds)} \"{resultFile}\"")
        {
            UseShellExecute = true,
            Verb = ProcessElevator.IsProcessElevated() ? "" : "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start the administrator helper.");
            p.WaitForExit();
            var parts = File.Exists(resultFile) ? File.ReadAllText(resultFile).Split(',') : [];
            return parts.Length == 3 ? new(long.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2])) : new(0, 0, 0);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("You declined the administrator prompt, so the admin-only folders were left alone.");
        }
        finally
        {
            try { File.Delete(resultFile); } catch { /* temp */ }
        }
    }

    /// <summary>Runs inside the elevated helper.</summary>
    public static int RunElevatedHelper(string ids, string resultFile, Action<string> log)
    {
        try
        {
            var wanted = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            long freed = 0; int deleted = 0, skipped = 0;
            foreach (var c in Categories().Where(c => wanted.Contains(c.Id) && !c.IsRecycleBin))
            {
                var adminOnly = c with { Roots = c.Roots.Where(r => r.NeedsAdmin).ToList() };
                var r = Clean(adminOnly, includeAdminRoots: true, line => log("CLEAN " + line));
                freed += r.BytesFreed; deleted += r.Deleted; skipped += r.Skipped;
            }
            // Never overwrites: this runs as administrator and the path came from the command line.
            using (var f = new FileStream(resultFile, FileMode.CreateNew, FileAccess.Write))
                f.Write(System.Text.Encoding.UTF8.GetBytes($"{freed},{deleted},{skipped}"));
            log($"CLEAN elevated: {deleted} deleted, {skipped} skipped, {freed} bytes");
            return 0;
        }
        catch (Exception ex)
        {
            log($"CLEAN elevated failed: {ex}");
            return 3;
        }
    }

    // ---------------- Recycle Bin (shell32, documented) ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint flags);

    private const uint SHERB_NOCONFIRMATION = 0x1, SHERB_NOPROGRESSUI = 0x2, SHERB_NOSOUND = 0x4;

    private static CleanMeasure RecycleBinSize()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? new(info.i64Size, (int)info.i64NumItems, false) : new(0, 0, true);
    }

    private static CleanResult EmptyRecycleBin(Action<string> progress)
    {
        var before = RecycleBinSize();
        if (before.Files == 0) return new(0, 0, 0);
        progress("Emptying the Recycle Bin");
        var hr = SHEmptyRecycleBinW(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (hr != 0) throw new InvalidOperationException($"Windows couldn't empty the Recycle Bin (0x{hr:X8}).");
        return new(before.Bytes, before.Files, 0);
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} bytes",
    };
}
