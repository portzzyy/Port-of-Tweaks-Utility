using Tweaker.Core.Health;
using Tweaker.Core.Model;
using Tweaker.Core.Reporting;

namespace Tweaker.Tests;

public class HtmlReportTests
{
    private static string Render(SystemInventory inv) => HtmlReport.Render(inv, HealthEngine.Evaluate(inv));

    [Fact]
    public void Is_self_contained_with_no_scripts_or_external_resources()
    {
        var html = Render(new SystemInventory { Events = new EventSummary(30, 0, 0, 0, 0, null, []) });
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("src=", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<link", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("default-src 'none'", html);
    }

    [Fact]
    public void Machine_data_is_html_escaped()
    {
        // Startup entries and process names come from the machine and must never become markup.
        var inv = new SystemInventory { StartupEntries = [new StartupEntry("HKCU", "<script>alert(1)</script>", "\"a\" & <b>")] };
        var html = Render(inv);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("&lt;b&gt;", html);
    }

    [Fact]
    public void Gate_banner_and_severity_badges_render()
    {
        var inv = new SystemInventory { Events = new EventSummary(30, 2, 0, 0, 0, null, []) };
        var html = Render(inv);
        Assert.Contains("class=\"gate\"", html);
        Assert.Contains("<strong>Fix stability before tuning.</strong>", html);
        Assert.Contains("sev-critical", html);
    }

    [Fact]
    public void Tables_keep_escaped_pipes_inside_cells()
    {
        var html = Render(new SystemInventory { StartupEntries = [new StartupEntry("HKCU", "a|b", "x")] });
        Assert.Contains("<td>a|b</td>", html);
    }

    [Fact]
    public void Only_http_links_become_anchors()
    {
        var html = HtmlReport.FromMarkdown("- https://www.nvidia.com/en-us/drivers/\n- javascript:alert(1)\n");
        Assert.Contains("<a href=\"https://www.nvidia.com/en-us/drivers/\"", html);
        Assert.DoesNotContain("href=\"javascript", html);
    }
}
