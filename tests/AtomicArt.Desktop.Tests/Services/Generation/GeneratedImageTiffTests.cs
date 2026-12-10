using System.Runtime.InteropServices;

using FluentAssertions;
using ImageMagick;
using SkiaSharp;
using Xunit;
using Avalonia;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Imaging;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed class GeneratedImageTiffTests
{
    [Fact]
    public async Task WriteAsync_WithMaximumSourceCount_PreservesAllSourcesAfterAtlas()
    {
        byte[] image = EncodedImageTestData.Create(1, 1, SKColors.Blue);

        byte[] content = await TiffTestImages.CreateAsync(Enumerable.Repeat(image, ProviderResponseImageBuffer.MaximumImageCount).ToArray());

        using MemoryStream source = new(content, writable: false);
        using MagickImageCollection metadata = GeneratedImageTiff.ReadMetadata(source, CancellationToken.None);
        metadata.Should().HaveCount(ProviderResponseImageBuffer.MaximumImageCount + 1);
        IReadOnlyList<AttachedImageDto> originals = GeneratedImageTiff.ExtractPages(
            new AttachedImageDto("result.tiff", GeneratedImageTiff.ContentType, content), CancellationToken.None);
        originals.Should().HaveCount(ProviderResponseImageBuffer.MaximumImageCount);
    }

    [Fact]
    public void ReadAtlasPng_WithLegacyTiff_ComposesOriginalPages()
    {
        using MagickImageCollection pages = new();
        pages.Add(new MagickImage(EncodedImageTestData.Create(1, 1, SKColors.Red)));
        pages.Add(new MagickImage(EncodedImageTestData.Create(1, 1, SKColors.Blue)));
        using MemoryStream source = new(pages.ToByteArray(MagickFormat.Tiff), writable: false);

        byte[] content = GeneratedImageTiff.ReadAtlasPng(source, CancellationToken.None);

        using SKBitmap atlas = SKBitmap.Decode(content);
        atlas.Width.Should().Be(2);
        atlas.Height.Should().Be(1);
        atlas.GetPixel(0, 0).Should().Be(SKColors.Red);
        atlas.GetPixel(1, 0).Should().Be(SKColors.Blue);
    }

    [Fact]
    public async Task ReadPixelSize_WithTiff_ReturnsAtlasDimensionsForChatPreview()
    {
        byte[] content = await TiffTestImages.CreateAsync(
            EncodedImageTestData.Create(3, 2, SKColors.Red), EncodedImageTestData.Create(1, 4, SKColors.Blue));
        using MemoryStream source = new(content, writable: false);

        PixelSize size = PreviewBitmapDecoder.ReadPixelSize(source, CancellationToken.None);

        size.Should().Be(new PixelSize(6, 4));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(77)]
    [InlineData(255)]
    public async Task WriteAsync_WithRgbaPages_PreservesPixelsSizesOrderAndLosslessCompression(byte alpha)
    {
        SKColor color = new(123, 51, 217, alpha);
        using SKBitmap sourceBitmap = new(3, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        byte[] pixels = Enumerable.Range(0, 6).SelectMany(_ => new[] { color.Red, color.Green, color.Blue, color.Alpha }).ToArray();
        Marshal.Copy(pixels, 0, sourceBitmap.GetPixels(), pixels.Length);
        using SKPixmap sourcePixels = sourceBitmap.PeekPixels();
        using SKData encoded = sourcePixels.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("The test PNG must encode.");
        byte[] source = encoded.ToArray();

        byte[] content = await TiffTestImages.CreateAsync(source, EncodedImageTestData.Create(1, 4, SKColors.Blue));

        using MagickImageCollection pages = new(content);
        pages.Should().HaveCount(3);
        pages.Select(page => $"{page.Width}x{page.Height}:{page.GetAttribute("tiff:document")}").Should()
            .Equal($"6x4:{GeneratedImageTiff.AtlasDocumentName}", "3x2:", "1x4:");
        pages.Should().OnlyContain(page => page.Compression == CompressionMethod.Zip);
        using IPixelCollection<byte> actualPixels = pages[1].GetPixels();
        IMagickColor<byte> actualColor = actualPixels.GetPixel(0, 0).ToColor()
            ?? throw new InvalidDataException("The test TIFF must contain an RGBA pixel.");
        actualColor.R.Should().Be(color.Red);
        actualColor.G.Should().Be(color.Green);
        actualColor.B.Should().Be(color.Blue);
        actualColor.A.Should().Be(color.Alpha);
        using SKBitmap first = TiffTestImages.DecodePage(content, 1);
        using SKBitmap second = TiffTestImages.DecodePage(content, 2);
        first.Width.Should().Be(3);
        first.Height.Should().Be(2);
        first.GetPixel(0, 0).Should().Be(color);
        second.Width.Should().Be(1);
        second.Height.Should().Be(4);
        second.GetPixel(0, 3).Should().Be(SKColors.Blue);
        using SKBitmap atlas = TiffTestImages.DecodePage(content, 0);
        atlas.Width.Should().Be(6);
        atlas.Height.Should().Be(4);
        atlas.GetPixel(0, 0).Should().Be(color);
        atlas.GetPixel(3, 3).Should().Be(SKColors.Blue);
        atlas.GetPixel(2, 3).Alpha.Should().Be(0);
    }

    [Fact]
    public async Task ExtractPages_WithInsufficientAttachmentSlots_RejectsBeforeDecodingPages()
    {
        byte[] content = await TiffTestImages.CreateAsync(
            EncodedImageTestData.Create(1, 1, SKColors.Red), EncodedImageTestData.Create(1, 1, SKColors.Blue));
        AttachedImageDto container = new("result.tiff", GeneratedImageTiff.ContentType, content);

        Action extract = () => GeneratedImageTiff.ExtractPages(container, CancellationToken.None, maximumPageCount: 1);

        extract.Should().Throw<InvalidDataException>().WithMessage("*count limit*");
    }

    [Fact]
    public void ReadMetadata_WithExcessivePageCount_RejectsContainer()
    {
        using MagickImageCollection pages = new();

        for (int index = 0; index <= ProviderResponseImageBuffer.MaximumImageCount; index++)
        {
            pages.Add(new MagickImage(MagickColors.Red, 1, 1));
        }

        using MemoryStream source = new(pages.ToByteArray(MagickFormat.Tiff));

        Action read = () => GeneratedImageTiff.ReadMetadata(source, CancellationToken.None);

        read.Should().Throw<InvalidDataException>().WithMessage("*page count*");
    }
}
