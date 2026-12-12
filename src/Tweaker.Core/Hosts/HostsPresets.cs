namespace Tweaker.Core.Hosts;

/// <summary>
/// Windows diagnostic-data and error-reporting servers that community blocklists commonly list.
/// Evidence is anecdotal: Microsoft documents telemetry levels, not a host list, so this stays an opt-in preset.
/// Windows Update, Defender, SmartScreen, Store and activation servers are deliberately not in it.
/// </summary>
public static class HostsPresets
{
    public static readonly IReadOnlyList<string> WindowsTelemetry =
    [
        "vortex.data.microsoft.com",
        "vortex-win.data.microsoft.com",
        "telecommand.telemetry.microsoft.com",
        "telemetry.microsoft.com",
        "watson.telemetry.microsoft.com",
        "watson.microsoft.com",
        "oca.telemetry.microsoft.com",
        "sqm.telemetry.microsoft.com",
        "df.telemetry.microsoft.com",
        "reports.wes.df.telemetry.microsoft.com",
        "services.wes.df.telemetry.microsoft.com",
        "settings-win.data.microsoft.com",
        "redir.metaservices.microsoft.com",
        "choice.microsoft.com",
        "statsfe2.ws.microsoft.com",
        "diagnostics.support.microsoft.com",
    ];

    /// <summary>Adds every preset host that isn't already an active entry, in one edit. Returns the new text and how many were added.</summary>
    public static (string Content, int Added) Apply(string content, IEnumerable<string> hosts)
    {
        var have = HostsFile.Parse(content).Where(e => e.Enabled).SelectMany(e => e.Hosts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var h in hosts)
        {
            if (have.Contains(h)) continue;
            content = HostsFile.Add(content, "0.0.0.0", h, "telemetry preset, added by Port of Tweaks Util");
            added++;
        }
        return (content, added);
    }
}
