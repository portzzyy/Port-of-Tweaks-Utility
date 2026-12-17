using System.Diagnostics;
using System.Text;
using Tweaker.Core.Hosts;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// The hosts file as one value: the whole text. The engine saves the old text in the change log before
/// writing, reads the file back to verify, and writes the saved text back on undo or failure.
/// </summary>
public sealed class HostsFileProvider : ISettingProvider
{
    public string Kind => "hosts.file";

    // ASCII-compatible and no byte-order mark, which is how Windows ships the file.
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public SettingValue Read(TweakDefinition t, TweakTarget target) =>
        File.Exists(HostsFile.DefaultPath) ? SettingValue.Of(File.ReadAllText(HostsFile.DefaultPath)) : SettingValue.Absent;

    /// <summary>The hosts page always passes the edited text; on its own this provider changes nothing.</summary>
    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => current;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var path = HostsFile.DefaultPath;
        if (!value.Exists)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        // Write a sibling temp file, then swap it in, so a failure halfway never leaves a truncated hosts file.
        var tmp = path + ".potu-tmp";
        File.WriteAllText(tmp, value.Value!, Utf8NoBom);
        if (File.Exists(path)) File.Replace(tmp, path, null, ignoreMetadataErrors: true);
        else File.Move(tmp, path);
        FlushDns();
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        value.Exists ? $"{HostsFile.ActiveCount(value.Value!)} active entr{(HostsFile.ActiveCount(value.Value!) == 1 ? "y" : "ies")}" : "No hosts file";

    /// <summary>`ipconfig /flushdns` so cached lookups don't hide the change. Needs no admin rights.</summary>
    public static void FlushDns()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("ipconfig.exe"), "/flushdns")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            p?.WaitForExit(10_000);
        }
        catch { /* best effort: Windows also expires cached entries on its own */ }
    }
}
