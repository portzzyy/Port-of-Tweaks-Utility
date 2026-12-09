using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using Microsoft.Win32;
using Tweaker.Apply;
using Tweaker.Core;
using Tweaker.Probes;

namespace Tweaker.Gui;

public sealed record AccentSwatch(string Hex, Brush Brush, bool Selected);

public sealed partial class MainViewModel
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public ObservableCollection<AccentSwatch> AccentSwatches { get; } = [];

    public void RefreshSwatchesPublic() => RefreshSwatches();

    private void RefreshSwatches()
    {
        AccentSwatches.Clear();
        foreach (var h in ThemeManager.AccentPresets)
            AccentSwatches.Add(new AccentSwatch(h, new SolidColorBrush(ThemeManager.TryParse(h)!.Value),
                string.Equals(h, Settings.Accent, StringComparison.OrdinalIgnoreCase)));
    }

    public bool OptDarkMode
    {
        get => Settings.DarkMode;
        set
        {
            if (Settings.DarkMode == value) return;
            Settings.DarkMode = value;
            Settings.Save();
            ThemeManager.Apply(value, Settings.Accent);
            Raise(nameof(OptDarkMode));
            RecolourAfterThemeChange();
        }
    }

    public string OptAccent
    {
        get => Settings.Accent;
        set
        {
            if (ThemeManager.TryParse(value) is null || string.Equals(Settings.Accent, value, StringComparison.OrdinalIgnoreCase)) return;
            Settings.Accent = "#" + value.Trim().TrimStart('#').ToUpperInvariant();
            Settings.Save();
            ThemeManager.Apply(Settings.DarkMode, Settings.Accent);
            Raise(nameof(OptAccent));
            RefreshSwatches();
            RecolourAfterThemeChange();
        }
    }

    public bool OptSkipIntro
    {
        get => Settings.SkipIntro;
        set { Settings.SkipIntro = value; Settings.Save(); Raise(nameof(OptSkipIntro)); }
    }

    public bool OptScanOnLaunch
    {
        get => Settings.ScanOnLaunch;
        set { Settings.ScanOnLaunch = value; Settings.Save(); Raise(nameof(OptScanOnLaunch)); }
    }

    /// <summary>Reads the real state from the Run key, so it can never drift from what Windows will do.</summary>
    public bool OptStartWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Product.Name) is string;
        }
        set
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
                if (value) k.SetValue(Product.Name, $"\"{Environment.ProcessPath}\"", RegistryValueKind.String);
                else k.DeleteValue(Product.Name, throwOnMissingValue: false);
                using var log = new FileLog();
                log.Write($"OPTION start with Windows = {value}");
            }
            catch
            {
                // leave the switch showing the real state below
            }
            Raise(nameof(OptStartWithWindows));
        }
    }

    public string LogFolder => AppPaths.LogFolder;
    public string ChangeLogPath => FileJournalStore.DefaultPath;

    public void OpenFolder(string path)
    {
        var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = false })?.Dispose();
    }

    /// <summary>Resets app preferences only. System changes stay in the change log and are undone from Changes.</summary>
    public void ResetOptions()
    {
        Settings.SkipIntro = false;
        Settings.ScanOnLaunch = true;
        Settings.DarkMode = true;
        Settings.Accent = ThemeManager.DefaultAccent;
        Settings.RiskTolerance = 0;
        Settings.Save();
        ThemeManager.Apply(true, ThemeManager.DefaultAccent);
        foreach (var n in new[] { nameof(OptDarkMode), nameof(OptAccent), nameof(OptSkipIntro), nameof(OptScanOnLaunch) }) Raise(n);
        RefreshSwatches();
        RecolourAfterThemeChange();
    }

    /// <summary>Brushes chosen in code (status colours, badges) are rebuilt so they match the new theme.</summary>
    private void RecolourAfterThemeChange()
    {
        if (Inventory is not null && Health is not null) Populate(Inventory, Health);
        RefreshTweaks();
    }
}
