using System.Windows.Media;
using System.Windows.Media.Imaging;
using ExplorerHelper.Services;

namespace ExplorerHelper.Tests;

public sealed class ImageLoaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("eh-image-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Writes a landscape JPEG, optionally tagged with an EXIF orientation.</summary>
    private string Jpeg(int width, int height, ushort? orientation)
    {
        var pixels = new byte[width * height * 3];
        var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3);
        BitmapMetadata? metadata = null;
        if (orientation is { } o)
        {
            metadata = new BitmapMetadata("jpg");
            metadata.SetQuery("/app1/ifd/{ushort=274}", o);
        }
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame, null, metadata, null));
        var path = Path.Combine(_root, $"{Guid.NewGuid():N}.jpg");
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    [Theory]
    [InlineData((ushort)6)]
    [InlineData((ushort)8)]
    public void A_portrait_phone_photo_comes_out_upright(ushort orientation)
    {
        var image = ImageLoader.Load(Jpeg(40, 20, orientation));
        Assert.Equal(20, image.PixelWidth);
        Assert.Equal(40, image.PixelHeight);
    }

    [Fact]
    public void An_untagged_photo_keeps_its_shape()
    {
        var image = ImageLoader.Load(Jpeg(40, 20, null));
        Assert.Equal(40, image.PixelWidth);
        Assert.Equal(20, image.PixelHeight);
    }

    [Fact]
    public void A_photo_larger_than_4K_decodes_at_4K()
    {
        var image = ImageLoader.Load(Jpeg(5000, 100, null));
        Assert.Equal(ImageLoader.MaxDecodeSide, image.PixelWidth);
    }

    [Fact]
    public void The_result_is_frozen_for_the_UI_thread_and_the_file_is_released()
    {
        var path = Jpeg(10, 10, 3);
        var image = ImageLoader.Load(path);
        Assert.True(image.IsFrozen);
        File.Delete(path); // throws if the decoder still held the file
    }
}
