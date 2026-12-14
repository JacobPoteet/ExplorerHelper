namespace ExplorerHelper.Controls;

/// <summary>
/// The sizing rules that let the preview and the triage deck work in a small window and at
/// full screen alike. Kept free of WPF so the numbers can be tested on their own.
/// </summary>
public static class PreviewSizing
{
    /// <summary>
    /// Icon size for a file with no visual preview (an exe, a zip): 40% of the shorter side of
    /// the pane, between 64 and 256 px. The shell hands out icons up to 256 px, so larger would blur.
    /// </summary>
    public static double IconSize(double width, double height) =>
        Math.Clamp(ShortSide(width, height) * 0.4, 64, 256);

    /// <summary>File name size under that icon: 15 px in a small pane, up to 24 px at full screen.</summary>
    public static double NameFontSize(double width, double height) =>
        Math.Clamp(ShortSide(width, height) / 28, 15, 24);

    /// <summary>
    /// Widest the caption may run before it wraps: the pane less a margin, capped so a line stays
    /// readable on an ultrawide screen.
    /// </summary>
    public static double CaptionWidth(double width) =>
        Math.Clamp(width - 48, 120, 900);

    /// <summary>Size of the KEEP / REJECT stamps relative to their designed size, from the card width.</summary>
    public static double StampScale(double cardWidth) =>
        Math.Clamp(cardWidth / 900, 0.4, 1);

    /// <summary>The deck trims its buttons, margins and hint line below this window size.</summary>
    public static bool IsCompactDeck(double width, double height) =>
        width < 760 || height < 600;

    /// <summary>
    /// Largest card for a file with no visual preview. A photo or a video uses all the room it is
    /// given; an exe icon on a full-screen card is a speck in an empty slab, so that card stays
    /// the size it would be in a modest window.
    /// </summary>
    public const double CompactCardMaxWidth = 720;

    /// <inheritdoc cref="CompactCardMaxWidth"/>
    public const double CompactCardMaxHeight = 560;

    /// <summary>
    /// Width of one review-pile tile so the tiles fill the pile edge to edge: as many columns of
    /// at least <paramref name="minTile"/> as fit, sharing out the rest of the row. A tile stops
    /// growing at <paramref name="maxTile"/>, which only leaves slack in a pile too narrow for a
    /// second column. <paramref name="gap"/> is the horizontal margin around each tile.
    /// </summary>
    public static double PileTileWidth(double available, double minTile = 150, double maxTile = 220, double gap = 8)
    {
        if (double.IsNaN(available) || available < minTile + gap)
            return minTile;
        var columns = Math.Max(1, (int)(available / (minTile + gap)));
        var width = Math.Min(available / columns - gap, maxTile);
        return Math.Floor(Math.Max(width, minTile));
    }

    private static double ShortSide(double width, double height)
    {
        var w = double.IsNaN(width) || width < 0 ? 0 : width;
        var h = double.IsNaN(height) || height < 0 ? 0 : height;
        return Math.Min(w, h);
    }
}
