using System.Net;
using System.Text.RegularExpressions;

namespace Tweaker.Core.Hosts;

/// <summary>One mapping line in the hosts file. Disabled = the line is commented out with '#'.</summary>
public sealed record HostsEntry(int LineIndex, string Address, IReadOnlyList<string> Hosts, string? Comment, bool Enabled)
{
    public bool IsBlock => Address is "0.0.0.0" or "127.0.0.1" or "::" or "::1";
}

/// <summary>
/// Reads and edits the hosts file as text, line by line, so comments, blank lines and spacing the user or
/// other tools wrote are kept exactly. Every edit returns new file content; nothing here touches disk.
/// </summary>
public static partial class HostsFile
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    // RFC 1123 host names: labels of letters, digits and hyphens, separated by dots. No wildcards (hosts doesn't support them).
    [GeneratedRegex(@"^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)(\.[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)*$")]
    private static partial Regex HostName();

    /// <summary>What breaks if this site is blocked or redirected, or null for an ordinary site.</summary>
    public static string? Warning(string host)
    {
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        bool Under(params string[] ds) => ds.Any(d => h == d || h.EndsWith("." + d, StringComparison.Ordinal));
        if (Under("windowsupdate.com", "update.microsoft.com", "delivery.mp.microsoft.com", "windowsupdate.microsoft.com"))
            return "This is a Windows Update server. Blocking it stops security updates and driver updates from installing.";
        if (Under("wdcp.microsoft.com", "wdcpalt.microsoft.com", "wd.microsoft.com", "securitycenter.windows.com", "security.microsoft.com"))
            return "This is a Microsoft Defender server. Blocking it turns off cloud protection, so new malware is detected later. Defender may also flag the hosts file change.";
        if (Under("smartscreen.microsoft.com", "smartscreen-prod.microsoft.com", "checkappexec.microsoft.com", "urs.microsoft.com"))
            return "This is a SmartScreen server. Blocking it stops Windows from checking downloaded apps and sites against Microsoft's list of known-bad ones.";
        if (Under("riotgames.com", "riotcdn.net", "faceit.com", "faceit-cdn.net", "easyanticheat.net", "battleye.com"))
            return "This is an anti-cheat or game server. Blocking it can stop games from launching, kick you from matches, or get flagged by the anti-cheat.";
        if (h == "localhost")
            return "localhost is how apps on this PC talk to each other. Redirecting it breaks apps that use it, including some game launchers and dev tools.";
        return null;
    }

    public static IReadOnlyList<HostsEntry> Parse(string content)
    {
        var lines = SplitLines(content);
        var entries = new List<HostsEntry>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            var enabled = true;
            if (line.StartsWith('#'))
            {
                enabled = false;
                line = line.TrimStart('#').Trim();
            }
            string? comment = null;
            var hash = line.IndexOf('#');
            if (hash >= 0)
            {
                comment = line[(hash + 1)..].Trim();
                line = line[..hash].Trim();
            }
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            // Only "address host [host...]" lines count. Prose comments ("# For example:") don't parse as an address.
            if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out _) || !parts.Skip(1).All(p => HostName().IsMatch(p))) continue;
            entries.Add(new HostsEntry(i, parts[0], parts[1..], string.IsNullOrEmpty(comment) ? null : comment, enabled));
        }
        return entries;
    }

    /// <summary>Checks a new entry before it's added. Returns a plain-language reason, or null when it's fine.</summary>
    public static string? Problem(string address, string host)
    {
        if (!IPAddress.TryParse(address.Trim(), out _)) return $"'{address}' isn't an IP address. Use 0.0.0.0 to block a site.";
        var h = host.Trim();
        if (h.Length == 0) return "Enter a site name, like ads.example.com.";
        if (h.Contains("://") || h.Contains('/')) return "Enter only the site name, without http:// or a path.";
        if (h.Contains('*')) return "The hosts file doesn't support wildcards. Add each site name on its own.";
        if (!HostName().IsMatch(h)) return $"'{h}' isn't a valid site name.";
        return null;
    }

    public static string Add(string content, string address, string host, string? comment)
    {
        var reason = Problem(address, host);
        if (reason is not null) throw new ArgumentException(reason);
        var nl = NewLine(content);
        var line = $"{address.Trim()}\t{host.Trim().ToLowerInvariant()}" + (string.IsNullOrWhiteSpace(comment) ? "" : $"\t# {comment.Trim()}");
        var body = content.Length == 0 || content.EndsWith('\n') ? content : content + nl;
        return body + line + nl;
    }

    public static string Remove(string content, int lineIndex)
    {
        var lines = SplitLines(content);
        Check(lines, lineIndex);
        lines.RemoveAt(lineIndex);
        return Join(lines, content);
    }

    public static string SetEnabled(string content, int lineIndex, bool enabled)
    {
        var lines = SplitLines(content);
        Check(lines, lineIndex);
        var line = lines[lineIndex];
        var trimmed = line.TrimStart();
        if (enabled && trimmed.StartsWith('#'))
        {
            _ = Parse(line).FirstOrDefault() ?? throw new InvalidOperationException("That line isn't a hosts entry.");
            lines[lineIndex] = trimmed.TrimStart('#').TrimStart();
        }
        else if (!enabled && !trimmed.StartsWith('#'))
            lines[lineIndex] = "# " + trimmed;
        return Join(lines, content);
    }

    public static int ActiveCount(string content) => Parse(content).Count(e => e.Enabled);

    private static void Check(List<string> lines, int i)
    {
        if (i < 0 || i >= lines.Count || Parse(lines[i]).Count == 0)
            throw new InvalidOperationException("The hosts file changed since it was read. Refresh and try again.");
    }

    private static string NewLine(string content) => content.Contains("\r\n") || !content.Contains('\n') ? "\r\n" : "\n";

    private static List<string> SplitLines(string content)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1); // trailing newline
        return lines;
    }

    private static string Join(List<string> lines, string original)
    {
        var nl = NewLine(original);
        var trailing = original.EndsWith('\n');
        return string.Join(nl, lines) + (trailing && lines.Count > 0 ? nl : "");
    }
}
