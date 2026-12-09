using Tweaker.Apply;
using Tweaker.Core.Hosts;
using Tweaker.Core.Presentation;
using Xunit;

namespace Tweaker.Tests;

public class HostsAndCleanerTests
{
    private const string Sample =
        "# Copyright (c) 1993-2009 Microsoft Corp.\r\n" +
        "#\r\n" +
        "#      102.54.94.97     rhino.acme.com          # source server\r\n" +
        "#\t127.0.0.1       localhost\r\n" +
        "0.0.0.0\tads.example.com\t# added\r\n" +
        "# 0.0.0.0 tracker.example.net\r\n";

    [Fact]
    public void Parses_entries_and_keeps_comments_out()
    {
        var e = HostsFile.Parse(Sample);
        Assert.Equal(4, e.Count); // rhino, localhost, ads, tracker
        var ads = e.Single(x => x.Hosts[0] == "ads.example.com");
        Assert.True(ads.Enabled);
        Assert.True(ads.IsBlock);
        Assert.Equal("added", ads.Comment);
        Assert.False(e.Single(x => x.Hosts[0] == "tracker.example.net").Enabled);
    }

    [Fact]
    public void Edits_preserve_every_other_line()
    {
        var added = HostsFile.Add(Sample, "0.0.0.0", "Ads2.Example.com", null);
        Assert.StartsWith(Sample, added);
        Assert.EndsWith("0.0.0.0\tads2.example.com\r\n", added);

        var ads = HostsFile.Parse(Sample).Single(x => x.Hosts[0] == "ads.example.com");
        var removed = HostsFile.Remove(Sample, ads.LineIndex);
        Assert.DoesNotContain("ads.example.com", removed);
        Assert.Contains("rhino.acme.com", removed);
        Assert.EndsWith("\r\n", removed);

        var off = HostsFile.SetEnabled(Sample, ads.LineIndex, false);
        Assert.Contains("# 0.0.0.0\tads.example.com", off);
        var tracker = HostsFile.Parse(Sample).Single(x => x.Hosts[0] == "tracker.example.net");
        Assert.Contains("\r\n0.0.0.0 tracker.example.net\r\n", HostsFile.SetEnabled(Sample, tracker.LineIndex, true));
    }

    [Theory]
    [InlineData("download.windowsupdate.com")]
    [InlineData("WDCP.microsoft.com")]
    [InlineData("vanguard.riotgames.com")]
    [InlineData("client.easyanticheat.net")]
    [InlineData("localhost")]
    public void Sensitive_domains_are_allowed_but_warned(string host)
    {
        Assert.Null(HostsFile.Problem("0.0.0.0", host));
        Assert.NotNull(HostsFile.Warning(host));
        Assert.Contains(host.ToLowerInvariant(), HostsFile.Add(Sample, "0.0.0.0", host, null));
    }

    [Fact]
    public void Ordinary_sites_have_no_warning() => Assert.Null(HostsFile.Warning("ads.example.com"));

    [Theory]
    [InlineData("0.0.0.0", "http://ads.example.com")]
    [InlineData("0.0.0.0", "*.example.com")]
    [InlineData("not-an-ip", "ads.example.com")]
    [InlineData("0.0.0.0", "bad host")]
    public void Refuses_malformed_entries(string address, string host) => Assert.NotNull(HostsFile.Problem(address, host));

    [Fact]
    public void Enabling_a_commented_line_uncomments_it()
    {
        var localhost = HostsFile.Parse(Sample).Single(x => x.Hosts[0] == "localhost");
        Assert.Contains("\r\n127.0.0.1       localhost\r\n", HostsFile.SetEnabled(Sample, localhost.LineIndex, true));
    }

    [Fact]
    public void Cleaner_never_targets_update_caches_prefetch_or_user_data()
    {
        var roots = Cleaner.Categories().SelectMany(c => c.Roots).Select(r => r.Path.ToLowerInvariant()).ToList();
        Assert.NotEmpty(roots);
        Assert.DoesNotContain(roots, r => r.Contains("softwaredistribution") || r.Contains("prefetch") || r.Contains("deliveryoptimization"));
        Assert.DoesNotContain(roots, r => r.EndsWith("cookies") || r.Contains("login data") || r.Contains("history"));
        Assert.DoesNotContain(roots, r => r.TrimEnd(Path.DirectorySeparatorChar).Length <= 3); // never a drive root
    }

    [Fact]
    public void Cleaner_defaults_keep_crash_dumps_and_recycle_bin()
    {
        var c = Cleaner.Categories().ToDictionary(x => x.Id);
        Assert.False(c["crash-dumps"].DefaultOn);
        Assert.False(c["recycle-bin"].DefaultOn);
        Assert.True(c["user-temp"].DefaultOn);
        Assert.All(c["user-temp"].Roots, r => Assert.True(r.MinAgeHours >= 24));
    }

    [Theory]
    [InlineData(null, true, "On (Windows hypervisor running)")]
    [InlineData(false, true, "On (Windows hypervisor running)")]
    [InlineData(true, false, "On")]
    [InlineData(false, false, "Off in BIOS")]
    [InlineData(null, null, "unknown")]
    public void Virtualization_reads_through_the_hypervisor_quirk(bool? fw, bool? hv, string expected) =>
        Assert.Equal(expected, Fmt.Virtualization(fw, hv));
}
