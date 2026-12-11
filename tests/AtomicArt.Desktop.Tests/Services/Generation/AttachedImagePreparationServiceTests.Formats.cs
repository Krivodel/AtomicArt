using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed partial class AttachedImagePreparationServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareAsync_WithOpaquePngAndAlphaChannel_PreservesResolutionInJpeg(bool allowPng)
    {
        using SKBitmap source = new(SourceWidth, SourceHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        uint state = 0x12345678;

        for (int y = 0; y < SourceHeight; y++)
        {
            for (int x = 0; x < SourceWidth; x++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                source.SetPixel(x, y, new SKColor((byte)state, (byte)(state >> 8), (byte)(state >> 16), 255));
            }
        }

        using SKImage sourceImage = SKImage.FromBitmap(source);
        using SKData encoded = sourceImage.Encode(SKEncodedImageFormat.Png, 100);
        byte[] content = encoded.ToArray();
        SkiaAttachedImageCodec codec = new(TestApiConfiguration.CreateGenerationOptionsWrapper());
        codec.ReadInfo(content)?.AlphaType.Should().NotBe(SKAlphaType.Opaque);
        using SKBitmap decodedSource = Decode(content);
        byte[] expectedJpeg = codec.EncodeWithLoss(decodedSource, AttachedImageEncodingFormat.Jpeg, 100, CancellationToken.None)
            ?? throw new InvalidOperationException("The JPEG fixture could not be encoded.");
        content.Length.Should().BeGreaterThan(expectedJpeg.Length);
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(allowPng
            ? new string[] { GenerationImageContentTypes.Png, GenerationImageContentTypes.Jpeg }
            : new string[] { GenerationImageContentTypes.Jpeg });
        AttachedImagePreparationService service = CreateService(codec, setting);
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, content);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(expectedJpeg.Length), CancellationToken.None);

        result.Should().NotBeNull();
        result?.ContentType.Should().Be(GenerationImageContentTypes.Jpeg);
        result?.Content.Length.Should().BeLessThanOrEqualTo(expectedJpeg.Length);
        using SKBitmap output = Decode(result?.Content ?? Array.Empty<byte>());
        output.Width.Should().Be(SourceWidth);
        output.Height.Should().Be(SourceHeight);
    }

    [Fact]
    public async Task PrepareAsync_WithOpaque4kAlphaImageAndPngJpegAllowed_TriesJpegBeforeResizing()
    {
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(new string[] { GenerationImageContentTypes.Png, GenerationImageContentTypes.Jpeg });
        RecordingAttachedImageCodec codec = new()
        {
            ImageInfo = new AttachedImageCodecInfo(4096, 4096, SKAlphaType.Unpremul),
            FillColor = SKColors.CornflowerBlue,
            LosslessEncoder = _ => new byte[200],
            LossyEncoder = _ => new byte[90]
        };
        AttachedImagePreparationService service = CreateService(codec, setting);
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, new byte[200]);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(100), CancellationToken.None);

        result?.ContentType.Should().Be(GenerationImageContentTypes.Jpeg);
        codec.LossyCalls.Should().ContainSingle().Which.Format.Should().Be(AttachedImageEncodingFormat.Jpeg);
        codec.ResizeCalls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(GenerationImageContentTypes.Png, AttachedImageEncodingFormat.Png)]
    [InlineData(GenerationImageContentTypes.Jpeg, AttachedImageEncodingFormat.Jpeg)]
    [InlineData(GenerationImageContentTypes.Webp, AttachedImageEncodingFormat.Webp)]
    public async Task PrepareAsync_WithOneAllowedFormat_UsesOnlyThatEncoder(string contentType, AttachedImageEncodingFormat format)
    {
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(new string[] { contentType });
        RecordingAttachedImageCodec codec = new()
        {
            LosslessEncoder = _ => new byte[90],
            LossyEncoder = _ => new byte[90]
        };
        AttachedImagePreparationService service = CreateService(codec, setting);
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, new byte[200]);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(100), CancellationToken.None);

        result.Should().NotBeNull();
        result?.ContentType.Should().Be(contentType);
        codec.LosslessCalls.Select(call => call.Format).Concat(codec.LossyCalls.Select(call => call.Format))
            .Should().NotBeEmpty().And.OnlyContain(used => used == format);
    }

    [Fact]
    public async Task PrepareAsync_WithWebpDisabledAndTransparentImage_PreservesAlphaInPng()
    {
        using SKBitmap source = new(SourceWidth, SourceHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        source.Erase(new SKColor(20, 40, 60, 128));
        using SKImage sourceImage = SKImage.FromBitmap(source);
        using SKData encoded = sourceImage.Encode(SKEncodedImageFormat.Png, 100);
        byte[] content = encoded.ToArray();
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(new string[] { GenerationImageContentTypes.Png, GenerationImageContentTypes.Jpeg });
        AttachedImagePreparationService service = CreateService(compressionFormats: setting);
        AttachedImageDto image = new("source.heic", GenerationImageContentTypes.Heic, content);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(content.Length * 2), CancellationToken.None);

        result?.ContentType.Should().Be(GenerationImageContentTypes.Png);
        using SKBitmap prepared = Decode(result?.Content ?? Array.Empty<byte>());
        prepared.AlphaType.Should().NotBe(SKAlphaType.Opaque);
        prepared.GetPixel(0, 0).Alpha.Should().Be(128);
    }

    [Fact]
    public async Task PrepareAsync_WithOnlyJpegAllowedAndAlpha_RejectsWithoutFlatteningOrUsingOtherFormats()
    {
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(new string[] { GenerationImageContentTypes.Jpeg });
        RecordingAttachedImageCodec codec = new() { ImageInfo = new AttachedImageCodecInfo(32, 32, SKAlphaType.Unpremul) };
        AttachedImagePreparationService service = CreateService(codec, setting);
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, new byte[200]);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(100), CancellationToken.None);

        result.Should().BeNull();
        codec.LosslessCalls.Should().BeEmpty();
        codec.LossyCalls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareAsync_WithoutAnAllowedFormatSupportedByTheModel_RejectsBeforeDecoding(bool allowUnsupportedPng)
    {
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(allowUnsupportedPng ? new string[] { GenerationImageContentTypes.Png } : Array.Empty<string>());
        RecordingAttachedImageCodec codec = new();
        AttachedImagePreparationService service = CreateService(codec, setting);
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, new byte[200]);
        ImageModelOption model = CreateModel(100, new string[] { GenerationImageContentTypes.Jpeg });

        AttachedImageDto? result = await service.PrepareAsync(image, model, CancellationToken.None);

        result.Should().BeNull();
        codec.DecodeCallCount.Should().Be(0);
        codec.LosslessCalls.Should().BeEmpty();
        codec.LossyCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task PrepareAsync_WithConversionDisabled_PreservesAnAlreadyAcceptedReference()
    {
        byte[] content = CreateDeterministicPng();
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, content);
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(Array.Empty<string>());
        AttachedImagePreparationService service = CreateService(compressionFormats: setting);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(content.Length), CancellationToken.None);

        result.Should().BeSameAs(image);
    }

    [Theory]
    [InlineData(GenerationImageContentTypes.Png, AttachedImageEncodingFormat.Png)]
    [InlineData(GenerationImageContentTypes.Jpeg, AttachedImageEncodingFormat.Jpeg)]
    [InlineData(GenerationImageContentTypes.Webp, AttachedImageEncodingFormat.Webp)]
    public async Task PrepareAsync_WithNoFormatsSelected_CompressesOnlyInTheOriginalFormat(string contentType, AttachedImageEncodingFormat format)
    {
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(Array.Empty<string>());
        RecordingAttachedImageCodec codec = new()
        {
            LosslessEncoder = _ => new byte[90],
            LossyEncoder = _ => new byte[90]
        };
        AttachedImagePreparationService service = CreateService(codec, setting);
        AttachedImageDto image = new("source", contentType, new byte[200]);

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(100), CancellationToken.None);

        result?.ContentType.Should().Be(contentType);
        codec.LosslessCalls.Select(call => call.Format).Concat(codec.LossyCalls.Select(call => call.Format))
            .Should().NotBeEmpty().And.OnlyContain(used => used == format);
    }

    [Fact]
    public async Task PrepareAsync_WithNoFormatsSelectedAndLargePng_ResizesWithoutChangingFormat()
    {
        byte[] content = CreateDeterministicPng();
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(Array.Empty<string>());
        AttachedImagePreparationService service = CreateService(compressionFormats: setting);
        AttachedImageDto image = new("source.png", GenerationImageContentTypes.Png, content);
        const int MaxBytes = 1500;

        AttachedImageDto? result = await service.PrepareAsync(image, CreateModel(MaxBytes), CancellationToken.None);

        result?.ContentType.Should().Be(GenerationImageContentTypes.Png);
        result?.Content.Length.Should().BeLessThanOrEqualTo(MaxBytes);
        using SKBitmap prepared = Decode(result?.Content ?? Array.Empty<byte>());
        prepared.Width.Should().BeLessThan(SourceWidth);
        prepared.Height.Should().BeLessThan(SourceHeight);
    }
}
