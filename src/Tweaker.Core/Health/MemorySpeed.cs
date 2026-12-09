using System.Text.RegularExpressions;

namespace Tweaker.Core.Health;

/// <summary>
/// Heuristic: infer a kit's rated (XMP/EXPO) speed from its part number. This is a hint only.
/// Part-number schemes are vendor conventions, not a standard, so the report always tells the
/// user to confirm against the label on the module or the vendor's product page.
/// </summary>
public static partial class MemorySpeed
{
    public sealed record Hint(int SpeedMTs, string Rule);

    // Kingston FURY: KF<gen><speed/100>C..., e.g. KF436C17 = DDR4-3600, KF560C36 = DDR5-6000.
    [GeneratedRegex(@"^KF([45])(\d{2})C", RegexOptions.IgnoreCase)]
    private static partial Regex KingstonFury();

    // Crucial Ballistix / Pro style: ...16G36C16... = 3600, ...16G56C46... = 5600.
    [GeneratedRegex(@"\d{1,3}G(\d{2})C\d{2}", RegexOptions.IgnoreCase)]
    private static partial Regex CrucialStyle();

    // Any standalone 4-digit run, e.g. CMK32GX4M2E3200C16, F4-3600C16D, F5-6000J3038F16G.
    [GeneratedRegex(@"(?<!\d)(\d{4})(?!\d)")]
    private static partial Regex FourDigits();

    public static Hint? FromPartNumber(string? partNumber, string? generation)
    {
        if (string.IsNullOrWhiteSpace(partNumber)) return null;
        var pn = partNumber.Trim();
        var (min, max) = generation switch
        {
            "DDR4" => (2133, 5333),
            "DDR5" => (4000, 9600),
            _ => (2133, 9600),
        };

        var k = KingstonFury().Match(pn);
        if (k.Success)
        {
            var speed = int.Parse(k.Groups[2].Value) * 100;
            if (speed >= min && speed <= max) return new(speed, "Kingston FURY part-number pattern");
        }

        var c = CrucialStyle().Match(pn);
        if (c.Success)
        {
            var speed = int.Parse(c.Groups[1].Value) * 100;
            if (speed >= min && speed <= max) return new(speed, "<size>G<speed>C<CL> part-number pattern");
        }

        foreach (Match m in FourDigits().Matches(pn))
        {
            var v = int.Parse(m.Groups[1].Value);
            if (v >= min && v <= max) return new(v, "4-digit speed in part number");
        }
        return null;
    }

    /// <summary>Configured below the hinted rated speed by more than a small rounding tolerance.</summary>
    public static bool BelowRated(int configured, int rated) => configured < rated * 0.97;
}
