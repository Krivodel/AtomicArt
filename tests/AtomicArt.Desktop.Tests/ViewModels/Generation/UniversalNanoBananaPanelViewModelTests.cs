using System.Text.Json;

using CommunityToolkit.Mvvm.Messaging;
using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.Editing;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Generation.State;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.State;
using AtomicArt.Desktop.Tests.Services;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.Tests.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Desktop.Views.Generation;
using AtomicArt.Infrastructure.Generation;
using AtomicArt.Tests.Common;
using AtomicArt.Tests.Common.Generation;
using static AtomicArt.Desktop.Tests.ViewModels.Generation.UniversalNanoBananaPanelViewModelTestHelper;

namespace AtomicArt.Desktop.Tests.ViewModels.Generation;

public sealed class UniversalNanoBananaPanelViewModelTests
{
    private const int PromptDelayedSaveSettleMilliseconds = 500;
    private static readonly byte[] PngBytes = [.. GenerationImageFileSignatures.Png, 0x00];

    [Theory]
    [InlineData("gpt-image-2-6-flare")]
    [InlineData("gpt-image-2-6-sunburst")]
    public async Task GenerateCommand_WithCodexApiImageSource_PreservesChatModelAndSnapshotsOpenAIOptions(string imageModelId)
    {
        ImageModelOptionCatalog catalog = LocalCodexTestFactory.CreateCatalog();
        RecordingSecretStore secrets = new(TestGenerationCredentials.ProviderCredential);
        CapturingGenerationRunDispatcher dispatcher = new();
        RecordingGenerationPanelStateService state = new();
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(
            imageModelOptionCatalog: catalog, dispatcher: dispatcher, secretStore: secrets, generationPanelStateService: state);
        panel.SelectedModelChoice = panel.ModelChoices.Single(choice => choice.ApiImageModel?.Id == imageModelId);
        panel.SelectedResolution = "2K";
        panel.SelectedQuality = "Xhigh";
        panel.SelectedComplexity = "Low";
        panel.Prompt = "A boat";

        await panel.GenerateCommand.ExecuteAsync(null);

        panel.ErrorMessage.Should().BeNull();
        secrets.LastKey.Should().Be(OpenAIApiKeySettingDefinition.SecretNameValue);
        GenerationRunRequest run = dispatcher.CapturedRequests.Should().ContainSingle().Which;
        run.Request.ModelId.Should().Be(LocalCodexImageModel.Id);
        run.CodexTurnOptions?.ApiImageModel?.Id.Should().Be(imageModelId);
        run.Request.Quality.Should().Be("xhigh");
        run.Request.Complexity.Should().Be("low");
        run.Request.AdditionalParameters?.Keys.Should().Equal(GenerationParameterNames.Background);
        GenerationRequestSettings snapshot = run.StartSnapshot.RequestSettings ?? throw new InvalidOperationException();
        snapshot.GetString(LocalCodexTurnOptions.ImageSourceParameter).Should().Be(imageModelId);
        run.Request.Resolution.Should().Be("2K");
        state.SavedStates.Last().CodexImageModelId.Should().Be(imageModelId);

        panel.SelectedModel = GetModel(panel, LocalCodexImageModel.Id);

        panel.IsCodexApi.Should().BeFalse();
        panel.SupportsQuality.Should().BeFalse();
        panel.AdditionalOptions.Should().BeEmpty();
        panel.SelectedResolution.Should().Be(LocalCodexImageModel.Automatic);
    }

    [Theory]
    [InlineData("gpt-image-2-6-sunburst", "Codex API: Sunburst")]
    [InlineData("gpt-image-2-6-flare", "Codex API: Flare")]
    public void ModelChoices_WithOneDirectModel_KeepsFullCodexApiNameAndSeparateDirectChoice(string imageModelId, string label)
    {
        ImageModelOptionCatalog catalog = new(new LocalCodexSettings());
        GenerationModelCatalogDto models = ApiModelMetadataTestCatalog.LoadCatalog();
        catalog.Initialize(new GenerationModelCatalogDto(models.Models.Where(model => model.Id == imageModelId).ToArray()));

        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(imageModelOptionCatalog: catalog);

        panel.ModelChoices.Select(choice => choice.Label.DisplayName).Should()
            .Equal(panel.AvailableModels.First().DisplayName, "Codex", label);
        panel.ModelChoices[0].Model.Id.Should().Be(imageModelId);
        panel.ModelChoices[0].ApiImageModel.Should().BeNull();
        panel.ModelChoices[2].Model.Id.Should().Be(LocalCodexImageModel.Id);
        panel.ModelChoices[2].ApiImageModel?.Id.Should().Be(imageModelId);
    }

    [Fact]
    public void ModelChoices_WhenVisibleModelsChange_PreservesSelectedApiOrReturnsToBuiltInCodex()
    {
        GenerationModelVisibilityService visibility = new();
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(
            imageModelOptionCatalog: LocalCodexTestFactory.CreateCatalog(), visibility: visibility);
        panel.SelectedModelChoice = panel.ModelChoices.Single(choice => choice.ApiImageModel?.Id == "gpt-image-2-6-flare");
        panel.SelectedResolution = "4K";

        visibility.SetVisibleModelIds(["gpt-image-2-6-flare"]);

        panel.ModelChoices.TakeLast(2).Select(choice => choice.Label.DisplayName).Should().Equal("Codex", "Codex API: Flare");
        panel.SelectedModelChoice.Should().BeSameAs(panel.ModelChoices.Last());
        panel.SelectedResolution.Should().Be("4K");

        visibility.SetVisibleModelIds(["gpt-image-2-6-sunburst"]);

        panel.ModelId.Should().Be(LocalCodexImageModel.Id);
        panel.IsCodexApi.Should().BeFalse();
        panel.SelectedModelChoice?.Label.DisplayName.Should().Be("Codex");
        panel.SelectedResolution.Should().Be(LocalCodexImageModel.Automatic);
    }

    [Fact]
    public async Task PrepareStateRestoreAsync_WithDefaultLocalCodexAndRemoteCatalogOffline_AllowsGeneration()
    {
        LocalCodexSettings settings = new();
        ImageModelOptionCatalog catalog = new(settings);
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: new ThrowingGenerationModelCatalogApiClient(),
            imageModelOptionCatalog: catalog,
            localCodexSettings: settings);
        viewModel.Prompt = "A blue circle";

        await viewModel.PrepareStateRestoreAsync(CancellationToken.None);

        catalog.IsLoaded.Should().BeFalse();
        viewModel.IsLocalCodexSelected.Should().BeTrue();
        viewModel.ModelChoices.Should().ContainSingle().Which.Label.DisplayName.Should().Be("Codex");
        viewModel.GenerateCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task GenerateCommand_WithCodexOptions_SnapshotsOptionsAndOriginalPromptForEachRun()
    {
        LocalCodexSettings settings = new();
        ImageModelOptionCatalog catalog = new(settings);
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            imageModelOptionCatalog: catalog, dispatcher: dispatcher, localCodexSettings: settings);
        LocalCodexTextModel model = new("gpt-6.2-astra", "GPT-6.2 Astra", new[] { "medium", "high" }, "medium");
        viewModel.SelectedCodexTextModel = model;
        viewModel.SelectedCodexReasoningEffort = viewModel.CodexReasoningEfforts.Single(effort => effort.Value == "high");
        viewModel.SelectedAspectRatio = "21:9";
        viewModel.Prompt = "A blue circle";
        viewModel.GenerationCount = 2;

        await viewModel.GenerateCommand.ExecuteAsync(null);

