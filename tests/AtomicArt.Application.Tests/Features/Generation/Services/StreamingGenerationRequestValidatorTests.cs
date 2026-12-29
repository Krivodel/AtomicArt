using System.Text.Json;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Application.Common.Models;
using AtomicArt.Application.Features.Generation.Interfaces;
using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Application.Features.Generation.Services;
using AtomicArt.Contracts.Generation;
using AtomicArt.Domain.Generation;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Application.Tests.Features.Generation.Services;

public sealed class StreamingGenerationRequestValidatorTests
{
    private static readonly Guid LogicalGenerationId =
        Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Theory]
    [InlineData("minimal", "auto", "auto", true)]
    [InlineData("medium", "transparent", "low", true)]
    [InlineData("high", "opaque", "high", true)]
    [InlineData("high", "auto", "original", true)]
    [InlineData("low", "auto", "auto", false)]
    [InlineData("high", "checkerboard", "auto", false)]
    [InlineData("medium", "auto", "medium", false)]
    public async Task ValidateAsync_WithNanoBanana3_EnforcesSupportedThinkingAndImageOptions(
        string thinking, string background, string referenceDetail, bool isSupported)
    {
        const string ModelId = "openrouter-nano-banana-3";
        TestContext context = CreateContext(ModelId);
        Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("auto"),
            [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("2K"),
            [GenerationParameterNames.ThinkingLevel] = JsonSerializer.SerializeToElement(thinking),
            [GenerationParameterNames.Background] = JsonSerializer.SerializeToElement(background),
            [GenerationParameterNames.ReferenceDetail] = JsonSerializer.SerializeToElement(referenceDetail)
        };

        Result<StreamingImageGenerationRequest> result = await context.Validator.ValidateAsync(
            CreateMetadata(parameters, ModelId), Array.Empty<IGenerationAttachmentSource>(),
            context.ModelDefinition, CancellationToken.None);

        result.IsSuccess.Should().Be(isSupported);

        if (isSupported)
        {
            result.Value?.ThinkingLevel.Should().Be(thinking);
            result.Value?.Parameters[GenerationParameterNames.Background].GetString().Should().Be(background);
            result.Value?.Parameters[GenerationParameterNames.ReferenceDetail].GetString().Should().Be(referenceDetail);
        }
    }

    [Theory]
    [InlineData("auto", false)]
    [InlineData("1K", true)]
    [InlineData("2K", true)]
    [InlineData("4K", true)]
    [InlineData("custom", false)]
    public async Task ValidateAsync_WithOpenAI_EnforcesResolutionPresets(string resolution, bool expected)
    {
        const string modelId = "gpt-image-2-6-sunburst";
        TestContext context = CreateContext(modelId);
        Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("auto"),
            [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement(resolution)
        };

        Result<StreamingImageGenerationRequest> result = await context.Validator.ValidateAsync(
            CreateMetadata(parameters, modelId), [], context.ModelDefinition, CancellationToken.None);

        result.IsSuccess.Should().Be(expected);
    }

    [Theory]
    [InlineData("imageCount")]
    [InlineData("n")]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("moderation")]
    [InlineData("output_format")]
    [InlineData("stream")]
    [InlineData("previous_request_id")]
    [InlineData("store")]
    [InlineData("temperature")]
    public async Task ValidateAsync_WithUnsupportedOpenAIParameter_RejectsRequest(string name)
    {
        const string modelId = "gpt-image-2-6-flare";
        TestContext context = CreateContext(modelId);
        Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("auto"),
            [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("1K"),
            [name] = JsonSerializer.SerializeToElement("override")
        };

        Result<StreamingImageGenerationRequest> result = await context.Validator.ValidateAsync(
            CreateMetadata(parameters, modelId), [], context.ModelDefinition, CancellationToken.None);

        result.IsValidationError.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, GenerationEditLayerKind.Mask, false)]
    [InlineData(1, GenerationEditLayerKind.Mask, true)]
    [InlineData(16, GenerationEditLayerKind.Markup, true)]
    [InlineData(17, GenerationEditLayerKind.Markup, false)]
    [InlineData(1, (GenerationEditLayerKind)42, false)]
    public async Task ValidateAsync_WithOpenAIEditLayer_CountsOnlySourceImages(
        int referenceCount, GenerationEditLayerKind layer, bool expected)
    {
        byte[] image = GenerationImageTestData.ValidPngBytes;
        GenerationAttachmentMetadataDto[] attachments = Enumerable.Range(0, referenceCount + 1)
            .Select(index => new GenerationAttachmentMetadataDto(
                index, $"{index}.png", GenerationImageContentTypes.Png, image.Length, 1, 1,
                index == referenceCount ? layer : null)).ToArray();

        Result<StreamingImageGenerationRequest> result = await ValidateEditAsync(attachments, image);

        result.IsSuccess.Should().Be(expected);
        if (expected)
        {
            result.Value?.Attachments.Should().HaveCount(referenceCount);
            result.Value?.EditLayer?.Metadata.Should().Be(attachments[^1]);
        }
    }

    [Theory]
    [InlineData(1, 1, 2, null)]
    [InlineData(2, 1, 4, null)]
    [InlineData(2, 2, 6, null)]
    [InlineData(1, 1, 4, GenerationEditLayerKind.Markup)]
    public async Task ValidateAsync_WithInvalidEditLayer_RejectsMissingAlphaWrongDimensionsAndDuplicateLayers(
        int referenceWidth, int layerWidth, byte pngColorType, GenerationEditLayerKind? previousLayer)
    {
        byte[] image = GenerationImageTestData.ValidPngBytes;
        image[25] = pngColorType;
        GenerationAttachmentMetadataDto source = new(0, "source.png", GenerationImageContentTypes.Png, image.Length, referenceWidth, 1);
        GenerationAttachmentMetadataDto mask = new(1, "mask.png", GenerationImageContentTypes.Png, image.Length, layerWidth, 1, GenerationEditLayerKind.Mask);
        GenerationAttachmentMetadataDto[] attachments = previousLayer.HasValue
            ? [source, mask with { EditLayer = previousLayer }, mask with { Index = 2 }]
            : [source, mask];

        Result<StreamingImageGenerationRequest> result = await ValidateEditAsync(attachments, image);

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task ValidateAsync_WithUnknownParameter_ReturnsValidationError()
    {
        TestContext context = CreateContext();
        Dictionary<string, JsonElement> parameters =
            CreateValidParameters();
        parameters["unknownParameter"] =
            JsonSerializer.SerializeToElement(true);
        GenerationRequestMetadataDto metadata = CreateMetadata(parameters);

        Result<StreamingImageGenerationRequest> result =
            await context.Validator.ValidateAsync(
                metadata,
                Array.Empty<IGenerationAttachmentSource>(),
                context.ModelDefinition,
                CancellationToken.None);

        result.IsValidationError.Should().BeTrue();
        result.ErrorCode.Should().Be(
            GenerationProtocolErrorCodes.InvalidParameters);
    }

    [Fact]
    public async Task ValidateAsync_WithAllowedParameters_AppliesOptionalDefault()
    {
        TestContext context = CreateContext();
        Dictionary<string, JsonElement> parameters =
            CreateValidParameters();
        parameters.Remove(GenerationParameterNames.Temperature);
        GenerationRequestMetadataDto metadata = CreateMetadata(parameters);

        Result<StreamingImageGenerationRequest> result =
            await context.Validator.ValidateAsync(
                metadata,
                Array.Empty<IGenerationAttachmentSource>(),
                context.ModelDefinition,
                CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value?.Temperature.Should().Be(
            context.ModelDefinition.Metadata.Temperature.Default);
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2", "auto", true)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "auto", true)]
    [InlineData("openrouter-gpt-image-2-5-flare", "auto", true)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "high", true)]
    [InlineData("openrouter-gpt-image-2-5-flare", "high", true)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "xhigh", true)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "max", true)]
    [InlineData("openrouter-gpt-image-2-5-flare", "xhigh", true)]
    [InlineData("openrouter-gpt-image-2-5-flare", "max", true)]
    [InlineData("openrouter-gpt-image-2", "high", true)]
    [InlineData("openrouter-gpt-image-2", "xhigh", false)]
    [InlineData("openrouter-gpt-image-2", "max", false)]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "xhigh", true)]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "max", true)]
    [InlineData("openrouter-gpt-image-2-6-flare", "xhigh", true)]
    [InlineData("openrouter-gpt-image-2-6-flare", "max", true)]
    public async Task ValidateAsync_WithGptImageQuality_EnforcesModelSupportedLevels(
        string modelId,
        string quality,
        bool isSupported)
    {
        TestContext context = CreateContext(modelId);
        Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("16:9"),
            [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("4K"),
            [GenerationParameterNames.Quality] = JsonSerializer.SerializeToElement(quality)
        };
        GenerationRequestMetadataDto metadata = CreateMetadata(parameters, modelId);

        Result<StreamingImageGenerationRequest> result = await context.Validator.ValidateAsync(
            metadata,
            Array.Empty<IGenerationAttachmentSource>(),
            context.ModelDefinition,
            CancellationToken.None);

        result.IsSuccess.Should().Be(isSupported);

        if (isSupported)
        {
            result.Value?.Parameters[GenerationParameterNames.Quality].GetString().Should().Be(quality);
        }
        else
        {
            result.ErrorCode.Should().Be(GenerationProtocolErrorCodes.InvalidParameters);
        }
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "low", true)]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "medium", true)]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "high", true)]
    [InlineData("openrouter-gpt-image-2-6-flare", "low", true)]
    [InlineData("openrouter-gpt-image-2-6-flare", "medium", true)]
    [InlineData("openrouter-gpt-image-2-6-flare", "high", true)]
    [InlineData("openrouter-gpt-image-2-6-sunburst", null, true)]
    [InlineData("openrouter-gpt-image-2-6-flare", null, true)]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "max", false)]
    [InlineData("openrouter-gpt-image-2-6-flare", "auto", false)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "medium", false)]
    [InlineData("openrouter-gpt-image-2-5-flare", "medium", false)]
    [InlineData("openrouter-gpt-image-2", "medium", false)]
    public async Task ValidateAsync_WithComplexity_EnforcesModelSupportedLevels(
        string modelId,
        string? complexity,
        bool isSupported)
    {
        TestContext context = CreateContext(modelId);
        Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("16:9"),
            [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("4K")
        };

        if (complexity is not null)
        {
            parameters[GenerationParameterNames.Complexity] = JsonSerializer.SerializeToElement(complexity);
        }

        Result<StreamingImageGenerationRequest> result = await context.Validator.ValidateAsync(
            CreateMetadata(parameters, modelId),
            Array.Empty<IGenerationAttachmentSource>(),
            context.ModelDefinition,
            CancellationToken.None);

        result.IsSuccess.Should().Be(isSupported);

        if (isSupported)
        {
            result.Value?.Parameters[GenerationParameterNames.Complexity].GetString().Should().Be(complexity ?? "medium");
        }
        else
        {
            result.ErrorCode.Should().Be(GenerationProtocolErrorCodes.InvalidParameters);
        }
    }

    private static Task<Result<StreamingImageGenerationRequest>> ValidateEditAsync(
        GenerationAttachmentMetadataDto[] attachments, byte[] image)
    {
        const string modelId = "gpt-image-2-6-flare";
        TestContext context = CreateContext(modelId);
        Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("auto"),
            [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("1K")
        };
        GenerationRequestMetadataDto metadata = CreateMetadata(parameters, modelId) with { Attachments = attachments };
        IGenerationAttachmentSource[] sources = attachments.Select(descriptor =>
        {
            Mock<IGenerationAttachmentSource> source = new();
            source.SetupGet(item => item.Metadata).Returns(descriptor);
            source.Setup(item => item.OpenReadAsync(It.IsAny<CancellationToken>()))
                .Returns(() => ValueTask.FromResult<Stream>(new MemoryStream(image, writable: false)));
            return source.Object;
        }).ToArray();

        return context.Validator.ValidateAsync(metadata, sources, context.ModelDefinition, CancellationToken.None);
    }

    private static TestContext CreateContext(string? modelId = null)
    {
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadCatalog().Models
            .Single(model => model.Id == (modelId ?? ApiModelMetadataTestCatalog.NanoBanana2ModelId));
        GenerationModelRules rules = new(
            new IGenerationModelRules[]
            {
                new MetadataGenerationModelRules()
            });
        List<IAttachedImageFormat> formats =
            GenerationImageFileFormats.All
                .Select(descriptor =>
                    (IAttachedImageFormat)new AttachedImageFormat(descriptor))
                .ToList();
        AttachedImageFormatRegistry registry = new(formats);
        MetadataImageModelDefinition modelDefinition = new(metadata);
        StreamingGenerationRequestValidator validator = new(
            registry,
            rules);

        return new TestContext(validator, modelDefinition);
    }

    private static Dictionary<string, JsonElement> CreateValidParameters()
    {
        return new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [GenerationParameterNames.AspectRatio] =
                JsonSerializer.SerializeToElement("16:9"),
            [GenerationParameterNames.Resolution] =
                JsonSerializer.SerializeToElement("2K"),
            [GenerationParameterNames.Temperature] =
                JsonSerializer.SerializeToElement(1.0),
            [GenerationParameterNames.ThinkingLevel] =
                JsonSerializer.SerializeToElement("minimal")
        };
    }

    private static GenerationRequestMetadataDto CreateMetadata(
        IReadOnlyDictionary<string, JsonElement> parameters,
        string? modelId = null)
    {
        return new GenerationRequestMetadataDto(
            LogicalGenerationId,
            1,
            modelId ?? ApiModelMetadataTestCatalog.NanoBanana2ModelId,
            "Create an image",
            parameters,
            Array.Empty<GenerationAttachmentMetadataDto>());
    }

    private sealed record TestContext(
        StreamingGenerationRequestValidator Validator,
        IImageModelDefinition ModelDefinition);
}
