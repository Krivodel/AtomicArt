using System.Text;
using System.Text.Json.Nodes;

using FluentAssertions;
using Xunit;

using AtomicArt.Api.ModelMetadata;
using AtomicArt.Contracts.Generation;
using AtomicArt.Infrastructure.Generation;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Api.Tests.ModelMetadata;

public sealed class JsonModelMetadataStartupLoaderTests
{
    [Theory]
    [InlineData("openrouter-gpt-image-2-6-sunburst", GenerationProviderModelIds.GptImage26Sunburst)]
    [InlineData("openrouter-gpt-image-2-6-flare", GenerationProviderModelIds.GptImage26Flare)]
    public void Load_WithRealMetadata_ConfiguresGptImage26(string modelId, string providerModelId)
    {
        GenerationModelCatalogDto catalog = ApiModelMetadataStartupTestCatalog.LoadCatalog();

        GenerationModelMetadataDto metadata = catalog.Models.Single(model => model.Id == modelId);

        metadata.Provider.Should().Be(GenerationProviderIds.OpenRouter);
        metadata.ProviderModelId.Should().Be(providerModelId);
        metadata.PanelId.Should().Be(GenerationPanelIds.NanoBanana);
        metadata.Resolutions.Should().Equal("1K", "2K", "4K");
        metadata.Attachments.MaxCount.Should().Be(16);
        GenerationModelParameterMetadataDto complexity = metadata.Parameters?.Single(parameter =>
            parameter.Name == GenerationParameterNames.Complexity)
            ?? throw new InvalidOperationException("Complexity metadata is missing.");
        complexity.DefaultValue?.GetString().Should().Be("medium");
        complexity.AllowedValues?.Select(value => value.GetString()).Should().Equal("low", "medium", "high");
    }

