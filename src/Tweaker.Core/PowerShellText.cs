namespace Tweaker.Core;

/// <summary>Text handed to PowerShell as data, never as code.</summary>
public static class PowerShellText
{
    /// <summary>
    /// A single-quoted PowerShell string. PowerShell ends such a string at curly quotes too, not only at the plain
    /// apostrophe, so every one of them is doubled.
    /// </summary>
    public static string Quote(string s)
    {
        var text = new System.Text.StringBuilder("'");
        foreach (var c in s)
        {
            text.Append(c);
            if (c is '\'' or '‘' or '’' or '‚' or '‛') text.Append(c);
        }
        return text.Append('\'').ToString();
    }
}
