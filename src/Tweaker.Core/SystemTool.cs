namespace Tweaker.Core;

/// <summary>
/// Full paths to the Windows programs the app runs. Started by bare name, Windows would first look next to the app,
/// so a fake "powershell.exe" left in the same folder (say, Downloads) would run instead, sometimes as administrator.
/// </summary>
public static class SystemTool
{
    public static string At(string name) => name switch
    {
        "powershell.exe" => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", name),
        "explorer.exe" or "regedit.exe" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), name),
        _ => Path.Combine(Environment.SystemDirectory, name),
    };
}