    [Fact]
    public void Load_WithParameterMapProfiles_MergesFieldsAndAddsParameters()
    {
        (JsonObject catalogJson, JsonObject modelJson) = CreateValidModelJson();
        modelJson.Remove("parameters");
        modelJson["profiles"] = new JsonArray("base", "extended");
        catalogJson["profiles"] = JsonNode.Parse(
            """
            {
              "base": {
                "parameters": {
                  "quality": { "type": "string", "defaultValue": "low", "allowedValues": ["low"] }
                }
              },
              "extended": {
                "parameters": {
                  "quality": { "allowedValues": ["low", "high"] },
                  "complexity": { "type": "string", "defaultValue": "medium", "allowedValues": ["medium"] }
                }
              }
            }
            """);
        string path = CreateTempFile(catalogJson.ToJsonString());

        try
        {
            GenerationModelCatalogDto catalog = Load(path);

            IReadOnlyList<GenerationModelParameterMetadataDto> parameters = catalog.Models.Single().Parameters
                ?? throw new InvalidOperationException("Parameter metadata is missing.");
            parameters.Select(parameter => parameter.Name).Should().Equal("quality", "complexity");
            parameters[0].Type.Should().Be("string");
            parameters[0].DefaultValue?.GetString().Should().Be("low");
            parameters[0].AllowedValues?.Select(value => value.GetString()).Should().Equal("low", "high");
            parameters[1].DefaultValue?.GetString().Should().Be("medium");
        }
        finally
        {
            DeleteFileDirectory(path);
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    public void Load_WithInvalidParameterMapEntry_ThrowsInvalidOperationException(string parameterJson)
    {
        (JsonObject catalogJson, JsonObject modelJson) = CreateValidModelJson();
        modelJson["parameters"] = new JsonObject
        {
            [GenerationParameterNames.Complexity] = JsonNode.Parse(parameterJson)
        };

        AssertLoadFails(catalogJson.ToJsonString(), "*invalid metadata*complexity*");
    }

    [Theory]
    [InlineData("openrouter-nano-banana-2-1", "Nano Banana 2.1", GenerationProviderModelIds.NanoBanana21, 65536, 32768, 2520)]
    [InlineData("openrouter-nano-banana-3", "Nano Banana 3", GenerationProviderModelIds.NanoBanana3, 131072, 65536, 3780)]
    public void Load_WithRealMetadata_ConfiguresOpenRouterNanoBananaImageModel(
        string modelId, string displayName, string providerModelId, int contextTokens, int outputTokens, int fourKImageTokens)
    {
        GenerationModelCatalogDto catalog = ApiModelMetadataStartupTestCatalog.LoadCatalog();

        GenerationModelMetadataDto metadata = catalog.Models.Single(model =>
            model.Id == modelId);

        metadata.DisplayName.Should().Be(displayName);
        metadata.Provider.Should().Be(GenerationProviderIds.OpenRouter);
        metadata.ProviderModelId.Should().Be(providerModelId);
        metadata.ContextWindowTokens.Should().Be(contextTokens);
        metadata.MaxOutputTokens.Should().Be(outputTokens);
        metadata.MaxPromptLength.Should().Be(contextTokens);
        metadata.Resolutions.Should().Equal("1K", "2K", "4K");
        metadata.Attachments.MaxCount.Should().Be(14);
        metadata.AspectRatios.Should().Equal(ApiModelMetadataTestCatalog.LoadNanoBanana2Metadata().AspectRatios);
        if (providerModelId == GenerationProviderModelIds.NanoBanana3)
        {
            metadata.Thinking?.Levels.Select(level => level.Value).Should().Equal("minimal", "medium", "high");
            metadata.Thinking?.Default.Should().Be("high");
            metadata.Parameters?.Select(parameter => parameter.Name).Should().BeEquivalentTo(
                GenerationParameterNames.AspectRatio, GenerationParameterNames.Resolution,
                GenerationParameterNames.ThinkingLevel, GenerationParameterNames.Background, GenerationParameterNames.ReferenceDetail);
        }
        else
        {
            metadata.Thinking.Should().BeNull();
        }
        metadata.SupportsTemperature.Should().BeFalse();
        metadata.Pricing.InputTokenUsdPerMillion.Should().Be(1.50m);
        metadata.Pricing.TextOutputTokenUsdPerMillion.Should().Be(7.50m);
        metadata.Pricing.ImageOutputTokenUsdPerMillion.Should().Be(30m);
        metadata.Pricing.CachedInputTokenPriceMultiplier.Should().Be(1m);
        metadata.Pricing.OutputImageTokensByResolution.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["1K"] = 1120,
            ["2K"] = 1680,
            ["4K"] = fourKImageTokens
        });
    }

    [Fact]
    public void Load_WithRealMetadata_HasThinkingForEverySupportedNanoBananaVariant()
    {
        GenerationModelCatalogDto catalog = ApiModelMetadataStartupTestCatalog.LoadCatalog();

        GenerationModelMetadataDto nanoBanana2 = catalog.Models.Single(model => model.Id == "nano-banana-2");
        GenerationModelMetadataDto nanoBanana2Lite = catalog.Models.Single(model => model.Id == "nano-banana-2-lite");
        GenerationModelMetadataDto nanoBananaPro = catalog.Models.Single(model => model.Id == "nano-banana-pro");
        GenerationModelMetadataDto openRouterNanoBanana2 = catalog.Models.Single(model =>
            model.Id == "openrouter-nano-banana-2");
        GenerationModelMetadataDto openRouterNanoBanana2Lite = catalog.Models.Single(model =>
            model.Id == "openrouter-nano-banana-2-lite");
        GenerationModelMetadataDto openRouterNanoBananaPro = catalog.Models.Single(model =>
            model.Id == "openrouter-nano-banana-pro");
        GenerationModelThinkingMetadataDto expectedThinking = new(
            [
                new("minimal", GenerationLocalizationKeys.ThinkingLow),
                new("high", GenerationLocalizationKeys.ThinkingHigh)
            ],
            "minimal");

        nanoBanana2.Thinking.Should().BeEquivalentTo(expectedThinking);
        nanoBanana2Lite.Thinking.Should().BeEquivalentTo(expectedThinking);
        nanoBananaPro.Thinking.Should().BeNull();
        openRouterNanoBanana2.Thinking.Should().BeEquivalentTo(expectedThinking);
        openRouterNanoBanana2Lite.Thinking.Should().BeEquivalentTo(expectedThinking);
        openRouterNanoBananaPro.Thinking.Should().BeNull();
    }

