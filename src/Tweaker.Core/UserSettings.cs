using System.IO;
using System.Text.Json;

namespace Tweaker.Core;

/// <summary>App preferences, stored in %LOCALAPPDATA%\Port of Tweaks Util\settings.json. Never touches system settings.</summary>
public sealed class UserSettings
{
    public const string DefaultAccent = "#8B5CF6";

    public static readonly string[] AccentPresets =
        ["#8B5CF6", "#3B82F6", "#06B6D4", "#14B8A6", "#22C55E", "#EAB308", "#F97316", "#EF4444", "#EC4899", "#6366F1"];

    /// <summary>The off-white of the icon's line art, for the window that follows the icon.</summary>
    public const string PortAccent = "#EDEEF2";

    /// <summary>The accent a fresh install starts with.</summary>
    public static string StartingAccent { get; set; } = DefaultAccent;

    public bool SkipIntro { get; set; }

    /// <summary>The first-run welcome has been shown once.</summary>
    public bool WelcomeShown { get; set; }

    /// <summary>0 Windows settings only, 1 + BIOS guides, 2 + overclocking guides, 3 + firmware guides. Chosen on first run.</summary>
    public int RiskTolerance { get; set; }

    public bool DarkMode { get; set; } = true;

    /// <summary>The theme's background colour as #RRGGBB; null until one is chosen.</summary>
    public string? Background { get; set; }

    public string Theme => Background ?? (DarkMode ? "#2B2D31" : "#F3F3F5");

    /// <summary>Accent colour as #RRGGBB.</summary>
    public string Accent { get; set; } = StartingAccent;

    /// <summary>A picture of the user's own sits behind the pages. The app keeps its own copy.</summary>
    public bool BackgroundPicture { get; set; }

    /// <summary>How much of the theme colour lies over the picture, in percent, so text stays readable.</summary>
    public int PictureDim { get; set; } = 70;

    public bool SquareCorners { get; set; }

    /// <summary>The built-in background behind the pages: Port, Waves, Boat or Blank. A chosen picture takes its place.</summary>
    public string Backdrop { get; set; } = "Port";

    /// <summary>Always this one file: a path read from settings could point an administrator at anything.</summary>
    public static string PictureFile => Path.Combine(Product.DataFolder, "background.img");

    /// <summary>Scan automatically when the app opens (after the intro, or straight away if the intro is skipped).</summary>
    public bool ScanOnLaunch { get; set; } = true;

    private static string FilePath =>
        Path.Combine(Product.DataFolder, "settings.json");

    public static UserSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(FilePath)) ?? new UserSettings()
                : new UserSettings();
        }
        catch
        {
            return new UserSettings(); // a damaged settings file just means defaults
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // preferences are optional; failing to save one must never break the app
        }
    }
}
