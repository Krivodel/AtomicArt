using System.Text.Json;

using FluentAssertions;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Desktop.Tests.Services;

public sealed class ImageModelOptionCatalogTests
{
    [Fact]
    public void GetModels_WithDefaultSettings_ReturnsLocalCodexWithoutRemoteCatalog()
    {
        LocalCodexSettings settings = new();
        ImageModelOptionCatalog catalog = new(settings);

        IReadOnlyList<ImageModelOption> models = catalog.GetModels();

        catalog.IsLoaded.Should().BeFalse();
        models.Should().ContainSingle().Which.Should().BeSameAs(LocalCodexImageModel.Option);
    }

    [Fact]
    public void Initialize_WithRemoteModelUsingLocalCodexId_DoesNotRegisterLocalModel()
    {
        LocalCodexSettings settings = new();
        settings.ApplySerializedValue(JsonSerializer.Serialize(LocalCodexOptions.Default with { Enabled = false }));
        ImageModelOptionCatalog catalog = new(settings);

        catalog.Initialize(CreateCatalog(modelId: LocalCodexImageModel.Id));

        catalog.GetModels().Should().BeEmpty();
    }

    [Theory]
    [InlineData("openrouter-nano-banana-2-1")]
    [InlineData("openrouter-nano-banana-3")]
    public void Initialize_WithRealMetadata_MakesNanoBananaImageModelSelectableAndVisibilityConfigurable(string modelId)
    {
        ImageModelOptionCatalog catalog = new();
        GenerationModelCatalogDto dto = ApiModelMetadataTestCatalog.LoadCatalog();
        GenerationModelMetadataDto metadata = dto.Models.Single(model => model.Id == modelId);
        GenerationModelVisibilityService visibilityService = new();

        catalog.Initialize(dto);

        ImageModelOption option = catalog.GetModels().Single(model => model.Id == metadata.Id);
        option.ProviderModelId.Should().Be(metadata.ProviderModelId);
        option.Resolutions.Should().Equal(metadata.Resolutions);
        option.Thinking.Should().BeEquivalentTo(metadata.Thinking);
        option.SupportsTemperature.Should().BeFalse();
        GenerationModelVisibilitySettingDefinition.SupportedModelIds.Should().Contain(metadata.Id);
        visibilityService.IsVisible(metadata.Id).Should().BeTrue();

        visibilityService.SetVisibleModelIds(Array.Empty<string>());

        visibilityService.IsVisible(metadata.Id).Should().BeFalse();

        visibilityService.ApplySerializedValue(JsonSerializer.Serialize(new[] { metadata.Id }));

        visibilityService.IsVisible(metadata.Id).Should().BeTrue();
        visibilityService.GetVisibleModelIds().Should().ContainSingle().Which.Should().Be(metadata.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("test\u0001model")]
    public void Initialize_WithInvalidModelId_ThrowsInvalidOperationException(string? modelId)
    {
        ImageModelOptionCatalog catalog = new();
        GenerationModelCatalogDto dto = CreateCatalog(modelId: modelId);

        Action act = () => catalog.Initialize(dto);

        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Test\u0001Model")]
    public void Initialize_WithInvalidDisplayName_ThrowsInvalidOperationException(string? displayName)
    {
        ImageModelOptionCatalog catalog = new();
        GenerationModelCatalogDto dto = CreateCatalog(displayName: displayName);

        Action act = () => catalog.Initialize(dto);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Initialize_WithPricingMetadata_PreservesPricingMetadata()
    {
        ImageModelOptionCatalog catalog = new();
        GenerationModelCatalogDto dto = CreateCatalog();

        catalog.Initialize(dto);

        ImageModelOption option = catalog.GetModels().Single();
        option.Provider.Should().Be("google");
        option.ProviderModelId.Should().Be("provider-test-model");
        option.PanelId.Should().Be(GenerationPanelIds.NanoBanana);
        option.ContextWindowTokens.Should().Be(1000);
        option.MaxOutputTokens.Should().Be(500);
        option.Temperature.Should().Be(new GenerationModelTemperatureMetadataDto(0.1d, 2d, 1d, 0.1d));
        option.Pricing.CurrencyCode.Should().Be("USD");
        option.Pricing.OutputImageTokensByResolution["1k"].Should().Be(1120);
    }

    [Fact]
    public void Initialize_WithParameterMetadata_PreservesSnapshotAfterSourceIsDisposed()
    {
        ImageModelOptionCatalog catalog = new();
        GenerationModelCatalogDto dto = CreateCatalog();
        Dictionary<string, string> labels = new(StringComparer.Ordinal)
        {
            ["xhigh"] = "Test.Model.Quality.Extra"
        };
        using (JsonDocument document = JsonDocument.Parse(
            """{"default":"auto","values":["auto","xhigh","max"]}"""))
        {
            GenerationModelParameterMetadataDto parameter = new(
                GenerationParameterNames.Quality,
                "string",
                false,
                document.RootElement.GetProperty("default"),
                AllowedValues: document.RootElement.GetProperty("values").EnumerateArray().ToArray(),
                Presentation: new GenerationParameterPresentationDto("Test.Model.Quality", labels));
            GenerationModelMetadataDto model = dto.Models.Single() with
            {
                Parameters = new GenerationModelParameterMetadataDto[] { parameter }
            };

            catalog.Initialize(dto with { Models = new GenerationModelMetadataDto[] { model } });
        }

        labels.Clear();
        ImageModelOption option = catalog.GetModels().Single();
        GenerationModelParameterMetadataDto snapshot = option.Parameters?.Single()
            ?? throw new InvalidOperationException("Parameter metadata should be preserved.");
        snapshot.DefaultValue?.GetString().Should().Be("auto");
        snapshot.AllowedValues?.Select(value => value.GetString()).Should().Equal("auto", "xhigh", "max");
        (snapshot.Presentation?.ValueLocalizationKeys?["xhigh"]).Should().Be("Test.Model.Quality.Extra");
    }

    [Fact]
    public void CatalogChanged_IsRaisedWhenCatalogIsClearedAndInitialized()
    {
        ImageModelOptionCatalog catalog = new();
        int changeCount = 0;
        catalog.CatalogChanged += (_, _) => changeCount++;

        catalog.Initialize(CreateCatalog());
        catalog.Clear();

        changeCount.Should().Be(2);
        catalog.IsLoaded.Should().BeFalse();
        catalog.GetModels().Should().BeEmpty();
    }

    private static GenerationModelCatalogDto CreateCatalog(
        string? modelId = "test-model",
        string? displayName = "Test Model")
    {
        string[] aspectRatios = [GenerationAspectRatios.Auto];

        return GenerationModelCatalogJsonTestFactory.CreateCatalog(
            modelId,
            displayName,
            aspectRatios);
    }
}
