using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Application.Features.Generation.Interfaces;
using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;
using AtomicArt.Infrastructure.Generation;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Infrastructure.Tests.Generation;

public sealed class GptImageSizeTests
{
    [Theory]
    [InlineData("gpt-image-2-6-flare")]
    [InlineData("gpt-image-2-6-sunburst")]
    public void Resolve_WithDirectModel_ProducesValidDimensionsForEveryPreset(string modelId)
    {
        GenerationModelMetadataDto model = ApiModelMetadataTestCatalog.LoadCatalog().Models.Single(item => item.Id == modelId);
        StreamingGenerationProviderContext context = GenerationProviderContextTestFactory.Create(modelId);

        foreach (string resolution in model.Resolutions)
        {
            foreach (GenerationModelOptionMetadataDto ratio in model.AspectRatios)
            {
                StreamingImageGenerationRequest request = context.Request with { AspectRatio = ratio.Value, Resolution = resolution };

                string size = GptImageSize.Resolve(context with { Request = request });

                string[] edges = size.Split('x');
                int width = int.Parse(edges[0], System.Globalization.CultureInfo.InvariantCulture);
                int height = int.Parse(edges[1], System.Globalization.CultureInfo.InvariantCulture);
                (width % 16).Should().Be(0);
                (height % 16).Should().Be(0);
                Math.Max(width, height).Should().BeLessThanOrEqualTo(3840);
                (width * height).Should().BeInRange(655360, 8294400);
                Math.Max(width, height).Should().BeLessThanOrEqualTo(3 * Math.Min(width, height));
            }
        }
    }

    [Theory]
    [InlineData(12000, 300, "3840x1280")]
    [InlineData(500, 14000, "1280x3840")]
    [InlineData(1000, 1000, "2880x2880")]
    public void Resolve_WithAutoAspectRatio_FollowsFirstReferenceWithinLimits(int width, int height, string expected)
    {
        Mock<IGenerationAttachmentSource> source = new();
        source.SetupGet(item => item.Metadata).Returns(
            new GenerationAttachmentMetadataDto(0, "source.png", GenerationImageContentTypes.Png, 256, width, height));
        StreamingGenerationProviderContext context = GenerationProviderContextTestFactory.Create(
            "gpt-image-2-6-flare", "4K", attachments: [source.Object]);

        GptImageSize.Resolve(context).Should().Be(expected);
    }
}
