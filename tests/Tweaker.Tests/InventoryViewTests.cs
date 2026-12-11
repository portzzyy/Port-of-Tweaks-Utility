using Tweaker.Core.Model;
using Tweaker.Core.Presentation;

namespace Tweaker.Tests;

public class InventoryViewTests
{
    [Fact]
    public void Empty_inventory_shows_unknown_and_never_throws()
    {
        var inv = new SystemInventory();
        var tiles = InventoryView.Tiles(inv);
        var sections = InventoryView.Sections(inv);

        Assert.Equal(7, tiles.Count);
        Assert.All(tiles, t => Assert.False(string.IsNullOrWhiteSpace(t.Value)));
        Assert.Contains(tiles, t => t.Value == Fmt.Unknown);
        Assert.Contains(sections, s => s.Title == "Processor");
        Assert.All(sections.SelectMany(s => s.Cards).SelectMany(c => c.Rows), r => Assert.False(string.IsNullOrWhiteSpace(r.Value)));
    }

    [Fact]
    public void Motherboard_tile_replaces_display_tile()
    {
        var inv = new SystemInventory
        {
            Board = new BoardInfo("ASUSTeK COMPUTER INC.", "ROG STRIX X870E-E GAMING WIFI7 R2", "American Megatrends Inc.", "1804", new DateOnly(2025, 11, 12)),
            Displays = [new DisplayInfo(@"\\.\DISPLAY1", "Monitor", true, 2560, 1440, 60, 165, 165)],
        };
        var tiles = InventoryView.Tiles(inv);
        Assert.DoesNotContain(tiles, t => t.Label == "Main display");
        var tile = tiles.Single(t => t.Label == "Motherboard");
        Assert.Equal("ROG STRIX X870E-E GAMING WIFI7 R2", tile.Value);
        Assert.Equal("BIOS 1804 · 2025-11-12", tile.Sub);
    }

    [Theory]
    [InlineData(2_500_000_000L, "2.5 Gbps")]
    [InlineData(100_000_000L, "100 Mbps")]
    [InlineData(0L, "unknown")]
    [InlineData(null, "unknown")]
    public void Bps(long? bps, string expected) => Assert.Equal(expected, Fmt.Bps(bps));

    [Fact]
    public void Gb_uses_whole_numbers_for_large_drives()
    {
        Assert.Equal("1863 GB", Fmt.Gb(2_000_398_934_016));
        Assert.Equal("15.9 GB", Fmt.Gb(17_045_651_456));
    }
}

public class MemorySlotNameTests
{
    [Theory]
    [InlineData("P0 CHANNEL A", "DIMM 1", "P0 CHANNEL A / DIMM 1")] // boards that repeat "DIMM 1" per channel
    [InlineData("BANK 0", "DIMM_A2", "BANK 0 / DIMM_A2")]
    [InlineData(null, "DIMM_A2", "DIMM_A2")]
    [InlineData("P0 CHANNEL B", null, "P0 CHANNEL B")]
    [InlineData("A2", "DIMM_A2", "DIMM_A2")]
    [InlineData(null, null, "unknown slot")]
    public void Slot_names_stay_distinct(string? bank, string? locator, string expected) =>
        Assert.Equal(expected, new MemoryModule(bank, locator, null, null, null, null, null, null).SlotName);
}
