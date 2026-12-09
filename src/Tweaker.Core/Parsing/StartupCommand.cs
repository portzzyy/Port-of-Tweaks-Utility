namespace Tweaker.Core.Parsing;

public static class StartupCommand
{
    /// <summary>
    /// The program a startup command runs, e.g. "\"C:\App\app.exe\" -silent" → C:\App\app.exe.
    /// Environment variables are expanded. Returns null when no path can be found.
    /// </summary>
    public static string? ExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"'))
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        foreach (var ext in new[] { ".exe", ".lnk", ".bat", ".cmd" })
        {
            var i = c.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
            if (i > 0) return c[..(i + ext.Length)];
        }
        var space = c.IndexOf(' ');
        return space > 0 ? c[..space] : c;
    }
}
