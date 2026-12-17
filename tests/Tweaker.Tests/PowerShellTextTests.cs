using Tweaker.Core;
using Xunit;

namespace Tweaker.Tests;

public class PowerShellTextTests
{
    [Theory]
    [InlineData("Ethernet", "'Ethernet'")]
    [InlineData("a'b", "'a''b'")]
    [InlineData("a‘b", "'a‘‘b'")]
    [InlineData("a’; calc; ’", "'a’’; calc; ’’'")]
    [InlineData("‚‛", "'‚‚‛‛'")]
    public void Every_kind_of_single_quote_is_doubled(string input, string expected) =>
        Assert.Equal(expected, PowerShellText.Quote(input));
}