    [Fact]
    public void Load_WithValidJson_ReturnsCatalogSnapshot()
    {
        string path = CreateTempFile(GenerationModelCatalogJsonTestFactory.CreateJson());

        try
        {
            GenerationModelCatalogDto catalog = Load(path);

            catalog.Models.Should().ContainSingle();
            GenerationModelMetadataDto metadata = catalog.Models.Single();
            GenerationModelCatalogTestSnapshot snapshot =
                GenerationModelCatalogJsonTestFactory.CreateSnapshot(metadata);
            snapshot.Should().Be(GenerationModelCatalogJsonTestFactory.ExpectedModelSnapshot);
            metadata.AspectRatios.Select(option => option.Value)
                .Should().Equal(GenerationAspectRatios.Auto, "1:1");
            metadata.Attachments.SupportedContentTypes.Should().Equal(GenerationImageContentTypes.Png);
        }
        finally
        {
            DeleteFileDirectory(path);
        }
    }

    [Fact]
    public void Load_WithProfile_AppliesProfileAndModelOverride()
    {
        (JsonObject catalogJson, JsonObject modelJson) = CreateValidModelJson();
        JsonObject profileJson = new();
        profileJson["temperature"] = modelJson["temperature"]?.DeepClone();
        modelJson.Remove("temperature");
        modelJson["provider"] = "model-provider";
        modelJson["profiles"] = new JsonArray("shared");
        catalogJson["profiles"] = new JsonObject
        {
            ["shared"] = profileJson
        };
        string path = CreateTempFile(catalogJson.ToJsonString());

        try
        {
            GenerationModelCatalogDto catalog = Load(path);

            GenerationModelMetadataDto metadata = catalog.Models.Should().ContainSingle().Subject;
            metadata.Provider.Should().Be("model-provider");
            metadata.Temperature.Should().Be(
                new GenerationModelTemperatureMetadataDto(0.1d, 2d, 1d, 0.1d));
        }
        finally
        {
            DeleteFileDirectory(path);
        }
    }

    [Fact]
    public void Load_WithUnknownProfile_ThrowsInvalidOperationException()
    {
        (JsonObject catalogJson, JsonObject modelJson) = CreateValidModelJson();
        modelJson["profiles"] = new JsonArray("missing");
        catalogJson["profiles"] = new JsonObject();

        AssertLoadFails(catalogJson.ToJsonString(), "*unknown profile*");
    }

