using Tweaker.Apply;
using Xunit;

namespace Tweaker.Tests;

public class WindowsOutputTests
{
    [Theory]
    [InlineData("Minimum Possible Setting: 0x00000000\nMaximum Possible Setting: 0x00000064\nCurrent AC Power Setting Index: 0x00000064\nCurrent DC Power Setting Index: 0x00000005", 100)]
    [InlineData("Possible Setting Index: 000\nIndex der aktuellen Wechselstromeinstellung: 0x00000001\nIndex der aktuellen Gleichstromeinstellung: 0x00000000", 1)]
    public void Power_value_is_read_in_any_language(string output, int expected) =>
        Assert.Equal(expected, PowerSettingProvider.ParseAcValue(output));

    [Theory]
    [InlineData("Ja", "yes")]
    [InlineData("Yes", "yes")]
    [InlineData("Non", "no")]
    [InlineData("Enhanced", "enhanced")]
    public void Boot_option_values_are_the_same_in_any_language(string shown, string expected) =>
        Assert.Equal(expected, BcdOptionProvider.Normalize(shown));
}
