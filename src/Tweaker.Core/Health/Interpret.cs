namespace Tweaker.Core.Health;

/// <summary>
/// Every interpretation of a raw OS value lives here, so it can be audited in one place.
/// Each one says how the user can confirm it in the Windows UI.
/// </summary>
public static class Interpret
{
    // Built-in power scheme GUIDs (powercfg /list on a clean install). Only used for labelling;
    // the friendly name read from the system is always shown alongside.
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    public static bool IsHighOrUltimate(Guid? scheme) => scheme == HighPerformance || scheme == UltimatePerformance;

    /// <summary>HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers HwSchMode.</summary>
    public static string Hags(int? raw) => raw switch
    {
        2 => "On (HwSchMode=2)",
        1 => "Off (HwSchMode=1)",
        null => "Not set (driver/Windows default applies)",
        _ => $"Unrecognised value ({raw})",
    } + " — confirm in Settings > System > Display > Graphics";

    public static string HagsShort(int? raw) => raw switch { 2 => "On", 1 => "Off", null => "Windows default", _ => "Unrecognised" };

    public static string GameModeShort(int? raw) => raw switch { 1 => "On", 0 => "Off", null => "Windows default", _ => "Unrecognised" };

    /// <summary>HKCU\Software\Microsoft\GameBar AutoGameModeEnabled.</summary>
    public static string GameMode(int? raw) => raw switch
    {
        1 => "On (AutoGameModeEnabled=1)",
        0 => "Off (AutoGameModeEnabled=0)",
        null => "Not set (Windows default applies)",
        _ => $"Unrecognised value ({raw})",
    } + " — confirm in Settings > Gaming > Game Mode";
}
