using System.Text.RegularExpressions;

namespace Tweaker.Core.Health;

public static partial class CpuRules
{
    // e.g. "13th Gen Intel(R) Core(TM) i9-13900K", "14th Gen Intel(R) Core(TM) i7-14700F".
    [GeneratedRegex(@"\bi[3579]-1[34]\d{3}([A-Z]*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IntelRaptorModel();

    /// <summary>
    /// True for Intel Core 13th/14th-gen *desktop* model numbers. Mobile suffixes (H, HX, P, U) are excluded.
    /// This only says "check the BIOS microcode"; it does not claim the CPU is affected or degraded.
    /// </summary>
    public static bool IsIntel13or14GenDesktop(string? cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName) || !cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return false;
        var m = IntelRaptorModel().Match(cpuName);
        if (!m.Success) return false;
        var suffix = m.Groups[1].Value.ToUpperInvariant();
        return !(suffix.Contains('H') || suffix.Contains('U') || suffix.Contains('P'));
    }

    public static bool IsAmd(string? manufacturerOrName) =>
        manufacturerOrName is not null &&
        (manufacturerOrName.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
         manufacturerOrName.Contains("AuthenticAMD", StringComparison.OrdinalIgnoreCase));
}
