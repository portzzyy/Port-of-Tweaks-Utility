using System.Diagnostics;
using System.IO;
using Tweaker.Apply;
using Tweaker.Core.Tweaks;

namespace Tweaker.Gui;

/// <summary>Debloat tab: removal is done with Revo Uninstaller (free), installed from its publisher with winget.</summary>
public sealed partial class MainViewModel
{
    private const string RevoId = "RevoUninstaller.RevoUninstaller";

    private static string? RevoExe() =>
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "VS Revo Group", "Revo Uninstaller", "RevoUnin.exe"))
            .FirstOrDefault(File.Exists);

    public bool IsRevoInstalled => RevoExe() is not null;
    public bool IsRevoMissing => !IsRevoInstalled;

    public Task InstallRevoAsync() =>
        RunAsync("Installing Revo Uninstaller with winget", report =>
        {
            _winget ??= new Winget(_appCatalog);
            var code = _winget.Install(RevoId, line => report(new EngineStep(StepKind.Working, line, DateTimeOffset.Now)));
            Raise(nameof(IsRevoInstalled));
            Raise(nameof(IsRevoMissing));
            return code == 0 && IsRevoInstalled;
        });

    public static bool OpenRevo()
    {
        if (RevoExe() is not { } exe) return false;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
        return true;
    }
}