        dispatcher.CapturedRequests.Should().HaveCount(2).And.AllSatisfy(request =>
        {
            request.CodexTurnOptions.Should().Be(new LocalCodexTurnOptions(model.Id, model.DisplayName, "high"));
            request.StartSnapshot.ModelDisplayName.Should().Be("Codex, GPT-6.2 Astra");
            request.StartSnapshot.Prompt.Should().Be("A blue circle");
            GenerationRequestSettings snapshot = request.StartSnapshot.RequestSettings
                ?? throw new InvalidOperationException("The start event must include request settings.");
            snapshot.CodexTextModelId.Should().Be(model.Id);
            snapshot.GetString(GenerationParameterNames.AspectRatio).Should().Be("21:9");
            snapshot.GetString(GenerationParameterNames.ThinkingLevel).Should().Be("high");
            snapshot.Parameters.Should().NotContainKey(LocalCodexTurnOptions.ImageSourceParameter);
            request.Request.AspectRatio.Should().Be("21:9");
            request.Request.ThinkingLevel.Should().BeNull();
        });
    }

    [Fact]
    public async Task GenerateCommand_WithoutTextModel_UsesConfiguredModelWithImageGen()
    {
        LocalCodexSettings settings = new();
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(
            imageModelOptionCatalog: new ImageModelOptionCatalog(settings), dispatcher: dispatcher, localCodexSettings: settings);
        panel.Prompt = "A boat";

        await panel.GenerateCommand.ExecuteAsync(null);

        dispatcher.CapturedRequests.Should().ContainSingle().Which.CodexTurnOptions.Should()
            .Be(new LocalCodexTurnOptions(null, null, null));
    }

    [Theory]
    [InlineData(null, LocalCodexImageModel.Id)]
    [InlineData("gpt-image-2-6-sunburst", "gpt-image-2-6-sunburst")]
    [InlineData("openrouter-gpt-image-2-6-flare", LocalCodexImageModel.Id)]
    public async Task RestoreStateAsync_WithCodexImageSource_RestoresOnlyAvailableOpenAIModels(string? saved, string expected)
    {
        RecordingGenerationPanelStateService stateService = new()
        {
            StateToLoad = new GenerationPanelState
            {
                PanelId = GenerationPanelIds.NanoBanana,
                SelectedModelId = LocalCodexImageModel.Id,
                CodexImageModelId = saved,
                Resolution = "2K"
            }
        };
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(
            imageModelOptionCatalog: LocalCodexTestFactory.CreateCatalog(), generationPanelStateService: stateService);

        await panel.RestoreStateAsync(CancellationToken.None);

        panel.ModelId.Should().Be(LocalCodexImageModel.Id);
        (panel.SelectedModelChoice?.ApiImageModel?.Id ?? panel.ModelId).Should().Be(expected);
        panel.SelectedResolution.Should().Be(expected == LocalCodexImageModel.Id ? LocalCodexImageModel.Automatic : "2K");
    }

    [Fact]
    public void LocalCodexSettings_WhenOnlySystemPromptChanges_PreservesModelAndReasoningSelection()
    {
        LocalCodexSettings settings = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            imageModelOptionCatalog: new ImageModelOptionCatalog(settings), localCodexSettings: settings);
        LocalCodexTextModel model = new("gpt-6.2-astra", "GPT-6.2 Astra", new[] { "medium", "high" }, "medium");
        LocalCodexTextModel[] models = [model];
        viewModel.CodexTextModels = models;
        viewModel.SelectedCodexTextModel = model;
        GenerationOptionViewModel effort = viewModel.CodexReasoningEfforts.Single(option => option.Value == "high");
        viewModel.SelectedCodexReasoningEffort = effort;

        settings.ApplySerializedValue(JsonSerializer.Serialize(settings.Current with { SystemPrompt = "Use the supplied style." }));

        viewModel.CodexTextModels.Should().BeSameAs(models);
        viewModel.SelectedCodexTextModel.Should().BeSameAs(model);
        viewModel.SelectedCodexReasoningEffort.Should().BeSameAs(effort);
    }

    [Fact]
    public void SelectedCodexTextModel_WithNoEffortOverride_PrefersVeryHighOnEachModel()
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        LocalCodexTextModel first = new("sol", "Sol", new[] { "low", "xhigh" }, "low");
        LocalCodexTextModel second = new("astra", "Astra", new[] { "high", "xhigh", "max" }, "high");

        viewModel.SelectedCodexTextModel = first;
        (viewModel.SelectedCodexReasoningEffort?.Value).Should().Be("xhigh");
        viewModel.SelectedCodexTextModel = second;

        (viewModel.SelectedCodexReasoningEffort?.Value).Should().Be("xhigh");
    }

    [Theory]
    [InlineData(null, "Codex, GPT-6.2 Astra", null, "high", null)]
    [InlineData("gpt-6.2-astra", "Codex, Old name", "medium", "medium", "gpt-image-2-6-flare")]
    [InlineData("gpt-6.2-astra", "Codex, GPT-6.2 Astra", "retired-effort", "xhigh", null)]
    public async Task ReuseGenerationCommand_WithSavedCodexGeneration_RestoresModelAndEffort(
        string? savedModelId, string modelDisplayName, string? savedEffort, string expectedEffort, string? savedSource)
    {
        LocalCodexSettings settings = new();
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(
            imageModelOptionCatalog: LocalCodexTestFactory.CreateCatalog(), localCodexSettings: settings);
        LocalCodexTextModel first = new("gpt-6.2-sol", "GPT-6.2 Sol", new[] { "high", "xhigh" }, "high");
        LocalCodexTextModel second = new("gpt-6.2-astra", "GPT-6.2 Astra", new[] { "medium", "high", "xhigh" }, "medium");
        panel.CodexTextModels = new[] { first, second };
        panel.SelectedCodexTextModel = first;
        panel.SelectedCodexReasoningEffort = panel.CodexReasoningEfforts.Single(effort => effort.Value == "high");
        using GalleryViewModel gallery = GalleryViewModelTestFactory.CreateViewModel();
        gallery.ConfigureGenerationPresetTarget(panel);
        GenerationRequestSettings? requestSettings = savedModelId is null || savedEffort is null
            ? null
            : GenerationRequestSettingsTestFactory.Create(
                (GenerationParameterNames.ThinkingLevel, savedEffort),
                (LocalCodexTurnOptions.ImageSourceParameter, savedSource ?? LocalCodexImageModel.Id))
                with { CodexTextModelId = savedModelId };
        GalleryItemState state = new()
        {
            Id = Guid.Parse("77777777-7777-7777-7777-777777777777"),
            ModelId = LocalCodexImageModel.Id,
            ModelDisplayName = modelDisplayName,
            Prompt = "A blue circle",
            AspectRatio = LocalCodexImageModel.Automatic,
            Resolution = "1697x927",
            CreatedAtUtc = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc),
            Status = GenerationItemStatus.Generated,
            ImagePath = "result.png",
            RequestSettings = requestSettings
        };
        GalleryItemState restored = JsonSerializer.Deserialize<GalleryItemState>(JsonSerializer.Serialize(state))
            ?? throw new InvalidOperationException("Gallery item must deserialize.");
        await gallery.RestoreStateAsync(new[] { restored }, CancellationToken.None);
        GenerationItemViewModel item = gallery.Items.Single();

        await gallery.ReuseGenerationCommand.ExecuteAsync(item);

        panel.SelectedCodexTextModel.Should().Be(savedModelId is null ? first : second);
        (panel.SelectedCodexReasoningEffort?.Value).Should().Be(expectedEffort);
        panel.ModelId.Should().Be(LocalCodexImageModel.Id);
        panel.SelectedModelChoice?.ApiImageModel?.Id.Should().Be(savedSource);
    }

    [Fact]
    public async Task GenerateCommand_WhenRequestBegins_PublishesStartedEvent()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(lifecycleEventHub: lifecycleEventHub);
        viewModel.Prompt = "Prompt";
        viewModel.GenerationCount = 2;

        await viewModel.GenerateCommand.ExecuteAsync(null);
        await AsyncTestWaiter.WaitForConditionAsync(
            () => lifecycleEventHub.PublishedEvents.Count(
                lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Started) == 2,
            CancellationToken.None);

        IReadOnlyList<GenerationStartSnapshot> starts = lifecycleEventHub.PublishedEvents
            .Where(lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Started)
            .Select(lifecycleEvent => lifecycleEvent.Start
                ?? throw new InvalidOperationException("Start snapshot is required."))
            .ToList();

        starts.Should().HaveCount(2);
        starts.Should().AllSatisfy(start =>
        {
            start.Prompt.Should().Be("Prompt");
            start.AspectRatio.Should().Be(GenerationAspectRatios.Auto);
            start.GenerationCount.Should().Be(1);
            GenerationRequestSettings settings = start.RequestSettings
                ?? throw new InvalidOperationException("The start event must include request settings.");
            settings.GetNumber(GenerationParameterNames.Temperature).Should().Be(viewModel.Temperature);
            settings.GetString(GenerationParameterNames.ThinkingLevel)
                .Should().Be(viewModel.SelectedThinkingLevel?.Value);
            start.AttachedImagesCount.Should().Be(0);
            start.ModelId.Should().Be(ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        });
    }

    [Theory]
    [InlineData("medium", "high", "Medium", "High")]
    [InlineData("removed", "removed", "Max", "Medium")]
    public async Task TryApplyPresetAsync_WithSavedGptSettings_UsesCompatibleRequestOptions(
        string savedQuality,
        string savedComplexity,
        string expectedQuality,
        string expectedComplexity)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, "openrouter-gpt-image-2-6-sunburst");
        GenerationRequestSettings settings = GenerationRequestSettingsTestFactory.Create(
            (GenerationParameterNames.AspectRatio, GenerationAspectRatios.Auto),
            (GenerationParameterNames.Resolution, model.Resolutions.First()),
            (GenerationParameterNames.Quality, savedQuality),
            (GenerationParameterNames.Complexity, savedComplexity));
        viewModel.SelectedModel = model;
        viewModel.GenerationCount = model.GenerationCounts.Last();
        GenerationPanelPreset preset = new(
            model.Id,
            "Prompt from history",
            "16:9",
            model.Resolutions.Last(),
            settings);

        await viewModel.TryApplyPresetAsync(preset, CancellationToken.None);

        viewModel.SelectedModel.Should().BeSameAs(model);
        viewModel.SelectedAspectRatio.Should().Be(GenerationAspectRatios.Auto);
        viewModel.SelectedResolution.Should().Be(model.Resolutions.First());
        viewModel.GenerationCount.Should().Be(model.GenerationCounts.Last());
        viewModel.SelectedQualityOption?.Value.Should().Be(expectedQuality);
        viewModel.SelectedComplexityOption?.Value.Should().Be(expectedComplexity);
        viewModel.Prompt.Should().Be(preset.Prompt);
    }

    [Fact]
    public async Task TryApplyPresetAsync_WithSavedTemperatureAndThinking_RestoresBothOptions()
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        GenerationModelThinkingMetadataDto thinking = model.Thinking
            ?? throw new InvalidOperationException("The test requires thinking options.");
        string alternateLevel = thinking.Levels.Single(level => level.Value != thinking.Default).Value;
        GenerationRequestSettings settings = GenerationRequestSettingsTestFactory.Create(
            (GenerationParameterNames.AspectRatio, model.AspectRatios.First()),
            (GenerationParameterNames.Resolution, model.Resolutions.First()),
            (GenerationParameterNames.Temperature, model.Temperature.Minimum),
            (GenerationParameterNames.ThinkingLevel, alternateLevel));
        GenerationPanelPreset preset = new(model.Id, "Prompt", "1:1", "2K", settings);

        await viewModel.TryApplyPresetAsync(preset, CancellationToken.None);

        viewModel.Temperature.Should().Be(model.Temperature.Minimum);
        viewModel.SelectedThinkingLevel?.Value.Should().Be(alternateLevel);
    }

    [Fact]
    public async Task TryApplyPresetAsync_WithSupportedGenerationValues_UpdatesPanel()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = viewModel.AvailableModels
            .Single(candidate =>
                string.Equals(
                    candidate.Id,
                    ApiModelMetadataTestCatalog.NanoBananaProModelId,
                    StringComparison.Ordinal));
        string aspectRatio = model.AspectRatios.Last();
        string resolution = model.Resolutions.Last();
        GenerationPanelPreset preset = new(
            model.Id,
            "Prompt from the gallery",
            aspectRatio,
            resolution);

        await viewModel.TryApplyPresetAsync(preset, CancellationToken.None);

        viewModel.SelectedModel.Should().BeSameAs(model);
        viewModel.Prompt.Should().Be(preset.Prompt);
        viewModel.SelectedAspectRatio.Should().Be(aspectRatio);
        viewModel.SelectedResolution.Should().Be(resolution);
    }

    [Fact]
    public void CanApplyPreset_WithUnavailableModel_ReturnsFalse()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        GenerationPanelPreset preset = new(
            "missing-model",
            "Prompt from the gallery",
            GenerationAspectRatios.Auto,
            "1K");

        bool result = viewModel.CanApplyPreset(preset);

        result.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, "Draft")]
    [InlineData("", "")]
    public async Task TryApplyPresetAsync_WithOptionalPrompt_PreservesOrExplicitlyClearsTheDraft(string? prompt, string expected)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        viewModel.Prompt = "Draft";
        GenerationPanelPreset preset = new(model.Id, prompt, model.AspectRatios.First(), model.Resolutions.First());

        bool applied = await viewModel.TryApplyPresetAsync(preset, CancellationToken.None);

        applied.Should().BeTrue();
        viewModel.Prompt.Should().Be(expected);
    }

    [Theory]
    [InlineData(null, "draft.png")]
    [InlineData(0, null)]
    [InlineData(2, "first.png,second.png")]
    public async Task TryApplyPresetAsync_WithOrWithoutSavedReferences_ReplacesOnlyKnownSets(
        int? savedCount, string? expectedFileNames)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        viewModel.SelectedModel = model;
        await viewModel.AttachImagesCommand.ExecuteAsync(new AttachedImageDto[] { CreateAttachedImage("draft.png") });
        AttachedImageDto[] savedImages = [CreateAttachedImage("first.png"), CreateAttachedImage("second.png")];
        GenerationPanelPreset preset = new(
            model.Id, "Prompt from history", model.AspectRatios.First(), model.Resolutions.First(),
            References: savedCount is int count ? savedImages[..count] : null);
        bool counterRefreshed = false;
        viewModel.PropertyChanged += (_, args) =>
        {
            counterRefreshed |= args.PropertyName == nameof(viewModel.AttachmentCounterText);
        };

        bool applied = await viewModel.TryApplyPresetAsync(preset, CancellationToken.None);

        applied.Should().BeTrue();
        string[] expected = expectedFileNames?.Split(',') ?? Array.Empty<string>();
        viewModel.AttachedImages.Select(image => image.FileName).Should().Equal(expected);
        viewModel.Prompt.Should().Be(preset.Prompt);
        if (savedCount is not null)
        {
            counterRefreshed.Should().BeTrue();
        }
    }

    [Fact]
    public async Task TryApplyPresetAsync_WithIncompatibleReferences_LeavesDraftIntact()
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        viewModel.SelectedModel = model;
        viewModel.Prompt = "Draft";
        await viewModel.AttachImagesCommand.ExecuteAsync(new AttachedImageDto[] { CreateAttachedImage("draft.png") });
        AttachedImageDto reference = CreateAttachedImage("reference.png");
        GenerationPanelPreset preset = new(
            model.Id, "Prompt from history", model.AspectRatios.First(), model.Resolutions.First(),
            References: Enumerable.Repeat(reference, model.MaxAttachedImages + 1).ToArray());

        bool applied = await viewModel.TryApplyPresetAsync(preset, CancellationToken.None);

        applied.Should().BeFalse();
        viewModel.AttachedImages.Select(image => image.FileName).Should().Equal("draft.png");
        viewModel.Prompt.Should().Be("Draft");
    }

    [Fact]
    public void ReplacePromptCommand_WithGalleryPrompt_ReplacesCurrentPrompt()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        viewModel.Prompt = "Previous prompt";

        viewModel.ReplacePromptCommand.Execute("Prompt from a gallery card");

        viewModel.Prompt.Should().Be("Prompt from a gallery card");
    }

    [Fact]
    public async Task GenerateCommand_WhenApiReturnsBatch_PublishesCompletedEvent()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(lifecycleEventHub: lifecycleEventHub);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);
        await AsyncTestWaiter.WaitForConditionAsync(
            () => lifecycleEventHub.PublishedEvents.Any(
                lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Completed),
            CancellationToken.None);

        lifecycleEventHub.PublishedEvents
            .Select(lifecycleEvent => lifecycleEvent.Status)
            .Should()
            .Equal(
                GenerationLifecycleStatus.StartRequested,
                GenerationLifecycleStatus.Started,
                GenerationLifecycleStatus.Completed);
        GenerationLifecycleEvent completedEvent = lifecycleEventHub.PublishedEvents
            .Single(lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Completed);
        completedEvent.Batch.Should().NotBeNull();
    }

    [Fact]
    public async Task GenerateCommand_WhenApiUnavailable_PublishesFailedEvent()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        ThrowingImageGenerationApiClient apiClient =
            ThrowingImageGenerationApiClient.CreateUnavailableWithRequiredProviderCredential();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(apiClient, lifecycleEventHub);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        await AsyncTestWaiter.WaitForConditionAsync(
            () => lifecycleEventHub.PublishedEvents.Any(
                lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Failed),
            CancellationToken.None);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.IsLoading.Should().BeFalse();
        GenerationLifecycleEvent failedEvent = lifecycleEventHub.PublishedEvents
            .Single(lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Failed);
        failedEvent.FailureCode.Should().Be(
            GenerationClientFailureCodes.ApiUnavailable);
    }

    [Fact]
    public async Task GenerateCommand_WhenRequestCreationFails_SetsSafeErrorMessageWithoutLifecycleEvents()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(lifecycleEventHub: lifecycleEventHub);
        viewModel.Prompt = "Prompt";
        viewModel.GenerationCount = 0;

        await viewModel.GenerateCommand.ExecuteAsync(null);

        lifecycleEventHub.PublishedEvents.Should().BeEmpty();
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.Failed));
    }

    [Fact]
    public async Task GenerateCommand_WithDelayedApi_CompletesBeforeHttpRequest()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        DelayedImageGenerationApiClient apiClient = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(apiClient, lifecycleEventHub);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);
        await apiClient.RequestReceivedTask;

        viewModel.IsCatalogLoading.Should().BeFalse();
        viewModel.IsLoading.Should().BeFalse();
        viewModel.HasLoadedCatalog.Should().BeTrue();
        viewModel.GenerateCommand.CanExecute(null).Should().BeTrue();

        apiClient.Complete();
        await AsyncTestWaiter.WaitForConditionAsync(
            () => lifecycleEventHub.PublishedEvents.Any(
                lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Completed),
            CancellationToken.None);
    }

    [Fact]
    public async Task GenerateCommand_WithCommandToken_PassesTokenToDispatcher()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        dispatcher.CapturedCancellationToken.CanBeCanceled.Should().BeTrue();
    }

    [Fact]
    public async Task GenerateCommand_WithAutoAspectRatio_PassesAutoToRequestAndStartSnapshot()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.Prompt = "Prompt";
        viewModel.SelectedAspectRatio = GenerationAspectRatios.Auto;

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.AspectRatio.Should().Be(GenerationAspectRatios.Auto);
        request.StartSnapshot.AspectRatio.Should().Be(GenerationAspectRatios.Auto);
    }

    [Fact]
    public async Task GenerateCommand_WithAttachment_PassesOriginalContentToRequest()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        AttachedImageDto originalImage = CreateAttachedImage("reference.png");
        viewModel.Prompt = "Prompt";
        await viewModel.AttachImagesCommand.ExecuteAsync([originalImage]);

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        AttachedImageDto requestedImage = request.Request.AttachedImages
            .Should()
            .ContainSingle()
            .Subject;
        requestedImage.Content.Should().Equal(originalImage.Content);
    }

    [Fact]
    public async Task GenerateCommand_WithTemperature_PassesTemperatureToRequest()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.Prompt = "Prompt";
        viewModel.Temperature = 1.7d;

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.Temperature.Should().Be(1.7d);
    }

    [Theory]
    [InlineData("openrouter-nano-banana-2-1", null)]
    [InlineData("openrouter-nano-banana-3", "high")]
    public async Task GenerateCommand_WithNanoBananaImageModelFourK_OmitsUnsupportedOptions(string modelId, string? thinkingLevel)
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.Prompt = "Prompt";
        viewModel.Temperature = 1.7d;
        viewModel.SelectedThinkingLevel = viewModel.ThinkingLevels.Single(level => level.Value == "high");
        viewModel.SelectedModel = GetModel(viewModel, modelId);
        viewModel.SelectedResolution = "4K";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.ModelId.Should().Be(modelId);
        request.Request.Resolution.Should().Be("4K");
        request.Request.IncludeTemperature.Should().BeFalse();
        request.Request.ThinkingLevel.Should().Be(thinkingLevel);
        viewModel.SupportsTemperature.Should().BeFalse();
        viewModel.SupportsThinkingLevel.Should().Be(thinkingLevel is not null);
        viewModel.ErrorMessage.Should().BeNull();
    }

    [Theory]
    [InlineData("gpt-image-2-6-sunburst")]
    [InlineData("gpt-image-2-6-flare")]
    public async Task GenerateCommand_WithDirectOpenAI_UsesSeparateCredentialAndParallelRequests(string modelId)
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        RecordingSecretStore secrets = new(TestGenerationCredentials.ProviderCredential);
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(dispatcher: dispatcher, secretStore: secrets);
        panel.SelectedModel = GetModel(panel, modelId);
        panel.Prompt = "Два пейзажа";
        panel.SelectedResolution = "2K";
        panel.GenerationCount = 2;
        panel.AdditionalOptions.Single(option => option.Name == GenerationParameterNames.Background).ApplyValue("transparent");

        await panel.GenerateCommand.ExecuteAsync(null);

        panel.ErrorMessage.Should().BeNull();
        panel.SupportsTemperature.Should().BeFalse();
        panel.QualityLevels.Select(level => level.Value).Should().Equal("Low", "Medium", "High", "Xhigh", "Max");
        secrets.LastKey.Should().Be(OpenAIApiKeySettingDefinition.SecretNameValue);
        dispatcher.CapturedRequests.Should().HaveCount(2).And.AllSatisfy(run =>
        {
            run.Request.GenerationCount.Should().Be(1);
            run.Request.Quality.Should().Be("max");
            run.Request.Complexity.Should().Be("high");
            run.Request.IncludeTemperature.Should().BeFalse();
            run.Request.AdditionalParameters?.Keys.Should().Equal(GenerationParameterNames.Background);
            run.Request.AdditionalParameters?[GenerationParameterNames.Background].GetString().Should().Be("transparent");
            run.Request.Resolution.Should().Be("2K");
            run.StartSnapshot.RequestSettings?.Parameters.Should().NotContainKey("imageCount");
        });
    }

    [Theory]
    [InlineData("gpt-image-2-6-sunburst", null)]
    [InlineData("gpt-image-2-6-flare", null)]
    [InlineData(LocalCodexImageModel.Id, "gpt-image-2-6-sunburst")]
    [InlineData(LocalCodexImageModel.Id, "gpt-image-2-6-flare")]
    public async Task RestoreStateAsync_WithOpenAIAutomaticOptions_RestoresPresetDefaults(
        string modelId, string? codexImageModelId)
    {
        RecordingGenerationPanelStateService state = new()
        {
            StateToLoad = new GenerationPanelState
            {
                PanelId = GenerationPanelIds.NanoBanana,
                SelectedModelId = modelId,
                CodexImageModelId = codexImageModelId,
                AspectRatio = "16:9",
                Resolution = "auto",
                Quality = "Auto",
                AdditionalParameters = new Dictionary<string, JsonElement>
                {
                    ["imageCount"] = JsonSerializer.SerializeToElement(3)
                }
            }
        };
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(
            imageModelOptionCatalog: LocalCodexTestFactory.CreateCatalog(), generationPanelStateService: state);

        await panel.RestoreStateAsync(CancellationToken.None);

        panel.Resolutions.Should().Equal("1K", "2K", "4K");
        panel.SelectedResolution.Should().Be("1K");
        panel.SelectedAspectRatio.Should().Be("16:9");
        panel.SelectedQualityOption?.Value.Should().Be("Max");
        panel.AdditionalOptions.Select(option => option.Name).Should().Equal(GenerationParameterNames.Background);
    }

    [Fact]
    public async Task GenerateCommand_WithOpenAIMask_PreservesSourceAndDetachesLayerOnReorder()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel panel = CreateViewModel(dispatcher: dispatcher);
        panel.SelectedModel = GetModel(panel, "gpt-image-2-6-flare");
        panel.Prompt = "Замени фон";
        byte[] source = EncodedImageTestData.Create(128, 64, SKColors.Blue);
        await panel.AttachImagesCommand.ExecuteAsync(new AttachedImageDto[]
        {
            new("first.png", GenerationImageContentTypes.Png, source),
            new("second.png", GenerationImageContentTypes.Png, EncodedImageTestData.Create(64, 128, SKColors.Red))
        });
        ReferenceEditorViewModel editor = panel.ReferenceEditor;
        await editor.OpenCommand.ExecuteAsync(null);
        editor.AddStrokeCommand.Execute(new ReferenceEditStroke(
            ReferenceEditTool.Brush, 10, SKColors.Red, [new SKPoint(48, 32), new SKPoint(80, 32)]));
        await editor.ApplyCommand.ExecuteAsync(null);

        await panel.GenerateCommand.ExecuteAsync(null);
        await panel.ReorderAttachmentCommand.ExecuteAsync(new AttachedImageReorderRequest(panel.AttachedImages[1], 0));

        editor.IsOpen.Should().BeFalse();
        editor.HasLayer.Should().BeFalse();
        GenerationRunRequest run = dispatcher.CapturedRequests.Single();
        run.Request.AttachedImages.Should().HaveCount(2);
        run.Request.AttachedImages[0].Content.Should().Equal(source);
        GenerationEditLayerDto layer = run.Request.EditLayer ?? throw new InvalidOperationException(editor.ErrorMessage);
        layer.Kind.Should().Be(GenerationEditLayerKind.Mask);
        using SKBitmap mask = SKBitmap.Decode(layer.Content);
        mask.Width.Should().Be(128);
        mask.Height.Should().Be(64);
        mask.GetPixel(64, 32).Alpha.Should().Be(0);
        mask.GetPixel(64, 0).Alpha.Should().Be(255);
    }

    [Fact]
    public async Task GenerateCommand_WithNanoBanana3AdditionalOptions_PassesValuesAndPersistsHistorySettings()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-nano-banana-3");
        viewModel.Prompt = "Разложи изображение на отдельные объекты.";
        GenerationModelParameterViewModel background = viewModel.AdditionalOptions.Single(option => option.Name == GenerationParameterNames.Background);
        GenerationModelParameterViewModel detail = viewModel.AdditionalOptions.Single(option => option.Name == GenerationParameterNames.ReferenceDetail);
        background.SelectedOption = background.Options.Single(option => option.Value == "transparent");
        detail.SelectedOption = detail.Options.Single(option => option.Value == "original");

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation request was not captured.");
        viewModel.SupportsGenerationOptions.Should().BeTrue();
        request.Request.ThinkingLevel.Should().Be("minimal");
        request.Request.AdditionalParameters?[GenerationParameterNames.Background].GetString().Should().Be("transparent");
        request.Request.AdditionalParameters?[GenerationParameterNames.ReferenceDetail].GetString().Should().Be("original");
        request.StartSnapshot.RequestSettings?.GetString(GenerationParameterNames.Background).Should().Be("transparent");
        request.StartSnapshot.RequestSettings?.GetString(GenerationParameterNames.ReferenceDetail).Should().Be("original");
    }

    [Fact]
    public async Task GenerateCommand_AfterSwitchingFromNanoBanana3_DoesNotSendUnsupportedParameters()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-nano-banana-3");
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-nano-banana-2-1");
        viewModel.Prompt = "Generate an image.";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        viewModel.AdditionalOptions.Should().BeEmpty();
        dispatcher.CapturedRequest?.Request.AdditionalParameters.Should().BeNull();
    }

    [Fact]
    public async Task GenerateCommand_WithHighThinkingLevel_PassesThinkingLevelToRequest()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.Prompt = "Prompt";
        viewModel.SelectedThinkingLevel = viewModel.ThinkingLevels.Single(level => level.Value == "high");

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.ThinkingLevel.Should().Be("high");
    }

    [Fact]
    public async Task GenerateCommand_WithNanoBananaPro_OmitsThinkingLevelFromRequest()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.Prompt = "Prompt";
        viewModel.SelectedThinkingLevel = viewModel.ThinkingLevels.Single(level => level.Value == "high");
        viewModel.SelectedModel = viewModel.AvailableModels.Single(model =>
            model.Id == ApiModelMetadataTestCatalog.NanoBananaProModelId);

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.ThinkingLevel.Should().BeNull();
    }

    [Fact]
    public void SelectedModel_WhenModelsAreSwitched_KeepsThinkingLevelSelection()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        ImageModelOption firstSupportedModel = GetSelectedModel(viewModel);
        ImageModelOption secondSupportedModel = viewModel.AvailableModels.First(model =>
            model.Thinking is not null
            && !string.Equals(model.Id, firstSupportedModel.Id, StringComparison.Ordinal));
        ImageModelOption unsupportedModel = viewModel.AvailableModels.Single(model =>
            model.Id == ApiModelMetadataTestCatalog.NanoBananaProModelId);
        viewModel.SelectedThinkingLevel = viewModel.ThinkingLevels.Single(level =>
            string.Equals(level.Value, "high", StringComparison.Ordinal));

        viewModel.SelectedModel = secondSupportedModel;
        viewModel.SelectedModel = unsupportedModel;
        GenerationPanelState unsupportedModelState = stateService.SavedStates.Last();
        viewModel.SelectedModel = firstSupportedModel;

        unsupportedModelState.ThinkingLevel.Should().Be("high");
        viewModel.SelectedThinkingLevel?.Value.Should().Be("high");
    }

    [Fact]
    public async Task GenerateCommand_WithGenerationCountFour_EnqueuesFourSingleGenerationRuns()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2-6-sunburst");
        viewModel.Prompt = "Prompt";
        viewModel.GenerationCount = 4;
        viewModel.SelectedQuality = "Medium";
        viewModel.SelectedComplexity = "High";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        dispatcher.CapturedRequests.Should().HaveCount(4);
        dispatcher.CapturedRequests.Should().AllSatisfy(request =>
        {
            request.Request.GenerationCount.Should().Be(1);
            request.StartSnapshot.GenerationCount.Should().Be(1);
            request.Request.Prompt.Should().Be("Prompt");
            GenerationRequestSettings settings = request.StartSnapshot.RequestSettings
                ?? throw new InvalidOperationException("The start event must include request settings.");
            settings.Parameters.Keys.Should().BeEquivalentTo(
                GenerationParameterNames.AspectRatio,
                GenerationParameterNames.Resolution,
                GenerationParameterNames.Quality,
                GenerationParameterNames.Complexity);
            settings.GetString(GenerationParameterNames.Quality).Should().Be("medium");
            settings.GetString(GenerationParameterNames.Complexity).Should().Be("high");
        });
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "Model.Sunburst.Quality", "Model.Sunburst.Medium")]
    [InlineData("openrouter-gpt-image-2-6-flare", "Model.Flare.Detail", "Model.Flare.Regular")]
    public async Task GenerateCommand_WithModelPresentation_SavesMeaningForThatModel(
        string modelId,
        string labelKey,
        string valueKey)
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        ImageModelOption model = GetModel(viewModel, modelId);
        GenerationParameterPresentationDto presentation = new(
            labelKey,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["medium"] = valueKey });
        viewModel.SelectedModel = model with
        {
            Parameters = model.Parameters!
                .Select(parameter => parameter.Name == GenerationParameterNames.Quality
                    ? parameter with { Presentation = presentation }
                    : parameter)
                .ToArray()
        };
        viewModel.Prompt = "Prompt";
        viewModel.SelectedQuality = "Medium";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRequestSettings settings = dispatcher.CapturedRequest?.StartSnapshot.RequestSettings
            ?? throw new InvalidOperationException("The start event must include request settings.");
        GenerationSavedParameter quality = settings.Parameters[GenerationParameterNames.Quality];
        quality.Value.GetString().Should().Be("medium");
        quality.LabelLocalizationKey.Should().Be(labelKey);
        quality.ValueLocalizationKey.Should().Be(valueKey);
        viewModel.SelectedQualityOption?.LocalizationKey.Should().Be(valueKey);
    }

    [Fact]
    public async Task GenerateCommand_WithActiveGeneration_AllowsSecondEnqueue()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        DelayedImageGenerationApiClient apiClient = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(apiClient, lifecycleEventHub);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);
        await apiClient.RequestReceivedTask;

        await viewModel.GenerateCommand.ExecuteAsync(null);
        await AsyncTestWaiter.WaitForConditionAsync(
            () => apiClient.RequestCount == 2,
            CancellationToken.None);

        viewModel.IsLoading.Should().BeFalse();
        viewModel.HasLoadedCatalog.Should().BeTrue();
        viewModel.GenerateCommand.CanExecute(null).Should().BeTrue();

        apiClient.Complete();
        await AsyncTestWaiter.WaitForConditionAsync(
            () => lifecycleEventHub.PublishedEvents.Count(
                lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Completed
                    || lifecycleEvent.Status == GenerationLifecycleStatus.StartFailed) == 2,
            CancellationToken.None);
        lifecycleEventHub.PublishedEvents
            .Should()
            .NotContain(lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Failed);
    }

    [Fact]
    public async Task GenerateCommand_WhenGoogleApiKeyMissing_SetsSafeErrorMessage()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        RecordingSecretStore secretStore = new(null);
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            lifecycleEventHub: lifecycleEventHub,
            secretStore: secretStore);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        viewModel.IsLoading.Should().BeFalse();
        secretStore.LastKey.Should().Be(GoogleApiKeySettingDefinition.SecretNameValue);
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.GoogleApiKeyMissing));
        lifecycleEventHub.PublishedEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task GenerateCommand_WithTestModelAndMissingGoogleApiKey_EnqueuesWithoutSecret()
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        RecordingSecretStore secretStore = new(null);
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            secretStore: secretStore,
            imageModelOptionCatalog: CreateImageModelOptionCatalog(CreateTestModelCatalog()),
            dispatcher: dispatcher);
        viewModel.SelectedModel = viewModel.AvailableModels
            .Single(model => model.Id == TestGenerationTestOptions.ModelId);
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().BeNull();
        secretStore.GetCallCount.Should().Be(0);
        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.ModelId.Should().Be(
            TestGenerationTestOptions.ModelId);
        request.ProviderCredential.Should().BeEmpty();
    }

    [Fact]
    public async Task AttachImages_WithMultipleValidImages_AddsAllImages()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        int count = 3;

        await AttachValidImagesAsync(viewModel, count);

        viewModel.AttachedImages.Should().HaveCount(count);
        viewModel.HasErrorMessage.Should().BeFalse();
    }

    [Fact]
    public async Task ResetPanelCommand_WithPromptAndAttachments_ClearsPromptAndAttachments()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        viewModel.Prompt = "Prompt";
        await AttachValidImagesAsync(viewModel, 2);

        await viewModel.ResetPanelCommand.ExecuteAsync(null);

        viewModel.Prompt.Should().BeEmpty();
        viewModel.AttachedImages.Should().BeEmpty();
    }

    [Fact]
    public async Task AttachImages_WithExcessiveImageCount_AttachesAvailableSlotsAndSetsSafeErrorMessage()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption selectedModel = GetSelectedModel(viewModel);
        int count = selectedModel.MaxAttachedImages + 1;

        await AttachValidImagesAsync(viewModel, count);

        viewModel.AttachedImages.Should().HaveCount(selectedModel.MaxAttachedImages);
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Attachments.NoSlots));
    }

    [Fact]
    public async Task AttachImages_WithExcessiveTotalPreviewBytes_AttachesImagesThatFitAndSetsSafeErrorMessage()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            imageModelOptionCatalog: CreateImageModelOptionCatalog(CreateSmallLimitCatalog()));
        IReadOnlyList<AttachedImageDto> images = Enumerable
            .Range(0, 5)
            .Select(index => CreateLargeAttachedImage(
                $"large-image-{index}.png",
                viewModel.MaxAttachedImageBytes))
            .ToList();

        await viewModel.AttachImagesCommand.ExecuteAsync(images);

        viewModel.AttachedImages.Should().HaveCount(4);
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Attachments.Failed));
    }

    [Fact]
    public async Task AttachImages_WhenLimitReached_ShowsNoSlotsWithoutAddingImage()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        await FillAttachedImagesToLimitAsync(viewModel);
        List<AttachedImageDto> extraImages = [CreateAttachedImage("extra.png")];

        bool canAttachMore = viewModel.AttachImagesCommand.CanExecute(extraImages);
        bool canPickMore = viewModel.PickImageCommand.CanExecute(null);
        await viewModel.AttachImagesCommand.ExecuteAsync(extraImages);

        viewModel.AttachedImages.Should().HaveCount(GetSelectedModel(viewModel).MaxAttachedImages);
        viewModel.IsAttachmentLimitReached.Should().BeTrue();
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Attachments.NoSlots));
        canAttachMore.Should().BeTrue();
        canPickMore.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateCommand_WhileAttachmentIsPreparing_IsDisabledUntilCancellation()
    {
        BlockingAttachedImagePreparationService preparationService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            attachmentPreparationService: preparationService);
        viewModel.Prompt = "Prompt";
        List<AttachedImageDto> images = [CreateAttachedImage("pending.png")];

        Task attaching = viewModel.AttachImagesCommand.ExecuteAsync(images);
        await preparationService.WaitUntilStartedAsync();
        AttachedImageViewModel pendingImage = viewModel.AttachedImages.Single();

        viewModel.IsAttaching.Should().BeTrue();
        viewModel.GenerateCommand.CanExecute(null).Should().BeFalse();
        await viewModel.RemoveAttachmentCommand.ExecuteAsync(pendingImage);

        viewModel.IsAttaching.Should().BeFalse();
        viewModel.GenerateCommand.CanExecute(null).Should().BeTrue();
        await attaching;
    }

    [Fact]
    public async Task AttachImagesCommand_WhenSecondExecutionStarts_KeepsFirstAttachmentRunning()
    {
        AttachedImageDto firstImage = CreateAttachedImage("first.png");
        AttachedImageDto secondImage = CreateAttachedImage("second.png");
        ControlledAttachedImagePreparationService preparationService = new(
            [firstImage.FileName, secondImage.FileName]);
        GenerationModelCatalogDto singleAttachmentCatalog = CreateCompatibilityCatalog(
            [GenerationAspectRatios.Auto],
            ["1K"],
            [1],
            [GenerationAspectRatios.Auto],
            ["1K"],
            [1]);
        GenerationModelCatalogDto catalog = new(
            singleAttachmentCatalog.Models
                .Select(model => model with
                {
                    Attachments = new GenerationModelAttachmentMetadataDto(
                        8,
                        1024,
                        8192,
                        model.Attachments.SupportedContentTypes)
                })
                .ToList());
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: new SuccessfulGenerationModelCatalogApiClient(catalog),
            imageModelOptionCatalog: CreateImageModelOptionCatalog(catalog),
            attachmentPreparationService: preparationService);

        Task firstAttachment = viewModel.AttachImagesCommand.ExecuteAsync(
            [firstImage]);
        await preparationService.WaitUntilStartedAsync(firstImage.FileName);
        Task secondAttachment = viewModel.AttachImagesCommand.ExecuteAsync(
            [secondImage]);
        await preparationService.WaitUntilStartedAsync(secondImage.FileName);
        preparationService.Complete(secondImage);
        await secondAttachment;

        viewModel.AttachedImages.Should().HaveCount(2);
        viewModel.AttachedImages[0].IsLoading.Should().BeTrue();
        viewModel.AttachedImages[1].IsReady.Should().BeTrue();

        preparationService.Complete(firstImage);
        await firstAttachment;

        viewModel.AttachedImages.Should().OnlyContain(image => image.IsReady);
    }

    [Fact]
    public void AttachmentCounterText_WithDefaultModel_ShowsCurrentAndMaxCount()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption selectedModel = GetSelectedModel(viewModel);

        viewModel.AttachmentCounterText.Should().Be($"0/{selectedModel.MaxAttachedImages}");
    }

    [Fact]
    public async Task AttachmentCounterText_WhenImagesAttached_ShowsCurrentAndMaxCount()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        int count = 2;

        await AttachValidImagesAsync(viewModel, count);

        viewModel.AttachmentCounterText.Should().Be($"{count}/{GetSelectedModel(viewModel).MaxAttachedImages}");
    }

    [Fact]
    public async Task AttachImages_WithInvalidImageSignature_SetsSafeErrorMessage()
    {
        AttachedImageDto invalidImage = new(
            "image.png",
            GenerationImageContentTypes.Png,
            [0x00, 0x01, 0x02]);
        List<AttachedImageDto> images = [invalidImage];

        await AssertImageAttachmentRejectedAsync(images);
    }

    [Fact]
    public async Task AttachImages_WithNullImage_SetsSafeErrorMessage()
    {
        IReadOnlyList<AttachedImageDto> images = CreateAttachedImagesWithNull();

        await AssertImageAttachmentRejectedAsync(images);
    }

    [Fact]
    public async Task AttachImages_WithUnsupportedContentType_SetsSafeErrorMessage()
    {
        AttachedImageDto invalidImage = new("image.gif", "image/gif", PngBytes);
        List<AttachedImageDto> images = [invalidImage];

        await AssertImageAttachmentRejectedAsync(images);
    }

    [Fact]
    public async Task LoadModelCatalogCommand_WhenApiReturnsCatalog_PopulatesOptions()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(initializeCatalog: false);

        await viewModel.LoadModelCatalogCommand.ExecuteAsync(null);

        viewModel.HasLoadedCatalog.Should().BeTrue();
        viewModel.GenerateCommand.CanExecute(null).Should().BeFalse();
        viewModel.AvailableModels.Should().HaveCount(ApiModelMetadataTestCatalog.LoadCatalog().Models.Count);
        viewModel.AvailableModels.Select(model => model.Id).Should().Contain(ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBanana2Metadata();
        ImageModelOption selectedModel = GetSelectedModel(viewModel);
        selectedModel.Id.Should().Be(ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        selectedModel.AspectRatios.Should().Equal(
            metadata.AspectRatios.Select(option => option.Value));
        selectedModel.Resolutions.Should().Equal(metadata.Resolutions);
        selectedModel.GenerationCounts.Should().Equal(metadata.GenerationCounts);
        selectedModel.Temperature.Should().Be(metadata.Temperature);
        selectedModel.Thinking.Should().BeEquivalentTo(metadata.Thinking);
        selectedModel.MaxAttachedImages.Should().Be(metadata.Attachments.MaxCount);
        selectedModel.MaxAttachedImageBytes.Should().Be((int)metadata.Attachments.MaxSingleFileBytes);
        selectedModel.MaxTotalAttachedImageBytes.Should().Be(metadata.Attachments.MaxTotalBytes);
        selectedModel.SupportedAttachmentContentTypes.Should().Equal(metadata.Attachments.SupportedContentTypes);
        selectedModel.PanelId.Should().Be(metadata.PanelId);
        viewModel.SelectedAspectRatio.Should().Be(metadata.AspectRatios.First().Value);
        viewModel.SelectedAspectRatio.Should().Be(GenerationAspectRatios.Auto);
        viewModel.SelectedResolution.Should().Be(metadata.Resolutions.First());
        viewModel.MinimumTemperature.Should().Be(metadata.Temperature.Minimum);
        viewModel.MaximumTemperature.Should().Be(metadata.Temperature.Maximum);
        viewModel.DefaultTemperature.Should().Be(metadata.Temperature.Default);
        viewModel.TemperatureStep.Should().Be(metadata.Temperature.Step);
        viewModel.Temperature.Should().Be(metadata.Temperature.Default);
        viewModel.SupportsThinkingLevel.Should().BeTrue();
        viewModel.ThinkingLevels.Select(level => level.LocalizationKey).Should().Equal(
            GenerationLocalizationKeys.ThinkingLow,
            GenerationLocalizationKeys.ThinkingHigh);
        viewModel.SelectedThinkingLevel?.Value.Should().Be(metadata.Thinking?.Default);
        viewModel.GenerationCount.Should().Be(metadata.GenerationCounts.First());
        viewModel.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadModelCatalogCommand_WhenCatalogContainsNanoBananaPro_UsesProMetadata()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(initializeCatalog: false);

        await viewModel.LoadModelCatalogCommand.ExecuteAsync(null);

        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBananaProMetadata();
        ImageModelOption proModel = viewModel.AvailableModels
            .Single(model => model.Id == ApiModelMetadataTestCatalog.NanoBananaProModelId);
        viewModel.SelectedModel = proModel;

        viewModel.SupportsModel(ApiModelMetadataTestCatalog.NanoBanana2ModelId).Should().BeTrue();
        viewModel.SupportsModel(ApiModelMetadataTestCatalog.NanoBananaProModelId).Should().BeTrue();
        metadata.PanelId.Should().Be(ApiModelMetadataTestCatalog.LoadNanoBanana2Metadata().PanelId);
        viewModel.SelectedModel.Id.Should().Be(ApiModelMetadataTestCatalog.NanoBananaProModelId);
        viewModel.AspectRatios.Should().Equal(
            metadata.AspectRatios.Select(option => option.Value));
        viewModel.Resolutions.Should().Equal(metadata.Resolutions);
        viewModel.GenerationCounts.Should().Equal(metadata.GenerationCounts);
        viewModel.SelectedAspectRatio.Should().Be(metadata.AspectRatios.First().Value);
        viewModel.SelectedResolution.Should().Be(metadata.Resolutions.First());
        viewModel.MaxAttachedImageBytes.Should().Be((int)metadata.Attachments.MaxSingleFileBytes);
        viewModel.SupportsThinkingLevel.Should().BeFalse();
        viewModel.ThinkingLevels.Should().BeEmpty();
        viewModel.SelectedThinkingLevel.Should().BeNull();
    }

    [Fact]
    public async Task LoadModelCatalogCommand_WithSavedPanelState_RestoresPanelValues()
    {
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBananaProMetadata();
        RecordingGenerationPanelStateService stateService = CreateStateService(
            metadata,
            metadata.AspectRatios.Last().Value,
            metadata.Resolutions.Last(),
            metadata.GenerationCounts.Last(),
            "restored prompt",
            temperature: 1.7d);
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService,
            initializeCatalog: false);

        await viewModel.LoadModelCatalogCommand.ExecuteAsync(null);

        viewModel.PanelId.Should().Be(GenerationPanelIds.NanoBanana);
        viewModel.SelectedModel?.Id.Should().Be(metadata.Id);
        viewModel.SelectedAspectRatio.Should().Be(metadata.AspectRatios.Last().Value);
        viewModel.SelectedResolution.Should().Be(metadata.Resolutions.Last());
        viewModel.Temperature.Should().Be(1.7d);
        viewModel.GenerationCount.Should().Be(metadata.GenerationCounts.Last());
        viewModel.Prompt.Should().Be("restored prompt");
    }

    [Fact]
    public async Task RestorePanelStateCommand_WithLoadedCatalog_RestoresPanelValuesWithoutCatalogCommand()
    {
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBananaProMetadata();
        RecordingGenerationPanelStateService stateService = CreateStateService(
            metadata,
            metadata.AspectRatios.Last().Value,
            metadata.Resolutions.Last(),
            metadata.GenerationCounts.Last(),
            "constructor restored prompt");
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);

        await viewModel.RestorePanelStateCommand.ExecuteAsync(null);

        stateService.LoadCallCount.Should().Be(1);
        viewModel.LoadModelCatalogCommand.CanExecute(null).Should().BeFalse();
        viewModel.SelectedModel?.Id.Should().Be(metadata.Id);
        viewModel.SelectedAspectRatio.Should().Be(metadata.AspectRatios.Last().Value);
        viewModel.SelectedResolution.Should().Be(metadata.Resolutions.Last());
        viewModel.GenerationCount.Should().Be(metadata.GenerationCounts.Last());
    }

    [Fact]
    public async Task RestorePanelStateCommand_WithNormalizedState_AppliesServiceSnapshot()
    {
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBananaProMetadata();
        RecordingGenerationPanelStateService stateService = CreateStateService(
            metadata,
            metadata.AspectRatios.Last().Value,
            metadata.Resolutions.Last(),
            metadata.GenerationCounts.Last(),
            "restored prompt");
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);

        await viewModel.RestorePanelStateCommand.ExecuteAsync(null);

        viewModel.SelectedModel?.Id.Should().Be(metadata.Id);
        viewModel.SelectedAspectRatio.Should().Be(metadata.AspectRatios.Last().Value);
        viewModel.SelectedResolution.Should().Be(metadata.Resolutions.Last());
        viewModel.GenerationCount.Should().Be(metadata.GenerationCounts.Last());
        viewModel.Prompt.Should().Be("restored prompt");
    }

    [Theory]
    [InlineData("999:1", "999K", 999)]
    [InlineData("", "", 0)]
    public async Task RestorePanelStateCommand_WithUnavailableOptions_RestoresModelDefaultsWithoutSelectionResetNotifications(
        string aspectRatio,
        string resolution,
        int generationCount)
    {
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBananaProMetadata();
        RecordingGenerationPanelStateService stateService = CreateStateService(
            metadata,
            aspectRatio,
            resolution,
            generationCount,
            "restored prompt");
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        SelectionValueResetRecorder resetRecorder = new(viewModel);

        await viewModel.RestorePanelStateCommand.ExecuteAsync(null);

        viewModel.SelectedModel?.Id.Should().Be(metadata.Id);
        viewModel.SelectedAspectRatio.Should().Be(metadata.AspectRatios.First().Value);
        viewModel.SelectedResolution.Should().Be(metadata.Resolutions.First());
        viewModel.GenerationCount.Should().Be(metadata.GenerationCounts.First());
        viewModel.Prompt.Should().Be("restored prompt");
        resetRecorder.AssertCounts(0, 0, 0);
    }

    [Fact]
    public async Task RestorePanelStateCommand_WhenStateServiceThrows_SetsUserSafeErrorMessage()
    {
        const string exceptionMessage = "raw state store failure";

        TestViewModelErrorHandler errorHandler = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            errorHandler: errorHandler,
            generationPanelStateService: new ThrowingGenerationPanelStateService(exceptionMessage));

        await viewModel.RestorePanelStateCommand.ExecuteAsync(null);

        errorHandler.LogCallCount.Should().Be(1);
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.Failed));
        viewModel.ErrorMessage.Should().NotContain(exceptionMessage);
    }

    [Fact]
    public void AspectRatioHintPreviewSizer_WithWideRatio_FitsMaxBounds()
    {
        AspectRatioHintPreviewSize size = AspectRatioHintPreviewSizer.Calculate(
            "16:9",
            360d,
            220d);

        size.Width.Should().Be(360d);
        size.Height.Should().BeApproximately(202.5d, 0.001d);
    }

    [Fact]
    public void AspectRatioHintPreviewSizer_WithTallRatio_FitsMaxBounds()
    {
        AspectRatioHintPreviewSize size = AspectRatioHintPreviewSizer.Calculate(
            "9:16",
            360d,
            220d);

        size.Width.Should().BeApproximately(123.75d, 0.001d);
        size.Height.Should().Be(220d);
    }

    [Fact]
    public async Task GenerateCommand_WhenNanoBananaProSelected_PublishesProModelId()
    {
        TestGenerationLifecycleEventHub lifecycleEventHub = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(lifecycleEventHub: lifecycleEventHub);
        ImageModelOption proModel = viewModel.AvailableModels
            .Single(model => model.Id == ApiModelMetadataTestCatalog.NanoBananaProModelId);
        viewModel.SelectedModel = proModel;
        viewModel.Prompt = "Prompt";

        await viewModel.GenerateCommand.ExecuteAsync(null);
        await AsyncTestWaiter.WaitForConditionAsync(
            () => lifecycleEventHub.PublishedEvents.Any(
                lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Started),
            CancellationToken.None);

        GenerationLifecycleEvent startedEvent = lifecycleEventHub.PublishedEvents
            .Single(lifecycleEvent => lifecycleEvent.Status == GenerationLifecycleStatus.Started);
        GenerationStartSnapshot start = startedEvent.Start
            ?? throw new InvalidOperationException("Start snapshot is required.");
        start.ModelId.Should().Be(ApiModelMetadataTestCatalog.NanoBananaProModelId);
        start.ModelDisplayName.Should().Be(proModel.DisplayName);
        start.Resolution.Should().Be(ApiModelMetadataTestCatalog.LoadNanoBananaProMetadata().Resolutions.First());
    }

    [Fact]
    public async Task LoadModelCatalogCommand_WhileApiPending_SetsCatalogLoadingOnly()
    {
        DelayedGenerationModelCatalogApiClient catalogApiClient = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: catalogApiClient,
            initializeCatalog: false);

        Task loadTask = viewModel.LoadModelCatalogCommand.ExecuteAsync(null);
        await catalogApiClient.RequestReceivedTask;

        viewModel.IsCatalogLoading.Should().BeTrue();
        viewModel.IsLoading.Should().BeFalse();
        viewModel.HasLoadedCatalog.Should().BeFalse();

        catalogApiClient.Complete();
        await loadTask;

        viewModel.IsCatalogLoading.Should().BeFalse();
        viewModel.HasLoadedCatalog.Should().BeTrue();
    }

    [Fact]
    public async Task LoadModelCatalogCommand_WhenApiThrows_SetsSafeErrorMessage()
    {
        TestViewModelErrorHandler errorHandler = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: new ThrowingGenerationModelCatalogApiClient(),
            initializeCatalog: false,
            errorHandler: errorHandler);

        await viewModel.LoadModelCatalogCommand.ExecuteAsync(null);

        viewModel.HasLoadedCatalog.Should().BeFalse();
        viewModel.GenerateCommand.CanExecute(null).Should().BeFalse();
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.ModelCatalogLoadFailed));
        errorHandler.LogCallCount.Should().Be(1);
    }

    [Fact]
    public async Task PrepareStateRestoreAsync_AfterSavedEndpointApplied_LoadsCatalogOnce()
    {
        SuccessfulGenerationModelCatalogApiClient catalogApiClient = new();
        IApiEndpointService endpointService = TestApiEndpointServiceFactory.Create();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: catalogApiClient,
            apiEndpointService: endpointService,
            initializeCatalog: false);
        SetApiBaseAddress(endpointService, "https://saved.atomicart.test/");

        await viewModel.PrepareStateRestoreAsync(CancellationToken.None);

        catalogApiClient.CallCount.Should().Be(1);
        viewModel.HasLoadedCatalog.Should().BeTrue();
        viewModel.AvailableModels.Should().NotBeEmpty();
    }

    [Fact]
    public async Task PrepareStateRestoreAsync_WhenEndpointChangesDuringInitialCatalogLoad_CancelsAndReloadsCatalog()
    {
        SequencedGenerationModelCatalogApiClient catalogApiClient = new();
        IApiEndpointService endpointService = TestApiEndpointServiceFactory.Create();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: catalogApiClient,
            apiEndpointService: endpointService,
            initializeCatalog: false);

        Task prepareTask = viewModel.PrepareStateRestoreAsync(CancellationToken.None);
        await AsyncTestWaiter.WaitForConditionAsync(
            () => catalogApiClient.RequestCount == 1,
            CancellationToken.None);
        SetApiBaseAddress(endpointService, "https://new.atomicart.test/");

        catalogApiClient.GetRequestCancellationToken(0).IsCancellationRequested.Should().BeTrue();
        catalogApiClient.RequestCount.Should().Be(2);

        catalogApiClient.Complete(1, ApiModelMetadataTestCatalog.LoadCatalog());
        await AsyncTestWaiter.WaitForConditionAsync(
            () => viewModel.HasLoadedCatalog,
            CancellationToken.None);
        catalogApiClient.Complete(0, ApiModelMetadataTestCatalog.LoadCatalog());
        await prepareTask;

        catalogApiClient.RequestCount.Should().Be(2);
        viewModel.AvailableModels.Should().NotBeEmpty();
        viewModel.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task ApiBaseAddressChanged_WithLoadedCatalog_ClearsAndReloadsCatalog()
    {
        DelayedGenerationModelCatalogApiClient catalogApiClient = new();
        IApiEndpointService endpointService = TestApiEndpointServiceFactory.Create();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: catalogApiClient,
            apiEndpointService: endpointService);
        await viewModel.PrepareStateRestoreAsync(CancellationToken.None);

        SetApiBaseAddress(endpointService, "https://second.atomicart.test/");
        await catalogApiClient.RequestReceivedTask;

        viewModel.IsCatalogLoading.Should().BeTrue();
        viewModel.HasLoadedCatalog.Should().BeFalse();
        viewModel.AvailableModels.Should().BeEmpty();
        catalogApiClient.Complete();
        await AsyncTestWaiter.WaitForConditionAsync(
            () => viewModel.HasLoadedCatalog,
            CancellationToken.None);

        viewModel.AvailableModels.Should().NotBeEmpty();
        viewModel.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task ApiBaseAddressChanged_WhenReloadFails_KeepsCatalogUnavailable()
    {
        IApiEndpointService endpointService = TestApiEndpointServiceFactory.Create();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: new ThrowingGenerationModelCatalogApiClient(),
            apiEndpointService: endpointService);
        await viewModel.PrepareStateRestoreAsync(CancellationToken.None);

        SetApiBaseAddress(endpointService, "https://unavailable.atomicart.test/");
        await AsyncTestWaiter.WaitForConditionAsync(
            () => !viewModel.IsCatalogLoading
                && viewModel.ErrorMessage == TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.ModelCatalogLoadFailed),
            CancellationToken.None);

        endpointService.BaseAddress.ToString().Should().Be(
            "https://unavailable.atomicart.test/");
        viewModel.HasLoadedCatalog.Should().BeFalse();
        viewModel.AvailableModels.Should().BeEmpty();
    }

    [Fact]
    public async Task ApiBaseAddressChanged_WhenOlderResponseArrivesLast_IgnoresOlderResponse()
    {
        SequencedGenerationModelCatalogApiClient catalogApiClient = new();
        IApiEndpointService endpointService = TestApiEndpointServiceFactory.Create();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: catalogApiClient,
            apiEndpointService: endpointService);
        await viewModel.PrepareStateRestoreAsync(CancellationToken.None);

        SetApiBaseAddress(endpointService, "https://second.atomicart.test/");
        await AsyncTestWaiter.WaitForConditionAsync(
            () => catalogApiClient.RequestCount == 1,
            CancellationToken.None);
        SetApiBaseAddress(endpointService, "https://third.atomicart.test/");
        await AsyncTestWaiter.WaitForConditionAsync(
            () => catalogApiClient.RequestCount == 2,
            CancellationToken.None);
        catalogApiClient.Complete(1, ApiModelMetadataTestCatalog.LoadCatalog());
        await AsyncTestWaiter.WaitForConditionAsync(
            () => viewModel.HasLoadedCatalog,
            CancellationToken.None);
        string selectedModelId = viewModel.SelectedModel?.Id
            ?? throw new InvalidOperationException("Selected model is required.");

        catalogApiClient.Complete(
            0,
            CreateCompatibilityCatalog(
                ["1:1"],
                ["1k"],
                [1],
                ["16:9"],
                ["2k"],
                [2]));
        await AsyncTestWaiter.WaitForConditionAsync(
            () => catalogApiClient.ReturnedResponseCount == 2,
            CancellationToken.None);

        selectedModelId.Should().Be(ApiModelMetadataTestCatalog.NanoBanana2ModelId);
        viewModel.SelectedModel?.Id.Should().Be(selectedModelId);
        viewModel.AvailableModels.Should().NotContain(model =>
            model.Id.StartsWith("compat-model", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadModelCatalogCommand_WhenCatalogContainsGoogleOtherPanel_DoesNotSelectUnsupportedModel()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            catalogApiClient: new SuccessfulGenerationModelCatalogApiClient(CreateCatalogWithOtherModel()),
            initializeCatalog: false);

        await viewModel.LoadModelCatalogCommand.ExecuteAsync(null);

        viewModel.AvailableModels.Should().BeEmpty();
        viewModel.SelectedModel.Should().BeNull();
        viewModel.SupportsModel("other-model").Should().BeFalse();
        viewModel.HasLoadedCatalog.Should().BeFalse();
        viewModel.GenerateCommand.CanExecute(null).Should().BeFalse();
        viewModel.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void SelectedModel_WhenChanged_SavesPanelState()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        ImageModelOption proModel = viewModel.AvailableModels
            .Single(model => model.Id == ApiModelMetadataTestCatalog.NanoBananaProModelId);

        viewModel.SelectedModel = proModel;

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.SelectedModelId.Should().Be(proModel.Id);
        savedState.PanelId.Should().Be(viewModel.PanelId);
    }

    [Fact]
    public void SelectedModel_WhenAspectRatioSupportedByNewModel_KeepsAspectRatioWithoutSelectionResetNotification()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["1:1", "16:9"],
            ["1K"],
            [1],
            [GenerationAspectRatios.Auto, "16:9"],
            ["1K"],
            [1]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            model => model.SelectedAspectRatio = "16:9");

        viewModel.SelectedAspectRatio.Should().Be("16:9");
        resetRecorder.CountFor(nameof(UniversalNanoBananaPanelViewModel.SelectedAspectRatio)).Should().Be(0);
    }

    [Fact]
    public void SelectedModel_WhenAspectRatioUnsupportedByNewModel_ResetsToDefaultAndRaisesSelectionResetNotification()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["1:1", "16:9"],
            ["1K"],
            [1],
            [GenerationAspectRatios.Auto, "1:1"],
            ["1K"],
            [1]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            model => model.SelectedAspectRatio = "16:9");

        viewModel.SelectedAspectRatio.Should().Be(GenerationAspectRatios.Auto);
        resetRecorder.CountFor(nameof(UniversalNanoBananaPanelViewModel.SelectedAspectRatio)).Should().Be(1);
    }

    [Fact]
    public void SelectedModel_WhenResolutionSupportedByNewModel_KeepsResolutionWithoutSelectionResetNotification()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["1:1"],
            ["1K", "2K"],
            [1],
            ["1:1"],
            ["512", "2K"],
            [1]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            model => model.SelectedResolution = "2K");

        viewModel.SelectedResolution.Should().Be("2K");
        resetRecorder.CountFor(nameof(UniversalNanoBananaPanelViewModel.SelectedResolution)).Should().Be(0);
    }

    [Fact]
    public void SelectedModel_WhenResolutionUnsupportedByNewModel_ResetsToDefaultAndRaisesSelectionResetNotification()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["1:1"],
            ["1K", "2K"],
            [1],
            ["1:1"],
            ["512", "1K"],
            [1]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            model => model.SelectedResolution = "2K");

        viewModel.SelectedResolution.Should().Be("512");
        resetRecorder.CountFor(nameof(UniversalNanoBananaPanelViewModel.SelectedResolution)).Should().Be(1);
    }

    [Fact]
    public void SelectedModel_WhenGenerationCountSupportedByNewModel_KeepsGenerationCountWithoutSelectionResetNotification()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["1:1"],
            ["1K"],
            [1, 4],
            ["1:1"],
            ["1K"],
            [2, 4]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            model => model.GenerationCount = 4);

        viewModel.GenerationCount.Should().Be(4);
        resetRecorder.CountFor(nameof(UniversalNanoBananaPanelViewModel.GenerationCount)).Should().Be(0);
    }

    [Fact]
    public void SelectedModel_WhenGenerationCountUnsupportedByNewModel_ResetsToDefaultAndRaisesSelectionResetNotification()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["1:1"],
            ["1K"],
            [1, 4],
            ["1:1"],
            ["1K"],
            [2, 3]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            model => model.GenerationCount = 4);

        viewModel.GenerationCount.Should().Be(2);
        resetRecorder.CountFor(nameof(UniversalNanoBananaPanelViewModel.GenerationCount)).Should().Be(1);
    }

    [Fact]
    public void SelectedModel_WhenSwitchedBack_DoesNotRestorePreviousModelValues()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["16:9", "1:1"],
            ["2K", "1K"],
            [4, 1],
            ["1:1"],
            ["1K"],
            [1]);
        ImageModelOption firstModel = GetModel(viewModel, "compat-model-a");
        ImageModelOption secondModel = GetSecondCompatibilityModel(viewModel);
        viewModel.SelectedAspectRatio = "16:9";
        viewModel.SelectedResolution = "2K";
        viewModel.GenerationCount = 4;

        viewModel.SelectedModel = secondModel;
        viewModel.SelectedModel = firstModel;

        viewModel.SelectedAspectRatio.Should().Be("1:1");
        viewModel.SelectedResolution.Should().Be("1K");
        viewModel.GenerationCount.Should().Be(1);
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2", "Medium")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Xhigh")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Max")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Xhigh")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Max")]
    public void SelectedModel_WhenSwitchedAwayFromGptImageModelAndBack_RestoresQuality(
        string modelId,
        string quality)
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        ImageModelOption gptImageModel = GetModel(viewModel, modelId);
        ImageModelOption nanoBananaPro = GetModel(
            viewModel,
            ApiModelMetadataTestCatalog.NanoBananaProModelId);

        viewModel.SelectedModel = gptImageModel;
        viewModel.SelectedQuality = quality;
        viewModel.SelectedModel = nanoBananaPro;

        stateService.SavedStates.Last().Quality.Should().Be(quality.ToLowerInvariant());
        viewModel.SupportsQuality.Should().BeFalse();
        viewModel.SelectedQualityOption.Should().BeNull();

        viewModel.SelectedModel = gptImageModel;

        viewModel.SelectedQuality.Should().Be(quality);
        viewModel.SelectedQualityOption?.Value.Should().Be(quality);
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2", "Medium")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Xhigh")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Max")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Xhigh")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Max")]
    public async Task CommitPendingStateAsync_AfterGptImageQualityChanged_PersistsQualityForNextStart(
        string modelId,
        string quality)
    {
        RecordingGenerationPanelStateService stateService = new()
        {
            PersistsSavedState = true
        };
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        ImageModelOption gptImageModel = GetModel(viewModel, modelId);

        viewModel.SelectedModel = gptImageModel;
        viewModel.SelectedQuality = quality;
        await viewModel.CommitPendingStateAsync(CancellationToken.None);

        using UniversalNanoBananaPanelViewModel restartedViewModel = CreateViewModel(
            generationPanelStateService: stateService);
        await restartedViewModel.RestoreStateAsync(CancellationToken.None);

        restartedViewModel.SelectedModel?.Id.Should().Be(gptImageModel.Id);
        restartedViewModel.SelectedQuality.Should().Be(quality);
        restartedViewModel.SelectedQualityOption?.Value.Should().Be(quality);
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2", "Low,Medium,High", "High")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Low,Medium,High,Xhigh,Max", "Max")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Low,Medium,High,Xhigh,Max", "Max")]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "Low,Medium,High,Xhigh,Max", "Max")]
    [InlineData("openrouter-gpt-image-2-6-flare", "Low,Medium,High,Xhigh,Max", "Max")]
    public void SelectedModel_WithGptImageModel_ExposesSupportedQualityLevels(
        string modelId,
        string expectedLevels,
        string expectedDefault)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();

        viewModel.SelectedModel = GetModel(viewModel, modelId);

        viewModel.SupportsQuality.Should().BeTrue();
        viewModel.QualityLevels.Select(level => level.Value).Should().Equal(expectedLevels.Split(','));
        viewModel.SelectedQualityOption?.Value.Should().Be(expectedDefault);
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2", "auto", "High")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "auto", "Max")]
    [InlineData("openrouter-gpt-image-2-5-flare", "auto", "Max")]
    [InlineData("openrouter-gpt-image-2", null, "High")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", null, "Max")]
    [InlineData("openrouter-gpt-image-2-5-flare", null, "Max")]
    [InlineData("openrouter-gpt-image-2", "medium", "Medium")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "medium", "Medium")]
    [InlineData("openrouter-gpt-image-2-5-flare", "medium", "Medium")]
    [InlineData("openrouter-gpt-image-2", "high", "High")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "high", "High")]
    [InlineData("openrouter-gpt-image-2-5-flare", "high", "High")]
    public async Task RestoreStateAsync_WithGptQuality_PersistsAndGeneratesWithExplicitSupportedQuality(
        string modelId, string? savedQuality, string expectedQuality)
    {
        RecordingGenerationPanelStateService stateService = new()
        {
            StateToLoad = new GenerationPanelState
            {
                PanelId = GenerationPanelIds.NanoBanana,
                SelectedModelId = modelId,
                Quality = savedQuality,
                Prompt = "Create a landscape"
            }
        };
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService, dispatcher: dispatcher);

        await viewModel.RestoreStateAsync(CancellationToken.None);
        await viewModel.CommitPendingStateAsync(CancellationToken.None);
        await viewModel.GenerateCommand.ExecuteAsync(null);

        viewModel.SelectedQuality.Should().Be(expectedQuality);
        viewModel.SelectedQualityOption?.Value.Should().Be(expectedQuality);
        stateService.SavedStates.Last().Quality.Should().Be(expectedQuality.ToLowerInvariant());
        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.ModelId.Should().Be(modelId);
        request.Request.Quality.Should().Be(expectedQuality.ToLowerInvariant());
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2-6-sunburst", null, "Medium")]
    [InlineData("openrouter-gpt-image-2-6-flare", null, "Medium")]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "low", "Low")]
    [InlineData("openrouter-gpt-image-2-6-flare", "high", "High")]
    [InlineData("openrouter-gpt-image-2-6-sunburst", "invalid", "Medium")]
    public async Task RestoreStateAsync_WithComplexity_PersistsAndGeneratesWithSupportedValue(
        string modelId,
        string? savedComplexity,
        string expectedComplexity)
    {
        RecordingGenerationPanelStateService stateService = new()
        {
            StateToLoad = new GenerationPanelState
            {
                PanelId = GenerationPanelIds.NanoBanana,
                SelectedModelId = modelId,
                Complexity = savedComplexity,
                Prompt = "Create a landscape"
            }
        };
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService,
            dispatcher: dispatcher);

        await viewModel.RestoreStateAsync(CancellationToken.None);
        await viewModel.CommitPendingStateAsync(CancellationToken.None);
        await viewModel.GenerateCommand.ExecuteAsync(null);

        viewModel.ComplexityLevels.Select(level => level.Value).Should().Equal("Low", "Medium", "High");
        viewModel.SelectedComplexityOption?.Value.Should().Be(expectedComplexity);
        stateService.SavedStates.Last().Complexity.Should().Be(expectedComplexity.ToLowerInvariant());
        dispatcher.CapturedRequest?.Request.Complexity.Should().Be(expectedComplexity.ToLowerInvariant());
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2-6-sunburst")]
    [InlineData("openrouter-gpt-image-2-6-flare")]
    public async Task SelectedModel_WhenSwitchedAwayAndBack_PreservesComplexityAndOmitsUnsupportedParameter(
        string modelId)
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        ImageModelOption model = GetModel(viewModel, modelId);
        viewModel.SelectedModel = model;
        viewModel.SelectedComplexityOption = viewModel.ComplexityLevels.Single(level => level.Value == "High");
        viewModel.Prompt = "Create a landscape";

        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2-5-sunburst");
        await viewModel.GenerateCommand.ExecuteAsync(null);

        viewModel.SupportsComplexity.Should().BeFalse();
        viewModel.SelectedComplexityOption.Should().BeNull();
        dispatcher.CapturedRequest.Should().NotBeNull();
        dispatcher.CapturedRequest?.Request.Complexity.Should().BeNull();

        viewModel.SelectedModel = model;

        viewModel.SelectedComplexityOption?.Value.Should().Be("High");
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2-6-sunburst")]
    [InlineData("openrouter-gpt-image-2-6-flare")]
    public async Task CommitPendingStateAsync_WithComplexity_RestoresValueOnNextStart(string modelId)
    {
        RecordingGenerationPanelStateService stateService = new()
        {
            PersistsSavedState = true
        };
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        viewModel.SelectedModel = GetModel(viewModel, modelId);
        viewModel.SelectedComplexity = "High";

        await viewModel.CommitPendingStateAsync(CancellationToken.None);
        using UniversalNanoBananaPanelViewModel restartedViewModel = CreateViewModel(
            generationPanelStateService: stateService);
        await restartedViewModel.RestoreStateAsync(CancellationToken.None);

        restartedViewModel.SelectedModel?.Id.Should().Be(modelId);
        restartedViewModel.SelectedComplexityOption?.Value.Should().Be("High");
    }

    [Fact]
    public void ResetComplexityCommand_WithChangedComplexity_RestoresMetadataDefault()
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2-6-sunburst");
        viewModel.SelectedComplexity = "High";

        viewModel.ResetComplexityCommand.Execute(null);

        viewModel.SelectedComplexity.Should().Be("Medium");
        viewModel.SelectedComplexityOption?.Value.Should().Be("Medium");
    }

    [Theory]
    [InlineData("auto,medium,low", "Medium")]
    [InlineData("auto,xhigh,high,low", "Xhigh")]
    [InlineData("auto,high,max,medium", "Max")]
    public void SelectedModel_WithUnorderedQualityLevels_SelectsHighestSupportedQuality(
        string allowedQualities, string expectedQuality)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, "openrouter-gpt-image-2");
        IReadOnlyList<GenerationModelParameterMetadataDto> parameters = model.Parameters
            ?? throw new InvalidOperationException("The test model requires quality metadata.");

        viewModel.SelectedModel = model with
        {
            Parameters = parameters.Select(parameter => parameter.Name == GenerationParameterNames.Quality
                ? parameter with
                {
                    AllowedValues = allowedQualities.Split(',').Select(quality =>
                        JsonSerializer.SerializeToElement(quality)).ToArray()
                }
                : parameter).ToArray()
        };

        viewModel.QualityLevels.Select(level => level.Value).Should().NotContain("Auto");
        viewModel.SelectedQualityOption?.Value.Should().Be(expectedQuality);
    }

    [Theory]
    [InlineData(GenerationProviderIds.Google, GenerationProviderModelIds.GptImage2)]
    [InlineData(GenerationProviderIds.OpenRouter, "other/image-model")]
    public void SelectedModel_OutsideGptImageProviders_PreservesAutomaticQuality(
        string provider, string providerModelId)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        ImageModelOption model = GetModel(viewModel, "openrouter-gpt-image-2");

        viewModel.SelectedModel = model with { Provider = provider, ProviderModelId = providerModelId };

        viewModel.QualityLevels.Select(level => level.Value).Should().Contain("Auto");
        viewModel.SelectedQualityOption?.Value.Should().Be("Auto");
    }

    [Theory]
    [InlineData(null, "openrouter-gpt-image-2", true, true)]
    [InlineData(null, "openrouter-gpt-image-2-5-sunburst", true, true)]
    [InlineData(null, "openrouter-gpt-image-2-5-flare", true, true)]
    [InlineData("openrouter-nano-banana-2-1", "openrouter-gpt-image-2", true, true)]
    [InlineData("openrouter-nano-banana-2-1", "openrouter-gpt-image-2-5-sunburst", true, true)]
    [InlineData("openrouter-nano-banana-2-1", "openrouter-gpt-image-2-5-flare", true, true)]
    [InlineData("openrouter-gpt-image-2", "openrouter-nano-banana-2-1", false, false)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "openrouter-nano-banana-2-1", false, false)]
    [InlineData("openrouter-gpt-image-2-5-flare", "openrouter-nano-banana-2-1", false, false)]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "nano-banana-pro", false, true)]
    public void SelectedModel_WhenGenerationOptionsChange_NotifiesWithCurrentModelCapabilities(
        string? previousModelId,
        string modelId,
        bool expectedSupportsQuality,
        bool expectedSupportsGenerationOptions)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        viewModel.SelectedModel = previousModelId is null
            ? null
            : GetModel(viewModel, previousModelId);
        List<bool> qualityNotifications = [];
        List<bool> generationOptionsNotifications = [];
        viewModel.PropertyChanged += (_, args) =>
        {
            if (string.Equals(
                    args.PropertyName,
                    nameof(UniversalNanoBananaPanelViewModel.SupportsQuality),
                    StringComparison.Ordinal))
            {
                qualityNotifications.Add(viewModel.SupportsQuality);
            }

            if (string.Equals(
                    args.PropertyName,
                    nameof(UniversalNanoBananaPanelViewModel.SupportsGenerationOptions),
                    StringComparison.Ordinal))
            {
                generationOptionsNotifications.Add(viewModel.SupportsGenerationOptions);
            }
        };

        viewModel.SelectedModel = GetModel(viewModel, modelId);

        qualityNotifications.Should().NotBeEmpty()
            .And.OnlyContain(value => value == expectedSupportsQuality);
        generationOptionsNotifications.Should().NotBeEmpty()
            .And.OnlyContain(value => value == expectedSupportsGenerationOptions);
    }

    [Theory]
    [InlineData("Xhigh")]
    [InlineData("Max")]
    public async Task RestoreStateAsync_WhenNanoBananaWasSelected_PreservesRememberedGptImageQuality(
        string quality)
    {
        RecordingGenerationPanelStateService stateService = new()
        {
            PersistsSavedState = true
        };
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2-5-sunburst");
        viewModel.SelectedQuality = quality;
        viewModel.SelectedModel = GetModel(viewModel, ApiModelMetadataTestCatalog.OpenRouterNanoBanana21ModelId);
        await viewModel.CommitPendingStateAsync(CancellationToken.None);
        using UniversalNanoBananaPanelViewModel restartedViewModel = CreateViewModel(
            generationPanelStateService: stateService);

        await restartedViewModel.RestoreStateAsync(CancellationToken.None);
        restartedViewModel.SelectedModel = GetModel(restartedViewModel, "openrouter-gpt-image-2-5-flare");

        restartedViewModel.SelectedQuality.Should().Be(quality);
        restartedViewModel.SelectedQualityOption?.Value.Should().Be(quality);
    }

    [Theory]
    [InlineData("Xhigh")]
    [InlineData("Max")]
    public void SelectedModel_WhenSwitchingToGptImage2WithUnsupportedQuality_ResetsToDefault(
        string quality)
    {
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2-5-sunburst");
        viewModel.SelectedQuality = quality;

        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2");

        viewModel.SelectedQuality.Should().Be("High");
        viewModel.SelectedQualityOption?.Value.Should().Be("High");
    }

    [Theory]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Xhigh")]
    [InlineData("openrouter-gpt-image-2-5-sunburst", "Max")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Xhigh")]
    [InlineData("openrouter-gpt-image-2-5-flare", "Max")]
    public async Task GenerateCommand_WithGptImage25Quality_PassesSelectedQualityToRequest(
        string modelId,
        string quality)
    {
        CapturingGenerationRunDispatcher dispatcher = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(dispatcher: dispatcher);
        viewModel.SelectedModel = GetModel(viewModel, modelId);
        viewModel.SelectedQualityOption = viewModel.QualityLevels.Single(level => level.Value == quality);
        viewModel.Prompt = "Create a landscape";

        await viewModel.GenerateCommand.ExecuteAsync(null);

        GenerationRunRequest request = dispatcher.CapturedRequest
            ?? throw new InvalidOperationException("Generation run request should be captured.");
        request.Request.ModelId.Should().Be(modelId);
        request.Request.Quality.Should().Be(quality.ToLowerInvariant());
    }

    [Fact]
    public void SelectedModel_WhenChangedAfterCompatibilityReset_SavesActualPanelState()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["16:9"],
            ["2K"],
            [4],
            ["1:1"],
            ["1K"],
            [1],
            stateService);
        ImageModelOption secondModel = GetSecondCompatibilityModel(viewModel);
        stateService.SavedStates.Clear();

        viewModel.SelectedModel = secondModel;

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.SelectedModelId.Should().Be(secondModel.Id);
        savedState.AspectRatio.Should().Be("1:1");
        savedState.Resolution.Should().Be("1K");
        savedState.GenerationCount.Should().Be(1);
    }

    [Fact]
    public void SelectedModel_WhenBindingsClearUnsupportedValuesAfterItemsSourceRefresh_ResetsFromPreviousValuesAndRaisesSelectionResetNotifications()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["16:9"],
            ["2K"],
            [4],
            ["1:1"],
            ["1K"],
            [1]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            SimulateBindingsClearingSelectionsAfterOptionSourcesRefresh);

        viewModel.SelectedAspectRatio.Should().Be("1:1");
        viewModel.SelectedResolution.Should().Be("1K");
        viewModel.GenerationCount.Should().Be(1);
        resetRecorder.AssertCounts(1, 1, 1);
    }

    [Fact]
    public void SelectedModel_WhenBindingsClearSupportedValuesAfterItemsSourceRefresh_RestoresPreviousValuesWithoutSelectionResetNotifications()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateCompatibilityViewModel(
            ["16:9"],
            ["2K"],
            [4],
            ["16:9", "1:1"],
            ["2K", "1K"],
            [4, 1]);
        SelectionValueResetRecorder resetRecorder = SwitchToSecondCompatibilityModel(
            viewModel,
            SimulateBindingsClearingSelectionsAfterOptionSourcesRefresh);

        viewModel.SelectedAspectRatio.Should().Be("16:9");
        viewModel.SelectedResolution.Should().Be("2K");
        viewModel.GenerationCount.Should().Be(4);
        resetRecorder.AssertCounts(0, 0, 0);
    }

    [Fact]
    public void SelectedResolution_WhenChanged_SavesPanelState()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        string resolution = GetSelectedModel(viewModel).Resolutions.Last();

        viewModel.SelectedResolution = resolution;

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.Resolution.Should().Be(resolution);
    }

    [Fact]
    public void Temperature_WhenChanged_SavesPanelState()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);

        viewModel.Temperature = 1.7d;

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.Temperature.Should().Be(1.7d);
    }

    [Fact]
    public void SelectedThinkingLevel_WhenChanged_SavesPanelState()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        GenerationModelThinkingLevelMetadataDto highLevel = viewModel.ThinkingLevels
            .Single(level => level.Value == "high");

        viewModel.SelectedThinkingLevel = highLevel;

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.ThinkingLevel.Should().Be("high");
    }

    [Theory]
    [InlineData("nano-banana-2")]
    [InlineData("openrouter-nano-banana-3")]
    public void ResetThinkingLevelCommand_WithChangedLevel_RestoresApiDefaultAndSavesPanelState(string modelId)
    {
        RecordingGenerationPanelStateService stateService = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        viewModel.SelectedModel = GetModel(viewModel, modelId);
        GenerationModelThinkingMetadataDto thinking = GetSelectedModel(viewModel).Thinking
            ?? throw new InvalidOperationException("Selected model must support thinking levels.");
        viewModel.SelectedThinkingLevel = viewModel.ThinkingLevels.First(level => level.Value != thinking.Default);
        stateService.SavedStates.Clear();

        viewModel.ResetThinkingLevelCommand.Execute(null);

        viewModel.SelectedThinkingLevel?.Value.Should().Be(thinking.Default);
        stateService.SavedStates.Should()
            .ContainSingle()
            .Which.ThinkingLevel.Should().Be(thinking.Default);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("high")]
    [InlineData("medium")]
    public void ResetQualityCommand_WithChangedQuality_RestoresMaximumAndSavesOnlyQuality(
        string defaultQuality)
    {
        RecordingGenerationPanelStateService stateService = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        ImageModelOption model = GetModel(viewModel, "openrouter-gpt-image-2-5-sunburst");
        IReadOnlyList<GenerationModelParameterMetadataDto> parameters = model.Parameters
            ?? throw new InvalidOperationException("The test model requires quality metadata.");
        viewModel.SelectedModel = model with
        {
            Parameters = parameters.Select(parameter => parameter.Name == GenerationParameterNames.Quality
                ? parameter with { DefaultValue = JsonSerializer.SerializeToElement(defaultQuality) }
                : parameter).ToArray()
        };
        viewModel.SelectedQuality = "Low";
        string aspectRatio = viewModel.SelectedAspectRatio;
        string resolution = viewModel.SelectedResolution;
        int generationCount = viewModel.GenerationCount;
        stateService.SavedStates.Clear();

        viewModel.ResetQualityCommand.Execute(null);

        viewModel.SelectedQuality.Should().Be("Max");
        viewModel.SelectedQualityOption?.Value.Should().Be("Max");
        viewModel.SelectedAspectRatio.Should().Be(aspectRatio);
        viewModel.SelectedResolution.Should().Be(resolution);
        viewModel.GenerationCount.Should().Be(generationCount);
        stateService.SavedStates.Should().ContainSingle().Which.Quality.Should().Be("max");
    }

    [Fact]
    public void ResetQualityCommand_WhenModelDoesNotSupportQuality_PreservesRememberedValue()
    {
        RecordingGenerationPanelStateService stateService = new();
        using UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        viewModel.SelectedModel = GetModel(viewModel, "openrouter-gpt-image-2-5-sunburst");
        viewModel.SelectedQuality = "Max";
        viewModel.SelectedModel = GetModel(viewModel, ApiModelMetadataTestCatalog.OpenRouterNanoBanana21ModelId);
        stateService.SavedStates.Clear();

        viewModel.ResetQualityCommand.Execute(null);

        viewModel.SelectedQuality.Should().Be("Max");
        stateService.SavedStates.Should().BeEmpty();
    }

    [Fact]
    public void ResetTemperatureCommand_WithChangedTemperature_RestoresDefaultAndSavesPanelState()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        double defaultTemperature = GetSelectedModel(viewModel).Temperature.Default;
        viewModel.Temperature = 1.7d;
        stateService.SavedStates.Clear();

        viewModel.ResetTemperatureCommand.Execute(null);

        viewModel.Temperature.Should().Be(defaultTemperature);
        stateService.SavedStates.Should()
            .ContainSingle()
            .Which.Temperature.Should().Be(defaultTemperature);
    }

    [Fact]
    public async Task AttachImagesCommand_WithValidImage_SavesAttachmentAndPanelState()
    {
        AttachmentPersistenceTestContext context = CreateAttachmentPersistenceTestContext();

        await AttachImageAsync(context.ViewModel, "attachment.png");

        context.AttachmentStore.SaveCallCount.Should().Be(1);
        GenerationPanelState savedState = context.StateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.Attachments.Should().ContainSingle()
            .Which.FileName.Should().Be("attachment.png");
    }

    [Fact]
    public async Task RemoveAttachmentCommand_WithExistingAttachment_SavesPanelState()
    {
        AttachmentPersistenceTestContext context = CreateAttachmentPersistenceTestContext();
        AttachedImageViewModel attachedImage = await AttachImageAsync(context.ViewModel, "attachment.png");

        await context.ViewModel.RemoveAttachmentCommand.ExecuteAsync(attachedImage);

        context.AttachmentStore.DeleteCallCount.Should().Be(1);
        context.StateService.SavedStates.Should().HaveCount(2);
        context.StateService.SavedStates.Last().Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task OpenAttachmentCommand_WithExistingAttachment_OpensViewerWithAttachedImageSource()
    {
        RecordingImageViewerService imageViewerService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            imageViewerService: imageViewerService);
        AttachedImageViewModel attachedImage = await AttachImageAsync(viewModel, "attachment.png");

        await viewModel.OpenAttachmentCommand.ExecuteAsync(attachedImage);

        GalleryImageViewerRequest request = imageViewerService.LastRequest
            ?? throw new InvalidOperationException("Image viewer request should be captured.");
        request.SelectedItemId.Should().Be(attachedImage.Id);
        GalleryImageViewerItem item = request.ItemsSource.GetItems().Should()
            .ContainSingle()
            .Subject;
        item.Id.Should().Be(attachedImage.Id);
        GalleryAttachedImageViewerSource source = item.Source.Should()
            .BeOfType<GalleryAttachedImageViewerSource>()
            .Which;
        source.PanelId.Should().Be(viewModel.PanelId);
        source.Attachment.Should().BeSameAs(attachedImage.State);
        source.Attachment.FileName.Should().Be("attachment.png");
    }

    [Fact]
    public async Task OpenAttachmentCommand_AfterAttachmentAdded_ViewerItemsSourceReturnsCurrentAttachments()
    {
        RecordingImageViewerService imageViewerService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            imageViewerService: imageViewerService);
        AttachedImageViewModel attachedImage = await AttachImageAsync(viewModel, "first.png");
        await viewModel.OpenAttachmentCommand.ExecuteAsync(attachedImage);
        GalleryImageViewerRequest request = imageViewerService.LastRequest
            ?? throw new InvalidOperationException("Image viewer request should be captured.");

        await AttachImageAsync(viewModel, "second.png");

        IReadOnlyList<string> expectedFileNames = viewModel.AttachedImages
            .Select(image => image.FileName)
            .ToList();
        request.ItemsSource.GetItems()
            .Select(GetAttachedSourceFileName)
            .Should()
            .Equal(expectedFileNames);
    }

    [Fact]
    public async Task OpenAttachmentCommand_WhileAnotherAttachmentIsPreparing_ViewerContainsOnlyReadyAttachments()
    {
        AttachedImageDto readyImageDto = CreateAttachedImage("ready.png");
        AttachedImageDto pendingImageDto = CreateAttachedImage("pending.png");
        ControlledAttachedImagePreparationService preparationService = new(
            [readyImageDto.FileName, pendingImageDto.FileName]);
        RecordingImageViewerService imageViewerService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            imageViewerService: imageViewerService,
            attachmentPreparationService: preparationService);
        Task readyAttaching = viewModel.AttachImagesCommand.ExecuteAsync(
            [readyImageDto]);
        await preparationService.WaitUntilStartedAsync(readyImageDto.FileName);
        preparationService.Complete(readyImageDto);
        await readyAttaching;
        AttachedImageViewModel readyImage = viewModel.AttachedImages.Single();
        Task pendingAttaching = viewModel.AttachImagesCommand.ExecuteAsync(
            [pendingImageDto]);
        await preparationService.WaitUntilStartedAsync(pendingImageDto.FileName);
        AttachedImageViewModel pendingImage = viewModel.AttachedImages
            .Single(image => !image.IsReady);

        await viewModel.OpenAttachmentCommand.ExecuteAsync(readyImage);

        GalleryImageViewerRequest request = imageViewerService.LastRequest
            ?? throw new InvalidOperationException("Image viewer request should be captured.");
        GalleryImageViewerItem viewerItem = request.ItemsSource
            .GetItems()
            .Should()
            .ContainSingle()
            .Subject;
        viewerItem.Id.Should().Be(readyImage.Id);
        GetAttachedSourceFileName(viewerItem).Should().Be(readyImageDto.FileName);
        viewModel.ErrorMessage.Should().BeNull();

        await viewModel.RemoveAttachmentCommand.ExecuteAsync(pendingImage);
        await pendingAttaching;
    }

    [Fact]
    public void PricePreview_WhenGenerationCountChanges_UpdatesGenerateButtonText()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        string initialText = viewModel.GenerateButtonText;

        viewModel.GenerationCount = 2;

        viewModel.GenerateButtonText.Should().NotBe(initialText);
        viewModel.GenerateButtonText.Should().Contain("USD");
    }

    [Fact]
    public async Task CommitPromptCommand_AfterPromptChanges_SavesPromptOnce()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);

        viewModel.Prompt = "first";
        viewModel.Prompt = "second";

        stateService.SavedStates.Should().BeEmpty();

        await viewModel.CommitPromptCommand.ExecuteAsync(null);

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.Prompt.Should().Be("second");

        await Task.Delay(TimeSpan.FromMilliseconds(PromptDelayedSaveSettleMilliseconds));

        stateService.SavedStates.Should().ContainSingle();
    }

    [Fact]
    public async Task CommitPromptCommand_WithEmptyPrompt_SavesExplicitEmptyPrompt()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);

        viewModel.Prompt = "temporary";
        viewModel.Prompt = string.Empty;

        await viewModel.CommitPromptCommand.ExecuteAsync(null);

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.Prompt.Should().BeEmpty();
    }

    [Fact]
    public async Task PromptChanged_AfterPause_SavesPromptOnce()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);

        viewModel.Prompt = "first";
        viewModel.Prompt = "second";

        stateService.SavedStates.Should().BeEmpty();

        await AsyncTestWaiter.WaitForConditionAsync(
            () => stateService.SavedStates.Count == 1,
            CancellationToken.None);

        GenerationPanelState savedState = stateService.SavedStates
            .Should()
            .ContainSingle()
            .Subject;
        savedState.Prompt.Should().Be("second");
    }

    [Fact]
    public async Task CommitPendingStateAsync_WithPromptDelayPending_SavesCurrentPrompt()
    {
        RecordingGenerationPanelStateService stateService = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService);
        IAppStateGenerationPanelFlushTarget flushTarget = viewModel;

        viewModel.Prompt = "pending prompt";

        stateService.SavedStates.Should().BeEmpty();

        await flushTarget.CommitPendingStateAsync(CancellationToken.None);

        GenerationPanelState savedState = stateService.SavedStates.Should()
            .ContainSingle()
            .Subject;
        savedState.Prompt.Should().Be("pending prompt");

        await Task.Delay(TimeSpan.FromMilliseconds(PromptDelayedSaveSettleMilliseconds));

        stateService.SavedStates.Should().ContainSingle();
    }

    [Fact]
    public async Task PricePreview_WhenAttachmentAdded_IncreasesEstimatedPrice()
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();
        decimal initialPrice = viewModel.Quote.EstimatedPrice;

        await AttachValidImagesAsync(viewModel, 1);

        viewModel.Quote.EstimatedPrice.Should().BeGreaterThan(initialPrice);
    }

    internal static UniversalNanoBananaPanelViewModel CreateViewModel(
        IImageGenerationApiClient? apiClient = null,
        IGenerationLifecycleEventHub? lifecycleEventHub = null,
        ISecretStore? secretStore = null,
        IGenerationModelCatalogApiClient? catalogApiClient = null,
        IImageModelOptionCatalog? imageModelOptionCatalog = null,
        IViewModelErrorHandler? errorHandler = null,
        IGenerationRunDispatcher? dispatcher = null,
        IGenerationPanelStateService? generationPanelStateService = null,
        IPanelAttachmentStore? attachmentStore = null,
        IImageViewerService? imageViewerService = null,
        IAttachedImagePreparationService? attachmentPreparationService = null,
        IApiEndpointService? apiEndpointService = null,
        IUiThreadDispatcher? uiThreadDispatcher = null,
        bool initializeCatalog = true,
        LocalCodexSettings? localCodexSettings = null,
        ILocalizationTextProvider? textProvider = null,
        GenerationModelVisibilityService? visibility = null)
    {
        ILocalizationTextProvider localization = textProvider ?? TestLocalizationTextProvider.Default;
        IImageGenerationApiClient generationApiClient = apiClient ?? new SuccessfulImageGenerationApiClient();
        IGenerationLifecycleEventHub generationLifecycleEventHub =
            lifecycleEventHub ?? new TestGenerationLifecycleEventHub();
        INanoBanana2AttachmentValidator attachmentValidator = CreateAttachmentValidator();
        IViewModelErrorHandler viewModelErrorHandler = errorHandler ?? new TestViewModelErrorHandler();
        IGenerationRunDispatcher generationRunDispatcher = dispatcher
            ?? GenerationRunDispatcherTestFactory.Create(
                generationApiClient,
                generationLifecycleEventHub);

        UniversalNanoBananaPanelViewModel viewModel = new(
            new EmptyFilePickerService(),
            TestApiConfiguration.CreateCredentialResolver(
                secretStore ?? new RecordingSecretStore(TestGenerationCredentials.ProviderCredential)),
            catalogApiClient ?? new SuccessfulGenerationModelCatalogApiClient(),
            imageModelOptionCatalog ?? CreateImageModelOptionCatalog(initializeCatalog),
            apiEndpointService ?? TestApiEndpointServiceFactory.Create(),
            uiThreadDispatcher ?? new ImmediateUiThreadDispatcher(),
            new UniversalNanoBananaPanelModelScope(visibility, localCodexSettings),
            new NanoBanana2AttachmentsViewModel(
                attachmentValidator,
                attachmentPreparationService ?? new PassThroughAttachedImagePreparationService(),
                attachmentStore ?? new InMemoryPanelAttachmentStore()),
            new NanoBanana2GenerationRunner(
                new NanoBanana2GenerationRequestBuilder(),
                generationRunDispatcher),
            generationPanelStateService ?? new RecordingGenerationPanelStateService(),
            imageViewerService ?? new RecordingImageViewerService(),
            new RecordingPromptTextSizeController(),
            new NanoBanana2QuoteViewModel(
                new GenerationPricePreviewEstimator(),
                new NanoBanana2PanelTextFormatter(
                    localization)),
            new WeakReferenceMessenger(),
            viewModelErrorHandler,
            localization,
            new NanoBanana2PanelTextFormatter(
                localization),
            TestApiConfiguration.CreateStateWritePolicy());

        return viewModel;
    }

    private static void SimulateBindingsClearingSelectionsAfterOptionSourcesRefresh(
        UniversalNanoBananaPanelViewModel viewModel)
    {
        viewModel.PropertyChanged += (_, args) =>
        {
            if (string.Equals(
                    args.PropertyName,
                    nameof(UniversalNanoBananaPanelViewModel.AspectRatios),
                    StringComparison.Ordinal))
            {
                viewModel.SelectedAspectRatio = string.Empty;
            }

            if (string.Equals(
                    args.PropertyName,
                    nameof(UniversalNanoBananaPanelViewModel.Resolutions),
                    StringComparison.Ordinal))
            {
                viewModel.SelectedResolution = string.Empty;
            }

            if (string.Equals(
                    args.PropertyName,
                    nameof(UniversalNanoBananaPanelViewModel.GenerationCounts),
                    StringComparison.Ordinal))
            {
                viewModel.GenerationCount = 0;
            }
        };
    }

    private static UniversalNanoBananaPanelViewModel CreateCompatibilityViewModel(
        IReadOnlyList<string> firstAspectRatios,
        IReadOnlyList<string> firstResolutions,
        IReadOnlyList<int> firstGenerationCounts,
        IReadOnlyList<string> secondAspectRatios,
        IReadOnlyList<string> secondResolutions,
        IReadOnlyList<int> secondGenerationCounts,
        IGenerationPanelStateService? generationPanelStateService = null)
    {
        GenerationModelCatalogDto catalog = CreateCompatibilityCatalog(
            firstAspectRatios,
            firstResolutions,
            firstGenerationCounts,
            secondAspectRatios,
            secondResolutions,
            secondGenerationCounts);

        return CreateViewModel(
            imageModelOptionCatalog: CreateImageModelOptionCatalog(catalog),
            generationPanelStateService: generationPanelStateService);
    }

    private static AttachmentPersistenceTestContext CreateAttachmentPersistenceTestContext()
    {
        RecordingGenerationPanelStateService stateService = new();
        RecordingPanelAttachmentStore attachmentStore = new();
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel(
            generationPanelStateService: stateService,
            attachmentStore: attachmentStore);

        return new AttachmentPersistenceTestContext(viewModel, stateService, attachmentStore);
    }

    private static RecordingGenerationPanelStateService CreateStateService(
        GenerationModelMetadataDto metadata,
        string aspectRatio,
        string resolution,
        int generationCount,
        string prompt,
        double? temperature = null)
    {
        return new RecordingGenerationPanelStateService
        {
            StateToLoad = new GenerationPanelState
            {
                PanelId = GenerationPanelIds.NanoBanana,
                SelectedModelId = metadata.Id,
                AspectRatio = aspectRatio,
                Resolution = resolution,
                Temperature = temperature,
                GenerationCount = generationCount,
                Prompt = prompt
            }
        };
    }

    private static INanoBanana2AttachmentValidator CreateAttachmentValidator()
    {
        return new NanoBanana2AttachmentValidator(new AttachedImageSignatureValidator());
    }

    private static void SetApiBaseAddress(
        IApiEndpointService endpointService,
        string value)
    {
        ApiBaseAddress.TryCreate(value, out ApiBaseAddress? baseAddress).Should().BeTrue();
        endpointService.SetBaseAddress(baseAddress
            ?? throw new InvalidOperationException("API base address is required."));
    }

    private static IImageModelOptionCatalog CreateImageModelOptionCatalog(bool initializeCatalog)
    {
        ImageModelOptionCatalog catalog = new();

        if (initializeCatalog)
        {
            catalog.Initialize(ApiModelMetadataTestCatalog.LoadCatalog());
        }

        return catalog;
    }

    private static IImageModelOptionCatalog CreateImageModelOptionCatalog(GenerationModelCatalogDto catalogDto)
    {
        ImageModelOptionCatalog catalog = new();
        catalog.Initialize(catalogDto);

        return catalog;
    }

    private static GenerationModelCatalogDto CreateTestModelCatalog()
    {
        return TestGenerationModelCatalogAugmenter.AddTestModelIfEnabled(
            ApiModelMetadataTestCatalog.LoadCatalog(),
            TestGenerationTestOptions.Create(enabled: true),
            TestGenerationTestOptions.CreateModelMetadata());
    }

    private static AttachedImageDto CreateAttachedImage(string fileName)
    {
        return new AttachedImageDto(fileName, GenerationImageContentTypes.Png, PngBytes);
    }

    private static AttachedImageDto CreateLargeAttachedImage(string fileName, int length)
    {
        byte[] content = new byte[length];
        PngBytes.CopyTo(content, 0);

        return new AttachedImageDto(fileName, GenerationImageContentTypes.Png, content);
    }

    private static string GetAttachedSourceFileName(GalleryImageViewerItem item)
    {
        item.Source.Should().BeOfType<GalleryAttachedImageViewerSource>();

        return ((GalleryAttachedImageViewerSource)item.Source).Attachment.FileName;
    }

    private static IReadOnlyList<AttachedImageDto> CreateAttachedImagesWithNull()
    {
        IReadOnlyList<AttachedImageDto>? images = JsonSerializer.Deserialize<IReadOnlyList<AttachedImageDto>>(
            "[null]",
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        return images ?? throw new InvalidOperationException("Attached images test payload must be deserialized.");
    }

    private static GenerationModelCatalogDto CreateCatalogWithOtherModel()
    {
        return new GenerationModelCatalogDto(
        [
            new(
                    "other-model",
                    "Other Model",
                    GenerationProviderIds.Google,
                    "provider-other-model",
                    "other-panel",
                    1000,
                    500,
                    100,
                    [new GenerationModelOptionMetadataDto(
                        GenerationAspectRatios.Auto,
                        GenerationLocalizationKeys.OptionsAuto)],
                    ["1k"],
                    [1],
                    new GenerationModelTemperatureMetadataDto(0.1d, 2d, 1d, 0.1d),
                    new GenerationModelAttachmentMetadataDto(
                        1,
                        1024,
                        2048,
                        [GenerationImageContentTypes.Png]),
                    GenerationModelPricingMetadataTestFactory.CreateCatalogPricing(
                        new Dictionary<string, int>
                        {
                            ["1k"] = 1120
                        }))
        ]);
    }

    private static GenerationModelCatalogDto CreateCompatibilityCatalog(
        IReadOnlyList<string> firstAspectRatios,
        IReadOnlyList<string> firstResolutions,
        IReadOnlyList<int> firstGenerationCounts,
        IReadOnlyList<string> secondAspectRatios,
        IReadOnlyList<string> secondResolutions,
        IReadOnlyList<int> secondGenerationCounts)
    {
        return new GenerationModelCatalogDto(
        [
            CreateCompatibilityModelMetadata(
                    "compat-model-a",
                    "A Compatibility Model",
                    firstAspectRatios,
                    firstResolutions,
                    firstGenerationCounts),
                CreateCompatibilityModelMetadata(
                    "compat-model-b",
                    "B Compatibility Model",
                    secondAspectRatios,
                    secondResolutions,
                    secondGenerationCounts)
        ]);
    }

    private static GenerationModelMetadataDto CreateCompatibilityModelMetadata(
        string id,
        string displayName,
        IReadOnlyList<string> aspectRatios,
        IReadOnlyList<string> resolutions,
        IReadOnlyList<int> generationCounts)
    {
        return new GenerationModelMetadataDto(
            id,
            displayName,
            GenerationProviderIds.Google,
            string.Concat(id, "-provider"),
            GenerationPanelIds.NanoBanana,
            1000,
            500,
            1000,
            aspectRatios
                .Select(aspectRatio => new GenerationModelOptionMetadataDto(aspectRatio))
                .ToList(),
            resolutions,
            generationCounts,
            new GenerationModelTemperatureMetadataDto(0.1d, 2d, 1d, 0.1d),
            new GenerationModelAttachmentMetadataDto(
                1,
                1024,
                2048,
                [GenerationImageContentTypes.Png]),
            CreateCompatibilityPricing(resolutions));
    }

    private static GenerationModelPricingMetadataDto CreateCompatibilityPricing(
        IReadOnlyList<string> resolutions)
    {
        Dictionary<string, int> outputImageTokensByResolution =
            new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (string resolution in resolutions)
        {
            outputImageTokensByResolution[resolution] = 1120;
        }

        return GenerationModelPricingMetadataTestFactory.CreateCatalogPricing(
            outputImageTokensByResolution);
    }

    private static GenerationModelCatalogDto CreateSmallLimitCatalog()
    {
        GenerationModelMetadataDto metadata = ApiModelMetadataTestCatalog.LoadNanoBanana2Metadata();

        return new GenerationModelCatalogDto(
        [
            metadata with
                {
                    Attachments = new GenerationModelAttachmentMetadataDto(
                        10,
                        1024,
                        4096,
                        metadata.Attachments.SupportedContentTypes)
                }
        ]);
    }

    private static async Task FillAttachedImagesToLimitAsync(UniversalNanoBananaPanelViewModel viewModel)
    {
        await AttachValidImagesAsync(viewModel, GetSelectedModel(viewModel).MaxAttachedImages);
    }

    private static ImageModelOption GetModel(
        UniversalNanoBananaPanelViewModel viewModel,
        string modelId)
    {
        return viewModel.AvailableModels.Single(model =>
            string.Equals(model.Id, modelId, StringComparison.Ordinal));
    }

    private static ImageModelOption GetSecondCompatibilityModel(UniversalNanoBananaPanelViewModel viewModel)
    {
        return GetModel(viewModel, "compat-model-b");
    }

    private static SelectionValueResetRecorder SwitchToSecondCompatibilityModel(
        UniversalNanoBananaPanelViewModel viewModel,
        Action<UniversalNanoBananaPanelViewModel> configureFirstModel)
    {
        SelectionValueResetRecorder resetRecorder = new(viewModel);
        configureFirstModel(viewModel);
        viewModel.SelectedModel = GetSecondCompatibilityModel(viewModel);

        return resetRecorder;
    }

    private static async Task AttachValidImagesAsync(UniversalNanoBananaPanelViewModel viewModel, int count)
    {
        IReadOnlyList<AttachedImageDto> images = Enumerable
            .Range(0, count)
            .Select(index => CreateAttachedImage($"image-{index}.png"))
            .ToList();

        await viewModel.AttachImagesCommand.ExecuteAsync(images);
    }

    private static async Task<AttachedImageViewModel> AttachImageAsync(
        UniversalNanoBananaPanelViewModel viewModel,
        string fileName)
    {
        IReadOnlyList<AttachedImageDto> images = [CreateAttachedImage(fileName)];

        await viewModel.AttachImagesCommand.ExecuteAsync(images);

        return viewModel.AttachedImages.Single(image =>
            string.Equals(image.FileName, fileName, StringComparison.Ordinal));
    }

    private static async Task AssertImageAttachmentRejectedAsync(IReadOnlyList<AttachedImageDto> images)
    {
        UniversalNanoBananaPanelViewModel viewModel = CreateViewModel();

        await viewModel.AttachImagesCommand.ExecuteAsync(images);

        viewModel.AttachedImages.Should().BeEmpty();
        viewModel.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Attachments.Failed));
    }

    private sealed class SelectionValueResetRecorder
    {
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        public SelectionValueResetRecorder(UniversalNanoBananaPanelViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);

            viewModel.SelectionValueReset += OnSelectionValueReset;
        }

        public int CountFor(string propertyName)
        {
            return _counts.GetValueOrDefault(propertyName);
        }

        public void AssertCounts(
            int aspectRatioCount,
            int resolutionCount,
            int generationCount)
        {
            CountFor(nameof(UniversalNanoBananaPanelViewModel.SelectedAspectRatio)).Should()
                .Be(aspectRatioCount);
            CountFor(nameof(UniversalNanoBananaPanelViewModel.SelectedResolution)).Should()
                .Be(resolutionCount);
            CountFor(nameof(UniversalNanoBananaPanelViewModel.GenerationCount)).Should()
                .Be(generationCount);
        }

        private void OnSelectionValueReset(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName))
            {
                return;
            }

            _counts[e.PropertyName] = CountFor(e.PropertyName) + 1;
        }
    }

    private sealed class RecordingGenerationPanelStateService : IGenerationPanelStateService
    {
        public List<GenerationPanelState> SavedStates { get; } = [];
        public int LoadCallCount { get; private set; }
        public bool PersistsSavedState { get; init; }
        public GenerationPanelState StateToLoad { get; set; } = new()
        {
            PanelId = GenerationPanelIds.NanoBanana
        };

        public Task<GenerationPanelState> LoadAsync(string panelId, CancellationToken ct)
        {
            LoadCallCount++;

            return Task.FromResult(StateToLoad);
        }

        public Task SaveAsync(string panelId, GenerationPanelState state, CancellationToken ct)
        {
            SavedStates.Add(state);

            if (PersistsSavedState)
            {
                StateToLoad = state;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingGenerationPanelStateService : IGenerationPanelStateService
    {
        private readonly string _message;

        public ThrowingGenerationPanelStateService(string message)
        {
            _message = message;
        }

        public Task<GenerationPanelState> LoadAsync(string panelId, CancellationToken ct)
        {
            throw new InvalidOperationException(_message);
        }

        public Task SaveAsync(string panelId, GenerationPanelState state, CancellationToken ct)
        {
            throw new NotSupportedException("State saving is not used by this test.");
        }
    }

    private abstract class PanelAttachmentStoreBase : IPanelAttachmentStore
    {
        private readonly Dictionary<string, AttachedImageDto> _images = new(StringComparer.Ordinal);

        public abstract PanelAttachmentState CreateState(AttachedImageDto image);

        public Task SaveAsync(
            string panelId,
            PanelAttachmentState attachment,
            AttachedImageDto image,
            CancellationToken ct)
        {
            OnSaving();
            _images[attachment.InternalFileName] = CreateStoredImage(attachment, image);

            return Task.CompletedTask;
        }

        public Task<AttachedImageDto?> LoadAsync(
            string panelId,
            PanelAttachmentState attachment,
            CancellationToken ct)
        {
            _images.TryGetValue(attachment.InternalFileName, out AttachedImageDto? image);

            return Task.FromResult(image);
        }

        public Task DeleteAsync(
            string panelId,
            PanelAttachmentState attachment,
            CancellationToken ct)
        {
            OnDeleting();
            _images.Remove(attachment.InternalFileName);

            return Task.CompletedTask;
        }

        protected virtual AttachedImageDto CreateStoredImage(
            PanelAttachmentState attachment,
            AttachedImageDto image)
        {
            return image;
        }

        protected virtual void OnSaving()
        {
        }

        protected virtual void OnDeleting()
        {
        }
    }

    private sealed class InMemoryPanelAttachmentStore : PanelAttachmentStoreBase
    {
        public override PanelAttachmentState CreateState(AttachedImageDto image)
        {
            string id = Guid.NewGuid().ToString("N");
            string internalFileName = string.Concat(id, ".managed");
            AttachedImageDto managedImage = new(
                Path.GetFileName(image.FileName),
                image.ContentType,
                image.Content);

            return new PanelAttachmentState
            {
                Id = id,
                FileName = managedImage.FileName,
                ContentType = managedImage.ContentType,
                SizeBytes = managedImage.Content.LongLength,
                InternalFileName = internalFileName
            };
        }

        protected override AttachedImageDto CreateStoredImage(
            PanelAttachmentState attachment,
            AttachedImageDto image)
        {
            return new AttachedImageDto(
                attachment.FileName,
                attachment.ContentType,
                image.Content);
        }
    }

    private sealed class RecordingPanelAttachmentStore : PanelAttachmentStoreBase
    {
        public int SaveCallCount { get; private set; }
        public int DeleteCallCount { get; private set; }

        private int _nextId;

        public override PanelAttachmentState CreateState(AttachedImageDto image)
        {
            _nextId++;
            string id = string.Concat("attachment-", _nextId.ToString("D2"));
            string internalFileName = string.Concat(id, ".png");

            return new PanelAttachmentState
            {
                Id = id,
                FileName = Path.GetFileName(image.FileName),
                ContentType = image.ContentType,
                SizeBytes = image.Content.LongLength,
                InternalFileName = internalFileName
            };
        }

        protected override void OnSaving()
        {
            SaveCallCount++;
        }

        protected override void OnDeleting()
        {
            DeleteCallCount++;
        }
    }

    private sealed class RecordingSecretStore : ISecretStore
    {
        private readonly string? _value;
        public int GetCallCount { get; private set; }
        public string? LastKey { get; private set; }

        public RecordingSecretStore(string? value)
        {
            _value = value;
        }

        public Task<string?> GetSecretAsync(string key, CancellationToken ct)
        {
            LastKey = key;
            GetCallCount++;

            return Task.FromResult(_value);
        }

        public Task SetSecretAsync(string key, string value, CancellationToken ct)
        {
            throw new NotSupportedException("Panel tests do not write secrets.");
        }
    }

    private sealed class AttachmentPersistenceTestContext
    {
        public UniversalNanoBananaPanelViewModel ViewModel { get; }
        public RecordingGenerationPanelStateService StateService { get; }
        public RecordingPanelAttachmentStore AttachmentStore { get; }

        public AttachmentPersistenceTestContext(
            UniversalNanoBananaPanelViewModel viewModel,
            RecordingGenerationPanelStateService stateService,
            RecordingPanelAttachmentStore attachmentStore)
        {
            ViewModel = viewModel;
            StateService = stateService;
            AttachmentStore = attachmentStore;
        }
    }

    private sealed class CapturingGenerationRunDispatcher : IGenerationRunDispatcher
    {
        public IReadOnlyList<GenerationRunRequest> CapturedRequests => _capturedRequests;
        public GenerationRunRequest? CapturedRequest => _capturedRequests.LastOrDefault();
        public CancellationToken CapturedCancellationToken { get; private set; }

        private readonly List<GenerationRunRequest> _capturedRequests = [];

        public Task EnqueueAsync(GenerationRunRequest request, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(request);

            _capturedRequests.Add(request);
            CapturedCancellationToken = ct;

            return Task.CompletedTask;
        }
    }

    private sealed class DelayedGenerationModelCatalogApiClient : IGenerationModelCatalogApiClient
    {
        private readonly TaskCompletionSource _requestReceived = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<GenerationModelCatalogDto> _response = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public Task RequestReceivedTask => _requestReceived.Task;

        public Task<GenerationModelCatalogDto> GetCatalogAsync(CancellationToken ct = default)
        {
            _requestReceived.TrySetResult();

            return _response.Task.WaitAsync(ct);
        }

        public void Complete()
        {
            _response.TrySetResult(ApiModelMetadataTestCatalog.LoadCatalog());
        }
    }

    private sealed class SuccessfulGenerationModelCatalogApiClient : IGenerationModelCatalogApiClient
    {
        public int CallCount { get; private set; }

        private readonly GenerationModelCatalogDto _catalog;

        public SuccessfulGenerationModelCatalogApiClient()
            : this(ApiModelMetadataTestCatalog.LoadCatalog())
        {
        }

        public SuccessfulGenerationModelCatalogApiClient(GenerationModelCatalogDto catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);

            _catalog = catalog;
        }

        public Task<GenerationModelCatalogDto> GetCatalogAsync(CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(_catalog);
        }
    }

    private sealed class SequencedGenerationModelCatalogApiClient : IGenerationModelCatalogApiClient
    {
        public int RequestCount
        {
            get
            {
                lock (_syncRoot)
                {
                    return _requestCount;
                }
            }
        }

        public int ReturnedResponseCount => Volatile.Read(ref _returnedResponseCount);

        private readonly object _syncRoot = new();
        private readonly TaskCompletionSource<GenerationModelCatalogDto>[] _responses =
        [
            new(
                TaskCreationOptions.RunContinuationsAsynchronously),
            new(
                TaskCreationOptions.RunContinuationsAsynchronously)
        ];
        private readonly List<CancellationToken> _requestCancellationTokens = [];
        private int _requestCount;
        private int _returnedResponseCount;

        public async Task<GenerationModelCatalogDto> GetCatalogAsync(
            CancellationToken ct = default)
        {
            Task<GenerationModelCatalogDto> responseTask;

            lock (_syncRoot)
            {
                if (_requestCount >= _responses.Length)
                {
                    throw new InvalidOperationException("Unexpected catalog request.");
                }

                responseTask = _responses[_requestCount].Task;
                _requestCancellationTokens.Add(ct);
                _requestCount++;
            }

            GenerationModelCatalogDto response = await responseTask;
            Interlocked.Increment(ref _returnedResponseCount);
            return response;
        }

        public CancellationToken GetRequestCancellationToken(int index)
        {
            lock (_syncRoot)
            {
                return _requestCancellationTokens[index];
            }
        }

        public void Complete(int index, GenerationModelCatalogDto catalog)
        {
            _responses[index].TrySetResult(catalog);
        }
    }

    private sealed class ThrowingGenerationModelCatalogApiClient : IGenerationModelCatalogApiClient
    {
        public Task<GenerationModelCatalogDto> GetCatalogAsync(CancellationToken ct = default)
        {
            throw new HttpRequestException("Catalog API failed.");
        }
    }
}

