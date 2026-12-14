using ExplorerHelper.Controls;

namespace ExplorerHelper.Tests;

public class PreviewSizingTests
{
    [Fact]
    public void Icon_is_never_smaller_than_64_in_a_tiny_pane()
    {
        Assert.Equal(64, PreviewSizing.IconSize(150, 120));
    }

    [Fact]
    public void Icon_grows_with_the_pane_and_stops_at_the_shells_256()
    {
        var small = PreviewSizing.IconSize(400, 300);
        var large = PreviewSizing.IconSize(1800, 950);
        Assert.True(large > small);
        Assert.Equal(256, PreviewSizing.IconSize(3840, 2000));
    }

    [Theory]
    [InlineData(double.NaN, double.NaN)]
    [InlineData(0, 0)]
    [InlineData(-10, 500)]
    public void Unmeasured_pane_gets_the_minimum_sizes(double w, double h)
    {
        Assert.Equal(64, PreviewSizing.IconSize(w, h));
        Assert.Equal(15, PreviewSizing.NameFontSize(w, h));
    }

    [Fact]
    public void Caption_wraps_inside_the_pane_and_caps_on_an_ultrawide()
    {
        Assert.Equal(252, PreviewSizing.CaptionWidth(300));
        Assert.Equal(900, PreviewSizing.CaptionWidth(5000));
    }

    [Theory]
    [InlineData(700, 900, true)]
    [InlineData(1200, 560, true)]
    [InlineData(1920, 1080, false)]
    public void Deck_goes_compact_in_a_small_window(double w, double h, bool compact)
    {
        Assert.Equal(compact, PreviewSizing.IsCompactDeck(w, h));
    }

    [Fact]
    public void Stamps_shrink_on_a_narrow_card_but_never_vanish()
    {
        Assert.Equal(1, PreviewSizing.StampScale(1600));
        Assert.Equal(0.4, PreviewSizing.StampScale(100));
    }

    [Theory]
    [InlineData(760)]
    [InlineData(930)]
    [InlineData(1900)]
    public void Pile_tiles_fill_the_row_within_their_bounds(double available)
    {
        const double gap = 8;
        var tile = PreviewSizing.PileTileWidth(available);
        Assert.InRange(tile, 150, 220);
        var columns = (int)(available / (tile + gap));
        // Under one column's worth of rounding left over: the row is filled edge to edge.
        Assert.True(available - columns * (tile + gap) < columns,
            $"{available}px fits {columns} tiles of {tile}px with too much left over");
    }

    [Fact]
    public void A_pile_too_narrow_for_two_columns_grows_its_one_tile_to_the_cap()
    {
        Assert.Equal(220, PreviewSizing.PileTileWidth(252));
        Assert.Equal(200, PreviewSizing.PileTileWidth(208));
    }

    [Fact]
    public void A_full_screen_pile_gets_many_columns_not_one()
    {
        // Half of a 1920 px screen, less margins and the scrollbar.
        var tile = PreviewSizing.PileTileWidth(900);
        Assert.True(900 / (tile + 8) >= 4);
    }

    [Fact]
    public void A_pile_narrower_than_one_tile_still_gets_the_minimum()
    {
        Assert.Equal(150, PreviewSizing.PileTileWidth(100));
        Assert.Equal(150, PreviewSizing.PileTileWidth(double.NaN));
    }
}