    [Fact]
    public void Load_WithMissingFile_ThrowsInvalidOperationException()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "AtomicArt.Api.Tests",
            $"missing-{GenerationModelCatalogDefaults.FileName}");

        Action action = () => JsonModelMetadataStartupLoader.Load(path, new ThrowingGenerationModelCatalogJsonSource());

        action.Should().Throw<InvalidOperationException>()
            .WithMessage("*not found*");
    }

    [Fact]
    public void Load_WithEmptyJson_ThrowsInvalidOperationException()
    {
        AssertLoadFails(string.Empty, "*empty*");
    }

    [Fact]
    public void Load_WithInvalidJson_ThrowsInvalidOperationException()
    {
        AssertLoadFails("{", "*malformed JSON*");
    }

    [Fact]
    public void Load_WithEmptyCatalog_ThrowsInvalidOperationException()
    {
        const string Json =
            """
            {
              "models": []
            }
            """;

        AssertLoadFails(Json, "*empty catalog*");
    }

    [Fact]
    public void Load_WithDuplicateModelIds_ThrowsInvalidOperationException()
    {
        AssertLoadFails(CreateJsonWithDuplicateModelId(), "*duplicate model identifier*");
    }

    [Theory]
    [InlineData("aspectRatios")]
    [InlineData("pricing")]
    public void Load_WithMissingRequiredProperty_ThrowsInvalidOperationException(
        string propertyName)
    {
        AssertLoadFails(
            CreateJsonWithoutModelProperty(propertyName),
            $"*{propertyName}*");
    }

    [Fact]
    public void Load_WithEmptyResolutions_ThrowsInvalidOperationException()
    {
        const string PropertyName = "resolutions";

        AssertLoadFails(
            CreateJsonWithEmptyModelArray(PropertyName),
            $"*{PropertyName}*");
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("panelId")]
    public void Load_WithMissingNamedProperty_ThrowsInvalidOperationExceptionWithModelName(
        string propertyName)
    {
        FluentAssertions.Specialized.ExceptionAssertions<InvalidOperationException> assertions =
            AssertLoadFails(
                CreateJsonWithoutModelProperty(propertyName),
                $"*Test Model*test-model*{propertyName}*");

        assertions.And.Message.Should().NotContain("index");
    }

    private static string CreateJsonWithoutModelProperty(string propertyName)
    {
        (JsonObject catalog, JsonObject model) = CreateValidModelJson();
        model.Remove(propertyName);

        return catalog.ToJsonString();
    }

    private static string CreateJsonWithEmptyModelArray(string propertyName)
    {
        (JsonObject catalog, JsonObject model) = CreateValidModelJson();
        model[propertyName] = new JsonArray();

        return catalog.ToJsonString();
    }

    private static string CreateJsonWithDuplicateModelId()
    {
        const string DuplicateModelId = "duplicate";
        (JsonObject catalog, JsonObject firstModel) = CreateValidModelJson();
        JsonObject secondModel = firstModel.DeepClone().AsObject();
        JsonArray models = GetModels(catalog);

        firstModel["id"] = DuplicateModelId;
        firstModel["displayName"] = "Duplicate";
        firstModel["providerModelId"] = "provider-duplicate";

        secondModel["id"] = DuplicateModelId;
        secondModel["displayName"] = "Duplicate 2";
        secondModel["providerModelId"] = "provider-duplicate-2";

        models.Add(secondModel);

        return catalog.ToJsonString();
    }

    private static (JsonObject Catalog, JsonObject Model) CreateValidModelJson()
    {
        if (JsonNode.Parse(GenerationModelCatalogJsonTestFactory.CreateJson())
            is not JsonObject parsedCatalog)
        {
            throw new InvalidOperationException("Valid model catalog test JSON is not an object.");
        }

        JsonArray models = GetModels(parsedCatalog);
        JsonObject model = models[0] as JsonObject
            ?? throw new InvalidOperationException("Valid model catalog test JSON has no model object.");

        return (parsedCatalog, model);
    }

    private static JsonArray GetModels(JsonObject catalog)
    {
        return catalog["models"] as JsonArray
            ?? throw new InvalidOperationException("Valid model catalog test JSON has no models array.");
    }

    private static string CreateTempFile(string content)
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "AtomicArt.Api.Tests",
            nameof(JsonModelMetadataStartupLoaderTests),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directoryPath);
        string path = Path.Combine(directoryPath, GenerationModelCatalogDefaults.FileName);
        File.WriteAllText(path, content, Encoding.UTF8);

        return path;
    }

    private static GenerationModelCatalogDto Load(string path)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);

        return JsonModelMetadataStartupLoader.Load(
            path,
            new FixedGenerationModelCatalogJsonSource(json));
    }

    private static FluentAssertions.Specialized.ExceptionAssertions<InvalidOperationException>
        AssertLoadFails(string content, string messageWildcard)
    {
        string path = CreateTempFile(content);

        try
        {
            Action action = () => Load(path);

            return action.Should().Throw<InvalidOperationException>()
                .WithMessage(messageWildcard);
        }
        finally
        {
            DeleteFileDirectory(path);
        }
    }

    private static void DeleteFileDirectory(string path)
    {
        string? directoryPath = Path.GetDirectoryName(path);

        if (directoryPath is not null && Directory.Exists(directoryPath))
        {
            Directory.Delete(directoryPath, true);
        }
    }

    private sealed class ThrowingGenerationModelCatalogJsonSource : IGenerationModelCatalogJsonSource
    {
        public string Read(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            throw new InvalidOperationException(
                $"Generation model metadata file '{path}' was not found.");
        }
    }
}
