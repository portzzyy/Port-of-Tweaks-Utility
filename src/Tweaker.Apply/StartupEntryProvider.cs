using Microsoft.Win32;
using Tweaker.Core;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Deletes a startup entry in a way that can always be undone.
/// Registry entries: the value's command (and its type) is the recorded original, so undo writes it back.
/// Startup-folder shortcuts: the file is moved into %LOCALAPPDATA%\Port of Tweaks Util\startup-backup and moved back on undo.
/// Security and anti-cheat entries are refused.
/// </summary>
public sealed class StartupEntryProvider : ISettingProvider
{
    public string Kind => "startup.entry";

    public static string BackupFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.FolderName, "startup-backup");

    private sealed record Loc(string Hive, string Key, string Name);

    private static Loc Parse(TweakTarget target)
    {
        var p = target.Id.Split('|', 3);
        if (p.Length != 3 || p[0] is not ("HKCU" or "HKLM") || p[1] is not ("Run" or "Run32" or "StartupFolder"))
            throw new InvalidDataException($"Bad startup target '{target.Id}'.");
        if (p[1] == "Run32" && p[0] != "HKLM") throw new InvalidDataException("Run32 only exists for all users.");
        if (TweakCatalog.IsForbidden(p[2])) throw new InvalidOperationException("Security and anti-cheat startup entries are never changed.");
        if (p[1] == "StartupFolder" && (p[2].Contains('\\') || p[2].Contains('/') || p[2].Contains("..")))
            throw new InvalidDataException("Bad startup file name.");
        return new Loc(p[0], p[1], p[2]);
    }

    private static RegistryKey Root(Loc l) => l.Hive == "HKCU" ? Registry.CurrentUser : Registry.LocalMachine;

    private static string RunPath(Loc l) => l.Key == "Run32"
        ? @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"
        : @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string FolderFile(Loc l) => Path.Combine(
        Environment.GetFolderPath(l.Hive == "HKCU" ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup), l.Name);

    private static string BackupFile(Loc l) => Path.Combine(BackupFolder, l.Hive, l.Name);

    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => target.Id.StartsWith("HKLM|", StringComparison.Ordinal);

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var l = Parse(target);
        if (l.Key == "StartupFolder")
            return File.Exists(FolderFile(l)) ? SettingValue.Of("file") : SettingValue.Absent;
        using var k = Root(l).OpenSubKey(RunPath(l));
        if (k?.GetValue(l.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string cmd) return SettingValue.Absent;
        var kind = k.GetValueKind(l.Name) == RegistryValueKind.ExpandString ? "ex" : "sz";
        return SettingValue.Of($"{kind}:{cmd}");
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Absent;

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var l = Parse(target);
        if (l.Key == "StartupFolder")
        {
            var live = FolderFile(l);
            var backup = BackupFile(l);
            if (!value.Exists)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Move(live, backup, overwrite: true);
            }
            else
            {
                if (!File.Exists(backup)) throw new FileNotFoundException("The backed-up shortcut is missing, so it can't be put back.", backup);
                File.Move(backup, live, overwrite: false);
            }
            return;
        }

        if (!value.Exists)
        {
            using var k = Root(l).OpenSubKey(RunPath(l), writable: true);
            k?.DeleteValue(l.Name, throwOnMissingValue: false);
            return;
        }
        var v = value.Value ?? "";
        var kind = v.StartsWith("ex:", StringComparison.Ordinal) ? RegistryValueKind.ExpandString : RegistryValueKind.String;
        var cmd = v.Length > 3 && v[2] == ':' ? v[3..] : v;
        using var w = Root(l).CreateSubKey(RunPath(l), writable: true);
        w.SetValue(l.Name, cmd, kind);
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Exists ? "In the startup list" : "Deleted (backed up, can be restored)";
}
