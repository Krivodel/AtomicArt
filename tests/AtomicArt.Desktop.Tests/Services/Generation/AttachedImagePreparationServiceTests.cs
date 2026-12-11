using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Avalonia.Media.Imaging;
using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Dlss5;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed partial class AttachedImagePreparationServiceTests : DesktopControlTestBase
{
    private const int SourceWidth = 192;
    private const int SourceHeight = 144;

    [Fact]
    public async Task PrepareAsync_WithAcceptedImage_PreservesOriginalBytes()
    {
        byte[] content = CreateDeterministicPng();
        AttachedImageDto image = new(
            "source.png",
            GenerationImageContentTypes.Png,
            content);

        AttachedImageDto? result = await PrepareImageAsync(image, content.Length + 1);

        result.Should().BeSameAs(image);
        result?.Content.Should().BeSameAs(content);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareBitmapAsync_WithAvaloniaBitmap_SkipsEncodedImageDecoding(bool allowConversion)
    {
        await DispatchAsync(async () =>
        {
            byte[] sourceContent = CreateDeterministicPng();
            using SKBitmap sourceBitmap = Decode(sourceContent);
            using Bitmap bitmap = Dlss5BitmapPreparation.CreateAvaloniaBitmap(sourceBitmap);
            RecordingAttachedImageCodec codec = new()
            {
                LosslessEncoder = _ => new byte[90]
            };
            ImageModelOption selectedModel = CreateModel(100);
            ReferenceCompressionFormatsSetting formats = new();

            if (!allowConversion)
            {
                formats.SetAllowedFormats(Array.Empty<string>());
            }

            AttachedImagePreparationService service = CreateService(codec, formats);

            AttachedImageDto? result = await service.PrepareBitmapAsync(
                "source.png",
                bitmap,
                selectedModel,
                CancellationToken.None);

            result.Should().NotBeNull();
            codec.DecodeCallCount.Should().Be(0);
            codec.LosslessCalls.Should().ContainSingle()
                .Which.Should().Be((
                    allowConversion ? AttachedImageEncodingFormat.Webp : AttachedImageEncodingFormat.Png,
                    AttachedImageCompressionEffort.Fast));
        });
    }

    [Fact]
    public async Task PrepareAsync_WhenFastLosslessEncodingFits_PreservesPixels()
    {
        byte[] encodedPng = CreateDeterministicPng();
        SkiaAttachedImageCodec codec = new(
            TestApiConfiguration.CreateGenerationOptionsWrapper());
        using SKBitmap bitmap = Decode(encodedPng);
        byte[] fastLosslessBytes = codec.EncodeLosslessly(
                bitmap,
                AttachedImageEncodingFormat.Webp,
                AttachedImageCompressionEffort.Fast,
                CancellationToken.None)
            ?? throw new InvalidOperationException("Test WebP could not be encoded.");
        byte[] content = new byte[Math.Max(encodedPng.Length, fastLosslessBytes.Length) + 1];
        encodedPng.CopyTo(content, 0);
        AttachedImageDto image = new(
            "source.png",
            GenerationImageContentTypes.Png,
            content);
        int maxAttachedImageBytes = fastLosslessBytes.Length;

        AttachedImageDto? result = await PrepareImageAsync(image, maxAttachedImageBytes);

        result.Should().NotBeNull();
        result?.Content.LongLength.Should().BeLessThanOrEqualTo(maxAttachedImageBytes);
        using SKBitmap sourceBitmap = Decode(content);
        using SKBitmap preparedBitmap = Decode(result?.Content ?? []);
        preparedBitmap.Width.Should().Be(sourceBitmap.Width);
        preparedBitmap.Height.Should().Be(sourceBitmap.Height);
        ReadPixels(preparedBitmap).Should().Equal(ReadPixels(sourceBitmap));
    }

    [Fact]
    public async Task PrepareAsync_WithStrictLimit_ResizesUntilImageFits()
    {
        byte[] content = CreateDeterministicPng();
        AttachedImageDto image = new(
            "source.png",
            GenerationImageContentTypes.Png,
            content);
        const int MaxAttachedImageBytes = 1500;

        AttachedImageDto? result = await PrepareImageAsync(image, MaxAttachedImageBytes);

        result.Should().NotBeNull();
        result?.Content.LongLength.Should().BeLessThanOrEqualTo(MaxAttachedImageBytes);
        using SKBitmap preparedBitmap = Decode(result?.Content ?? []);
        preparedBitmap.Width.Should().BeLessThan(SourceWidth);
        preparedBitmap.Height.Should().BeLessThan(SourceHeight);
    }

    [Fact]
    public async Task PrepareAsync_WithUnstorableContentType_ConvertsToManagedFormat()
    {
        byte[] content = CreateDeterministicPng();
        AttachedImageDto image = new(
            "source.heic",
            GenerationImageContentTypes.Heic,
            content);

        AttachedImageDto? result = await PrepareImageAsync(image, content.Length * 2);

        result.Should().NotBeNull();
        result?.ContentType.Should().BeOneOf(
            GenerationImageContentTypes.Png,
            GenerationImageContentTypes.Webp);
        result?.FileName.Should().NotEndWith(".heic");
    }

    [Fact]
    public async Task PrepareAsync_WhenFastLosslessIsFarOverLimitAndQualityHundredFits_EncodesTwice()
    {
        RecordingAttachedImageCodec codec = CreateOversizedLosslessCodec(
            EncodeAtMaximumQuality);

        AttachedImageDto? result = await PrepareSyntheticImageAsync(codec);

        result.Should().NotBeNull();
        VerifySingleFastWebpLosslessCall(codec);
        codec.LossyCalls.Should().Equal(
            (AttachedImageEncodingFormat.Webp, 100));
    }

    [Fact]
    public async Task PrepareAsync_WhenFastLosslessIsCloseToLimit_TriesMaximumLossless()
    {
        RecordingAttachedImageCodec codec = new()
        {
            LosslessEncoder = effort => effort == AttachedImageCompressionEffort.Fast
                ? new byte[104]
                : new byte[100],
            LossyEncoder = _ => throw new InvalidOperationException("Lossy encoding was not expected.")
        };

        AttachedImageDto? result = await PrepareSyntheticImageAsync(codec);

        result.Should().NotBeNull();
        codec.LosslessCalls.Should().Equal(
            (AttachedImageEncodingFormat.Webp, AttachedImageCompressionEffort.Fast),
            (AttachedImageEncodingFormat.Webp, AttachedImageCompressionEffort.Maximum));
        codec.LossyCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task PrepareAsync_WhenMinimumQualityDoesNotFit_ReusesItForResize()
    {
        int maximumQualityAttempts = 0;
        RecordingAttachedImageCodec codec = CreateOversizedLosslessCodec(
            quality =>
            {
                if (quality == 35)
                {
                    return new byte[150];
                }

                if (quality == 100)
                {
                    maximumQualityAttempts++;

                    return maximumQualityAttempts == 1
                        ? new byte[200]
                        : new byte[90];
                }

                throw new InvalidOperationException("Unexpected lossy quality.");
            });

        AttachedImageDto? result = await PrepareSyntheticImageAsync(codec);

        result.Should().NotBeNull();
        codec.LossyCalls.Select(call => call.Quality)
            .Should()
            .Equal(100, 35, 100);
        codec.ResizeCalls.Should().ContainSingle();
    }

    [Fact]
    public async Task PrepareAsync_WhenQualitySearchIsNeeded_EncodesKnownBoundsOnce()
    {
        RecordingAttachedImageCodec codec = CreateOversizedLosslessCodec(
            quality => quality <= 75
                ? new byte[90]
                : new byte[110]);

        AttachedImageDto? result = await PrepareSyntheticImageAsync(codec);

        result.Should().NotBeNull();
        codec.LossyCalls.Count(call => call.Quality == 100).Should().Be(1);
        codec.LossyCalls.Count(call => call.Quality == 35).Should().Be(1);
        codec.LossyCalls.Should().HaveCountLessThanOrEqualTo(8);
    }

    [Fact]
    public async Task PrepareAsync_WhenLargeProbePredictsOversizedEncoding_ResizesBeforeFullEncoding()
    {
        const int largeWidth = 10923;
        int largeHeight =
            AttachedImagePreparationPlanner.MaximumWebpDimension;
        RecordingAttachedImageCodec codec = CreateOversizedLosslessCodec(
            EncodeAtMaximumQuality);
        codec.ImageInfo = new AttachedImageCodecInfo(
            largeWidth,
            largeHeight,
            SKAlphaType.Opaque);

        AttachedImageDto? result = await PrepareSyntheticImageAsync(codec);

        VerifyDecodedResizeCount(result, codec, 2);
        VerifySingleFastWebpLosslessCall(codec);
        codec.LossyCalls.Should().Equal(
            (AttachedImageEncodingFormat.Webp, 100),
            (AttachedImageEncodingFormat.Webp, 100));
        codec.ResizeCalls.Last().Width.Should().BeLessThan(largeWidth);
        codec.ResizeCalls.Last().Height.Should().BeLessThan(largeHeight);
    }

    [Fact]
    public async Task PrepareAsync_WhenLargeLosslessProbeFits_DoesNotReduceWorkingResolution()
    {
        const int largeWidth = 10923;
        IOptions<GenerationClientOptions> options =
            TestApiConfiguration.CreateGenerationOptionsWrapper();
        AttachedImagePreparationPlanner planner = new(options);
        int largeHeight =
            AttachedImagePreparationPlanner.MaximumWebpDimension;
        RecordingAttachedImageCodec codec = new()
        {
            ImageInfo = new AttachedImageCodecInfo(
                largeWidth,
                largeHeight,
                SKAlphaType.Opaque),
            LosslessEncoder = _ => new byte[100],
            LossyEncoder = _ => throw new InvalidOperationException(
                "Lossy encoding was not expected.")
        };

        AttachedImageDto? result = await PrepareSyntheticImageAsync(
            codec,
            contentLength: 10001,
            maxAttachedImageBytes: 10000);

        VerifyDecodedResizeCount(result, codec, 1);
        codec.ResizeCalls.Single().Should().Be(
            planner.CalculateEncodingProbeSize(codec.ImageInfo));
        codec.LosslessCalls.Should().Equal(
            (AttachedImageEncodingFormat.Webp, AttachedImageCompressionEffort.Fast),
            (AttachedImageEncodingFormat.Webp, AttachedImageCompressionEffort.Fast));
        codec.LossyCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task PrepareAsync_WhenWebpDimensionIsTooLarge_ResizesBeforeEncoding()
    {
        const int largeWidth = 20000;
        const int sourceHeight = 1000;
        RecordingAttachedImageCodec codec = new()
        {
            ImageInfo = new AttachedImageCodecInfo(
                largeWidth,
                sourceHeight,
                SKAlphaType.Opaque),
            LosslessEncoder = _ => throw new InvalidOperationException(
                "Oversized WebP lossless encoding was not expected."),
            LossyEncoder = EncodeAtMaximumQuality
        };

        AttachedImageDto? result = await PrepareSyntheticImageAsync(codec);

        VerifyDecodedResizeCount(result, codec, 1);
        codec.ResizeCalls.Single().Width
            .Should()
            .BeLessThanOrEqualTo(
                AttachedImagePreparationPlanner.MaximumWebpDimension);
        codec.LosslessCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task PrepareAsync_WhenLargeImageSupportsOnlyPng_EncodesEachResolutionOnce()
    {
        RecordingAttachedImageCodec codec = new()
        {
            ImageInfo = new AttachedImageCodecInfo(
                10923,
                16384,
                SKAlphaType.Opaque),
            LosslessEncoder = _ => new byte[90],
            LossyEncoder = _ => throw new InvalidOperationException(
                "Lossy encoding was not expected.")
        };
        string[] supportedContentTypes = [GenerationImageContentTypes.Png];

        AttachedImageDto? result = await PrepareSyntheticImageAsync(
            codec,
            supportedContentTypes: supportedContentTypes);

        VerifyDecodedResizeCount(result, codec, 2);
        codec.LosslessCalls.Should().Equal(
            (AttachedImageEncodingFormat.Png, AttachedImageCompressionEffort.Fast),
            (AttachedImageEncodingFormat.Png, AttachedImageCompressionEffort.Fast));
        codec.LossyCalls.Should().BeEmpty();
    }

    [Fact]
    public void ReadInfo_WithPng_ReturnsDimensionsWithoutPixelDecode()
    {
        byte[] content = CreateDeterministicPng();
        SkiaAttachedImageCodec codec = new(
            TestApiConfiguration.CreateGenerationOptionsWrapper());

        AttachedImageCodecInfo? result = codec.ReadInfo(content);

        result.Should().NotBeNull();
        result?.Width.Should().Be(SourceWidth);
        result?.Height.Should().Be(SourceHeight);
    }

    private static AttachedImagePreparationService CreateService(
        IAttachedImageCodec? codec = null,
        ReferenceCompressionFormatsSetting? compressionFormats = null)
    {
        IOptions<GenerationClientOptions> options =
            TestApiConfiguration.CreateGenerationOptionsWrapper();

        return new AttachedImagePreparationService(
            new AttachedImageSignatureValidator(),
            GenerationImageFormatRegistryTestFactory.Create(),
            codec ?? new SkiaAttachedImageCodec(
                TestApiConfiguration.CreateGenerationOptionsWrapper()),
            new AttachedImagePreparationConcurrencyLimiter(options),
            NullLogger<AttachedImagePreparationService>.Instance,
            new AttachedImagePreparationPlanner(options),
            options,
            compressionFormats ?? new ReferenceCompressionFormatsSetting());
    }

    private static RecordingAttachedImageCodec CreateOversizedLosslessCodec(
        Func<int, byte[]> lossyEncoder)
    {
        return new RecordingAttachedImageCodec
        {
            LosslessEncoder = _ => new byte[200],
            LossyEncoder = lossyEncoder
        };
    }

    private static ImageModelOption CreateModel(
        int maxAttachedImageBytes,
        IReadOnlyList<string>? supportedContentTypes = null)
    {
        return new ImageModelOption(
            "model",
            "Model",
            "provider",
            "provider-model",
            "panel",
            1024,
            1024,
            [new GenerationModelOptionMetadataDto("1:1")],
            ["1K"],
            [1],
            new GenerationModelTemperatureMetadataDto(0.1d, 2d, 1d, 0.1d),
            8,
            maxAttachedImageBytes,
            32L * 1024L * 1024L,
            supportedContentTypes
            ??
            [
                GenerationImageContentTypes.Png,
                GenerationImageContentTypes.Jpeg,
                GenerationImageContentTypes.Webp
            ],
            GenerationModelPricingMetadataTestFactory.CreateFreePricing());
    }

    private static byte[] CreateDeterministicPng()
    {
        using SKBitmap bitmap = new(
            SourceWidth,
            SourceHeight,
            SKColorType.Rgba8888,
            SKAlphaType.Opaque);

        for (int y = 0; y < SourceHeight; y++)
        {
            for (int x = 0; x < SourceWidth; x++)
            {
                bitmap.SetPixel(
                    x,
                    y,
                    new SKColor(
                        (byte)((x * 37 + y * 11) % byte.MaxValue),
                        (byte)((x * 13 + y * 29) % byte.MaxValue),
                        (byte)((x * 7 + y * 43) % byte.MaxValue)));
            }
        }

        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Test PNG could not be encoded.");

        return data.ToArray();
    }

    private static async Task<AttachedImageDto?> PrepareSyntheticImageAsync(
        IAttachedImageCodec codec,
        int contentLength = 101,
        int maxAttachedImageBytes = 100,
        IReadOnlyList<string>? supportedContentTypes = null)
    {
        AttachedImageDto image = new(
            "source.png",
            GenerationImageContentTypes.Png,
            new byte[contentLength]);
        ImageModelOption selectedModel = CreateModel(
            maxAttachedImageBytes,
            supportedContentTypes);
        AttachedImagePreparationService service = CreateService(codec);

        return await service.PrepareAsync(
            image,
            selectedModel,
            CancellationToken.None);
    }

    private static async Task<AttachedImageDto?> PrepareImageAsync(
        AttachedImageDto image,
        int maxAttachedImageBytes)
    {
        ImageModelOption selectedModel = CreateModel(maxAttachedImageBytes);
        AttachedImagePreparationService service = CreateService();

        return await service.PrepareAsync(
            image,
            selectedModel,
            CancellationToken.None);
    }

    private static byte[] EncodeAtMaximumQuality(int quality)
    {
        if (quality != 100)
        {
            throw new InvalidOperationException("Unexpected lossy quality.");
        }

        return new byte[90];
    }

    private static void VerifyDecodedResizeCount(
        AttachedImageDto? result,
        RecordingAttachedImageCodec codec,
        int expectedResizeCount)
    {
        result.Should().NotBeNull();
        codec.DecodeCallCount.Should().Be(1);
        codec.ResizeCalls.Should().HaveCount(expectedResizeCount);
    }

    private static void VerifySingleFastWebpLosslessCall(RecordingAttachedImageCodec codec)
    {
        codec.LosslessCalls.Should().Equal(
            (AttachedImageEncodingFormat.Webp, AttachedImageCompressionEffort.Fast));
    }

    private static SKBitmap Decode(byte[] content)
    {
        return SKBitmap.Decode(content)
            ?? throw new InvalidOperationException("Test image could not be decoded.");
    }

    private static SKColor[] ReadPixels(SKBitmap bitmap)
    {
        SKColor[] pixels = new SKColor[bitmap.Width * bitmap.Height];

        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                pixels[(y * bitmap.Width) + x] = bitmap.GetPixel(x, y);
            }
        }

        return pixels;
    }
}
