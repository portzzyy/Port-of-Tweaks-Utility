using System.Diagnostics;
using System.IO;
using Tweaker.Apply;
using Tweaker.Core.Tweaks;

namespace Tweaker.Gui;

/// <summary>GPU tab tools installed with winget: NVIDIA Profile Inspector and Display Driver Uninstaller.</summary>
public sealed partial class MainViewModel
{
    public const string ProfileInspectorId = "Orbmu2k.nvidiaProfileInspector";
    public const string DduId = "Wagnardsoft.DisplayDriverUninstaller";

    private static readonly Dictionary<string, string[]> ToolExes = new()
    {
        [ProfileInspectorId] = ["nvidiaProfileInspector.exe"],
        [DduId] = ["Display Driver Uninstaller.exe"],
    };

    /// <summary>Finds a tool's exe in winget's portable-app folders or Program Files. Null when not installed.</summary>
    public static string? FindTool(string id)
    {
        var names = ToolExes[id];
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<string> { Path.Combine(local, "Microsoft", "WinGet", "Links") };
        var packages = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(packages))
            roots.AddRange(Directory.GetDirectories(packages, id + "_*"));
        foreach (var pf in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            roots.Add(Path.Combine(Environment.GetFolderPath(pf), "Display Driver Uninstaller"));
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
        foreach (var root in roots.Where(Directory.Exists))
            foreach (var n in names)
                if (Directory.EnumerateFiles(root, n, options).FirstOrDefault() is { } hit) return hit;
        return null;
    }

    public bool HasProfileInspector => FindTool(ProfileInspectorId) is not null;
    public bool HasDdu => FindTool(DduId) is not null;
    public string ProfileInspectorButton => HasProfileInspector ? "Open NVIDIA Profile Inspector" : "Install NVIDIA Profile Inspector";
    public string DduButton => HasDdu ? "Open DDU" : "Install DDU";

    private void RaiseTools()
    {
        foreach (var n in new[] { nameof(HasProfileInspector), nameof(HasDdu), nameof(ProfileInspectorButton), nameof(DduButton) }) Raise(n);
    }

    /// <summary>Opens the tool, or installs it with winget first. Returns false when the user has to confirm an install.</summary>
    public async Task InstallToolAsync(string id, string name)
    {
        await RunAsync($"Installing {name} with winget", report =>
        {
            _winget ??= new Winget(_appCatalog);
            var code = _winget.Install(id, line => report(new EngineStep(StepKind.Working, line, DateTimeOffset.Now)));
            return code == 0;
        });
        RaiseTools();
    }

    public static bool OpenTool(string id)
    {
        if (FindTool(id) is not { } exe) return false;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
        return true;
    }
}
