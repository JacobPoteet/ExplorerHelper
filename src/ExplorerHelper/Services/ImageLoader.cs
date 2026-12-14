using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ExplorerHelper.Services;

/// <summary>
/// Decodes a photo for the preview. Safe to call off the UI thread: the result is frozen.
/// </summary>
public static class ImageLoader
{
    /// <summary>
    /// Photos larger than a 4K screen decode at that size. The pane never shows more pixels than
    /// that, and the smaller decode is several times faster.
    /// </summary>
    public const int MaxDecodeSide = 3840;

    // EXIF tag 274 in a JPEG's APP1 block, and the same tag in a TIFF's first IFD.
    private static readonly string[] OrientationQueries = ["/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"];

    public static BitmapSource Load(string path)
    {
        int width, height;
        ushort orientation;
        using (var probe = File.OpenRead(path))
        {
            var frame = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            width = frame.PixelWidth;
            height = frame.PixelHeight;
            orientation = ReadOrientation(frame.Metadata as BitmapMetadata);
        }

        using var stream = File.OpenRead(path);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = stream;
        bitmap.CacheOption = BitmapCacheOption.OnLoad; // read it all now, so the file isn't held open
        // Set one side only, so the aspect ratio holds, and never upscale.
        if (width >= height && width > MaxDecodeSide)
            bitmap.DecodePixelWidth = MaxDecodeSide;
        else if (height > width && height > MaxDecodeSide)
            bitmap.DecodePixelHeight = MaxDecodeSide;
        bitmap.EndInit();

        BitmapSource result = bitmap;
        if (TransformFor(orientation) is { } transform)
            result = new TransformedBitmap(bitmap, transform);
        result.Freeze(); // built on a worker thread, shown on the UI thread
        return result;
    }

    /// <summary>
    /// The rotation and flip that put a photo upright. A phone stores a portrait shot as a
    /// landscape frame plus this flag, and <see cref="BitmapImage"/> ignores the flag, so without
    /// it the preview shows the photo on its side. Null when nothing needs turning.
    /// </summary>
    public static Transform? TransformFor(ushort orientation) => orientation switch
    {
        2 => new ScaleTransform(-1, 1),
        3 => new RotateTransform(180),
        4 => new ScaleTransform(1, -1),
        5 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(270) } },
        6 => new RotateTransform(90),
        7 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(90) } },
        8 => new RotateTransform(270),
        _ => null,
    };

    private static ushort ReadOrientation(BitmapMetadata? metadata)
    {
        if (metadata is null)
            return 1;
        foreach (var query in OrientationQueries)
        {
            try
            {
                if (metadata.ContainsQuery(query) && metadata.GetQuery(query) is ushort value)
                    return value;
            }
            catch
            {
                // A format without that metadata path (PNG, GIF) throws rather than returning null.
            }
        }
        return 1;
    }
}
