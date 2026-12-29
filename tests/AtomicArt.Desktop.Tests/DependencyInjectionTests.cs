using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using FluentAssertions;
using Pica.Viewer.Services;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop;
using AtomicArt.Desktop.Controls.Gallery;
using AtomicArt.Desktop.Models;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Generation.State;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Services.State;
using AtomicArt.Desktop.Services.Windowing;
using AtomicArt.Desktop.Services.Windows;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.Services;
using AtomicArt.Desktop.Tests.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels;
using AtomicArt.Desktop.ViewModels.Dialogs;
using AtomicArt.Desktop.ViewModels.Dlss5;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Desktop.ViewModels.Settings;
using AtomicArt.Desktop.Views;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public void AddDesktopServices_WithDefaultCopyPixelsSetting_DisablesCompatibleCopyForAllEmbeddedViewers()
    {
        using ServiceProvider provider = CreateServiceProvider();

        IClipboardImageCopyOverride host = provider.GetRequiredService<IClipboardImageCopyOverride>();

        host.AlwaysCopyPixels.Should().BeFalse();
        provider.GetRequiredService<IClipboardImageCopier>().Should().NotBeNull();
        provider.GetRequiredService<IImageViewerWindowFactory>().Should().NotBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddDesktopServices_WithCopyPixelsSetting_RestoresAndOverridesEmbeddedPica(bool value)
    {
        SettingsState saved = SettingsState.FromValues(new Dictionary<string, string>
        {
            [AlwaysCopyPixelsSettingDefinition.KeyValue] = value.ToString()
        });
        ServiceCollection services = CreateServices();
        services.AddSingleton<IAppStateStore>(new StubAppStateStore(saved));
        services.AddSingleton<IUiThreadDispatcher>(new ImmediateUiThreadDispatcher());
        using ServiceProvider provider = services.BuildServiceProvider();
        IClipboardImageCopyOverride host = provider.GetRequiredService<IClipboardImageCopyOverride>();
        using SettingsViewModel settings = provider.GetRequiredService<SettingsViewModel>();

        await provider.GetRequiredService<ISettingsStateService>().ApplySavedSettingsAsync(CancellationToken.None);

        host.Should().BeSameAs(provider.GetRequiredService<AlwaysCopyPixelsSetting>());
        host.AlwaysCopyPixels.Should().Be(value);
        BooleanSettingViewModel editor = settings.Settings.OfType<BooleanSettingViewModel>()
            .Single(setting => setting.Key == AlwaysCopyPixelsSettingDefinition.KeyValue);
        editor.Section.Should().Be(SettingsSections.StorageAndPerformance);
        editor.IsChecked.Should().Be(value);
        provider.GetRequiredService<AlwaysCopyPixelsSetting>().Apply((!value).ToString());
        host.AlwaysCopyPixels.Should().Be(!value);
        editor.IsChecked.Should().Be(!value);
    }

    [Fact]
    public void AddDesktopServices_WithMainWindowViewModel_ResolvesWithoutCircularDependencies()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        MainWindowViewModel viewModel = serviceProvider.GetRequiredService<MainWindowViewModel>();

        viewModel.Should().NotBeNull();
    }

    [Fact]
    public void AddDesktopServices_OnWindows_RegistersShellFileRevealPlatform()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        serviceProvider.GetServices<IFileRevealPlatform>().Should().ContainSingle()
            .Which.Should().BeOfType<WindowsShellFileRevealPlatform>();
    }

    [Fact]
    public void AddDesktopServices_WithLocalizationInterfaces_RegistersSharedService()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        ILocalizationService localizationService =
            serviceProvider.GetRequiredService<ILocalizationService>();
        ILocalizationTextProvider textProvider =
            serviceProvider.GetRequiredService<ILocalizationTextProvider>();

        localizationService.Should().BeSameAs(textProvider);
        localizationService.Should().BeOfType<LocalizationService>();
    }

    [Fact]
    public void AddDesktopServices_WithWindowPlacement_RegistersSharedServicesAndStateSection()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        WindowStateService windowStateService =
            serviceProvider.GetRequiredService<WindowStateService>();
        IWindowAttachmentService attachmentService =
            serviceProvider.GetRequiredService<IWindowAttachmentService>();
        IStateSectionRegistry stateSectionRegistry =
            serviceProvider.GetRequiredService<IStateSectionRegistry>();

        attachmentService.Should().BeSameAs(windowStateService);
        stateSectionRegistry
            .GetRequired<WindowPlacementState>()
            .Should()
            .BeOfType<WindowPlacementStateSection>();
    }

    [Fact]
    public void AddDesktopServices_WithGenerationStatusRegistry_ResolvesRegistry()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IGenerationItemStatusDescriptorRegistry registry =
            serviceProvider.GetRequiredService<IGenerationItemStatusDescriptorRegistry>();
        IGenerationItemStatusDescriptor descriptor = registry.Get(GenerationItemStatus.Generated);

        registry.Should().NotBeNull();
        descriptor.Status.Should().Be(GenerationItemStatus.Generated);
    }

    [Fact]
    public void AddDesktopServices_WithGenerationStatusDescriptors_RegistersOnlyFixedStatusDescriptors()
    {
        ServiceCollection services = DependencyInjectionTests.CreateServices();
        using ServiceProvider serviceProvider = services.BuildServiceProvider();
        GenerationItemStatus[] expectedStatuses = Enum.GetValues<GenerationItemStatus>();

        IReadOnlyList<IGenerationItemStatusDescriptor> descriptors = serviceProvider
            .GetServices<IGenerationItemStatusDescriptor>()
            .ToList();

        services.Should().NotContain(descriptor =>
            (descriptor.ServiceType == typeof(UnknownGenerationItemStatusDescriptor))
            || (descriptor.ImplementationType == typeof(UnknownGenerationItemStatusDescriptor)));
        descriptors.Should().OnlyContain(descriptor => descriptor is IRegisteredGenerationItemStatusDescriptor);
        descriptors.Should().NotContain(descriptor => descriptor is UnknownGenerationItemStatusDescriptor);
        descriptors
            .Select(descriptor => descriptor.Status)
            .Should()
            .BeEquivalentTo(expectedStatuses);
    }

    [Fact]
    public void AddDesktopServices_WithUnknownStatusDescriptorFactory_ResolvesFactory()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IUnknownGenerationItemStatusDescriptorFactory factory =
            serviceProvider.GetRequiredService<IUnknownGenerationItemStatusDescriptorFactory>();
        IGenerationItemStatusDescriptor descriptor =
            factory.Create((GenerationItemStatus)999);

        factory.Should().BeOfType<UnknownGenerationItemStatusDescriptorFactory>();
        descriptor.Status.Should().Be((GenerationItemStatus)999);
        descriptor.VisualState.Should().Be(GenerationItemVisualState.Unknown);
    }

    [Fact]
    public void AddDesktopServices_WithPricePreviewEstimator_RegistersEstimatorWithoutQuoteApiClient()
    {
        ServiceCollection services = DependencyInjectionTests.CreateServices();
        using ServiceProvider serviceProvider = services.BuildServiceProvider();

        GenerationPricePreviewEstimator estimator =
            serviceProvider.GetRequiredService<GenerationPricePreviewEstimator>();
        string[] removedServiceTypeNames =
            [
                "IGenerationQuoteApiClient",
                "GenerationQuoteApiClient",
                "INanoBanana2QuoteRefreshController",
                "NanoBanana2QuoteRefreshController",
                "NanoBanana2QuoteRefresher"
            ];

        estimator.Should().NotBeNull();
        bool containsRemovedQuoteService = services.Any(descriptor =>
            (DependencyInjectionTests.ContainsTypeName(removedServiceTypeNames, descriptor.ServiceType))
            || (DependencyInjectionTests.ContainsTypeName(removedServiceTypeNames, descriptor.ImplementationType)));

        containsRemovedQuoteService.Should().BeFalse();
    }

    [Fact]
    public void AddDesktopServices_WithGenerationConcurrencyLimiter_RegistersSingletonLimiter()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IGenerationConcurrencyLimiter firstLimiter =
            serviceProvider.GetRequiredService<IGenerationConcurrencyLimiter>();
        IGenerationConcurrencyLimiter secondLimiter =
            serviceProvider.GetRequiredService<IGenerationConcurrencyLimiter>();

        firstLimiter.Should().BeSameAs(secondLimiter);
    }

    [Fact]
    public void AddDesktopServices_WithErrorDialog_ConnectsServiceToViewModel()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        ErrorDialogViewModel viewModel =
            serviceProvider.GetRequiredService<ErrorDialogViewModel>();
        IDialogService dialogService =
            serviceProvider.GetRequiredService<IDialogService>();

        dialogService.ShowError(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.ApiUnavailable));

        dialogService.Should().BeOfType<DialogService>();
        viewModel.Message.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Errors.ApiUnavailable));
        viewModel.IsOpen.Should().BeTrue();
    }

    [Fact]
    public void AddDesktopServices_WithAttachmentPreparationLimiter_RegistersSingletonLimiter()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        AttachedImagePreparationConcurrencyLimiter firstLimiter =
            serviceProvider.GetRequiredService<AttachedImagePreparationConcurrencyLimiter>();
        AttachedImagePreparationConcurrencyLimiter secondLimiter =
            serviceProvider.GetRequiredService<AttachedImagePreparationConcurrencyLimiter>();

        firstLimiter.Should().BeSameAs(secondLimiter);
    }

    [Fact]
    public void AddDesktopServices_WithAttachmentImageDrag_RegistersSingletonService()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IAttachmentImageDragService firstService =
            serviceProvider.GetRequiredService<IAttachmentImageDragService>();
        IAttachmentImageDragService secondService =
            serviceProvider.GetRequiredService<IAttachmentImageDragService>();

        firstService.Should().BeSameAs(secondService);
    }

    [Fact]
    public void AddDesktopServices_WithPanelAttachmentPathResolver_ReusesAttachmentStore()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IPanelAttachmentStore attachmentStore =
            serviceProvider.GetRequiredService<IPanelAttachmentStore>();
        IPanelAttachmentFilePathResolver filePathResolver =
            serviceProvider.GetRequiredService<IPanelAttachmentFilePathResolver>();

        filePathResolver.Should().BeSameAs(attachmentStore);
    }

    [Fact]
    public void AddDesktopServices_WithVirtualFileDrop_RegistersExpectedLifetimes()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IVirtualFileDropAttachmentService firstAttachmentService =
            serviceProvider.GetRequiredService<IVirtualFileDropAttachmentService>();
        IVirtualFileDropAttachmentService secondAttachmentService =
            serviceProvider.GetRequiredService<IVirtualFileDropAttachmentService>();
        IDragDropImageService firstImageService =
            serviceProvider.GetRequiredService<IDragDropImageService>();
        IDragDropImageService secondImageService =
            serviceProvider.GetRequiredService<IDragDropImageService>();

        firstAttachmentService.Should().BeSameAs(secondAttachmentService);
        firstImageService.Should().NotBeSameAs(secondImageService);
    }

    [Fact]
    public void AddDesktopServices_WithGenerationRunDispatcher_RegistersTransientDispatcher()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IGenerationRunDispatcher firstDispatcher =
            serviceProvider.GetRequiredService<IGenerationRunDispatcher>();
        IGenerationRunDispatcher secondDispatcher =
            serviceProvider.GetRequiredService<IGenerationRunDispatcher>();

        firstDispatcher.Should().NotBeSameAs(secondDispatcher);
    }

    [Fact]
    public void AddDesktopServices_WithGalleryPreviewPipeline_RegistersSceneScopedServices()
    {
        ServiceCollection services = DependencyInjectionTests.CreateServices();

        ServiceDescriptor previewLoader = services.Single(descriptor =>
            descriptor.ServiceType == typeof(IGalleryPreviewBitmapLoader));
        ServiceDescriptor previewProvider = services.Single(descriptor =>
            descriptor.ServiceType == typeof(IGalleryPreviewBitmapProvider));
        ServiceDescriptor previewSourceScheduler = services.Single(descriptor =>
            descriptor.ServiceType == typeof(GalleryPreviewSourceScheduler));
        ServiceDescriptor cardControlFactory = services.Single(descriptor =>
            descriptor.ServiceType == typeof(IGalleryCardControlFactory));

        previewLoader.Lifetime.Should().Be(ServiceLifetime.Scoped);
        previewProvider.Lifetime.Should().Be(ServiceLifetime.Scoped);
        previewSourceScheduler.Lifetime.Should().Be(ServiceLifetime.Scoped);
        cardControlFactory.Lifetime.Should().Be(ServiceLifetime.Scoped);
    }

    [Fact]
    public void AddDesktopServices_WithViewTemplates_RegistersMappingsInPriorityOrder()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        Type[] expectedViewModelTypes =
            [
                typeof(GalleryViewModel),
                typeof(GenerationChatBranchMapViewModel),
                typeof(Dlss5SessionViewModel),
                typeof(IModelPanelViewModel),
                typeof(SettingsViewModel),
                typeof(ReferenceEditorViewModel),
                typeof(ErrorDialogViewModel),
                typeof(DataRootSettingViewModel),
                typeof(ApiBaseAddressSettingViewModel),
                typeof(SecretSettingViewModel),
                typeof(NumericSettingViewModel),
                typeof(ImageViewerWindowLimitSettingViewModel),
                typeof(ToolTipsSettingViewModel),
                typeof(GenerationNotificationsSettingViewModel),
                typeof(BooleanSettingViewModel),
                typeof(ReferenceCompressionFormatsSettingViewModel),
                typeof(GenerationModelVisibilitySettingViewModel),
                typeof(LocalCodexSettingViewModel),
                typeof(LanguageSettingViewModel),
                typeof(GpuResourceCacheSettingViewModel),
                typeof(GenerationMetadataViewModel)
            ];

        IReadOnlyList<Type> viewModelTypes = serviceProvider
            .GetServices<ViewTemplateRegistration>()
            .Select(registration => registration.ViewModelType)
            .ToList();

        viewModelTypes.Should().Equal(expectedViewModelTypes);
    }

    [Fact]
    public void AddDesktopServices_WithGoogleApiKeySetting_RegistersNewSettingWithoutOldSetting()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IReadOnlyList<ISettingsDefinition> settings = serviceProvider
            .GetServices<ISettingsDefinition>()
            .ToList();

        settings.Should().ContainSingle(setting => setting is GoogleApiKeySettingDefinition);
        settings.Select(setting => setting.GetType().Name)
            .Should()
            .NotContain("NanoBanana2ApiKeySettingDefinition");
    }

    [Fact]
    public void AddDesktopServices_WithApiBaseAddressSetting_RegistersSettingFirst()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IReadOnlyList<ISettingsDefinition> settings = serviceProvider
            .GetRequiredService<ISettingsDefinitionCatalog>()
            .GetSettings();

        settings.First().Should().BeOfType<ApiBaseAddressSettingDefinition>();
    }

    [Fact]
    public void AddDesktopServices_WithModelsTab_PlacesLocalCodexLast()
    {
        using ServiceProvider services = CreateServiceProvider();
        SettingsViewModel settings = services.GetRequiredService<SettingsViewModel>();

        SettingsGroupViewModel models = settings.Groups.Single(group => group.Blocks
            .SelectMany(block => block.Settings)
            .Any(item => item is GenerationModelVisibilitySettingViewModel));

        models.Blocks.Last().Settings.Should().ContainSingle().Which.Should().BeOfType<LocalCodexSettingViewModel>();
    }

    [Fact]
    public void ApplyValue_WithSavedLocalCodexOptions_UpdatesExistingSettingsView()
    {
        using ServiceProvider services = CreateServiceProvider();
        SettingsViewModel settings = services.GetRequiredService<SettingsViewModel>();
        LocalCodexSettingViewModel viewModel = settings.Settings.OfType<LocalCodexSettingViewModel>().Single();
        LocalCodexSettingDefinition definition = services.GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<LocalCodexSettingDefinition>();
        LocalCodexOptions options = new(true, Path.GetTempPath(), SystemPrompt: "Custom instructions\nwith a second line.");

        services.GetRequiredService<ISettingsStateService>().ApplyValue(definition, JsonSerializer.Serialize(options));

        viewModel.Enabled.Should().BeTrue();
        viewModel.Folder.Should().Be(options.Folder);
        viewModel.SystemPrompt.Should().Be(options.SystemPrompt);
        viewModel.CommitCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Enabled_WhenTurnedOff_KeepsLocalCodexDisabledAfterRestart()
    {
        using TemporaryDirectory directory = new(typeof(DependencyInjectionTests),
            nameof(Enabled_WhenTurnedOff_KeepsLocalCodexDisabledAfterRestart));
        ServiceCollection services = CreateServices(directory.DirectoryPath);
        services.AddSingleton<IUiThreadDispatcher>(new ImmediateUiThreadDispatcher());
        using ServiceProvider provider = services.BuildServiceProvider();
        SettingsViewModel settings = provider.GetRequiredService<SettingsViewModel>();
        LocalCodexSettingViewModel viewModel = settings.Settings.OfType<LocalCodexSettingViewModel>().Single();
        viewModel.Enabled.Should().BeTrue();
        provider.GetRequiredService<IImageModelOptionCatalog>().GetModels().Should()
            .ContainSingle(model => model.Id == LocalCodexImageModel.Id);

        viewModel.Enabled = false;
        Task save = viewModel.CommitCommand.ExecutionTask
            ?? throw new InvalidOperationException("Changing Local Codex must start a save.");
        await save;
        await provider.GetRequiredService<IStateWriteScheduler>().FlushAsync(CancellationToken.None);
        using ServiceProvider restartedServices = services.BuildServiceProvider();
        await restartedServices.GetRequiredService<ISettingsStateService>()
            .ApplySavedSettingsAsync(CancellationToken.None);

        SettingsViewModel restoredSettings = restartedServices.GetRequiredService<SettingsViewModel>();
        restoredSettings.Settings.OfType<LocalCodexSettingViewModel>().Single().Enabled.Should().BeFalse();
        restartedServices.GetRequiredService<IImageModelOptionCatalog>().GetModels().Should()
            .NotContain(model => model.Id == LocalCodexImageModel.Id);
    }

    [Fact]
    public async Task CommitCommand_WhenFolderChanges_SavesNewFolder()
    {
        using TemporaryDirectory directory = new(typeof(DependencyInjectionTests),
            nameof(CommitCommand_WhenFolderChanges_SavesNewFolder));
        using ServiceProvider services = CreateServiceProvider(directory.DirectoryPath);
        SettingsViewModel settings = services.GetRequiredService<SettingsViewModel>();
        LocalCodexSettingViewModel viewModel = settings.Settings.OfType<LocalCodexSettingViewModel>().Single();
        LocalCodexSettingDefinition definition = services.GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<LocalCodexSettingDefinition>();
        string folder = Path.GetTempPath();
        viewModel.Folder = folder;

        await viewModel.CommitCommand.ExecuteAsync(null);
        await services.GetRequiredService<IStateWriteScheduler>().FlushAsync(CancellationToken.None);

        string? savedValue = await services.GetRequiredService<ISettingsStateService>()
            .LoadValueAsync(definition, CancellationToken.None);
        JsonSerializer.Deserialize<LocalCodexOptions>(savedValue!).Should()
            .Be(LocalCodexOptions.Default with { Folder = folder });
    }

    [Theory]
    [InlineData("")]
    [InlineData("  Сначала изучи референсы.\n\nKeep all spacing.  \n")]
    public async Task CommitCommand_WithSystemPrompt_PreservesItAcrossFolderChangesAndRestart(string prompt)
    {
        using TemporaryDirectory directory = new(typeof(DependencyInjectionTests),
            nameof(CommitCommand_WithSystemPrompt_PreservesItAcrossFolderChangesAndRestart));
        ServiceCollection services = CreateServices(directory.DirectoryPath);
        services.AddSingleton<IUiThreadDispatcher>(new ImmediateUiThreadDispatcher());
        using ServiceProvider provider = services.BuildServiceProvider();
        LocalCodexSettingViewModel viewModel = provider.GetRequiredService<SettingsViewModel>()
            .Settings.OfType<LocalCodexSettingViewModel>().Single();
        LocalCodexSettingDefinition definition = provider.GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<LocalCodexSettingDefinition>();
        provider.GetRequiredService<ISettingsStateService>().ApplyValue(definition,
            JsonSerializer.Serialize(LocalCodexOptions.Default with { SystemPrompt = "Original instructions" }));

        viewModel.SystemPrompt = prompt;
        await viewModel.CommitCommand.ExecuteAsync(null);
        viewModel.Folder = Path.GetTempPath();
        await viewModel.CommitCommand.ExecuteAsync(null);
        await provider.GetRequiredService<IStateWriteScheduler>().FlushAsync(CancellationToken.None);
        using ServiceProvider restarted = services.BuildServiceProvider();
        await restarted.GetRequiredService<ISettingsStateService>().ApplySavedSettingsAsync(CancellationToken.None);

        restarted.GetRequiredService<LocalCodexSettings>().Current.SystemPrompt.Should().Be(prompt);
        restarted.GetRequiredService<LocalCodexSettings>().Current.Folder.Should().Be(viewModel.Folder);
        LocalCodexSettingViewModel restored = restarted.GetRequiredService<SettingsViewModel>()
            .Settings.OfType<LocalCodexSettingViewModel>().Single();
        restored.SystemPrompt.Should().Be(prompt);
        restored.CommitCommand.CanExecute(null).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CheckConnectionCommand_WhenSettingsChange_ClearsFailureIcon(bool toggleEnabled)
    {
        using TemporaryDirectory directory = new(typeof(DependencyInjectionTests),
            $"{nameof(CheckConnectionCommand_WhenSettingsChange_ClearsFailureIcon)}-{toggleEnabled}");
        using ServiceProvider services = CreateServiceProvider(directory.DirectoryPath);
        SettingsViewModel settings = services.GetRequiredService<SettingsViewModel>();
        LocalCodexSettingViewModel viewModel = settings.Settings.OfType<LocalCodexSettingViewModel>().Single();
        viewModel.Folder = Path.Combine(directory.DirectoryPath, "missing");
        await viewModel.CheckConnectionCommand.ExecuteAsync(null);
        viewModel.IsConnectionCheckFailed.Should().BeTrue();
        viewModel.HasErrorMessage.Should().BeFalse();

        if (toggleEnabled)
        {
            viewModel.Enabled = false;
            await viewModel.CommitCommand.ExecutionTask!;
            await services.GetRequiredService<IStateWriteScheduler>().FlushAsync(CancellationToken.None);
        }
        else
        {
            viewModel.Folder = directory.DirectoryPath;
        }

        viewModel.IsConnectionCheckFailed.Should().BeFalse();
        viewModel.IsConnectionCheckSuccessful.Should().BeFalse();
        viewModel.ConnectionCheckDescription.Should().BeNull();
    }

    [Fact]
    public void AddDesktopServices_WithManagementKey_PlacesSecretSettingAfterGenerationKey()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        IReadOnlyList<ISettingsDefinition> settings = serviceProvider
            .GetRequiredService<ISettingsDefinitionCatalog>().GetSettings();

        ISettingsDefinition managementKey = settings
            .SkipWhile(setting => setting is not OpenRouterApiKeySettingDefinition)
            .Skip(1)
            .First();

        managementKey.Should().BeOfType<OpenRouterManagementKeySettingDefinition>();
        managementKey.Should().BeAssignableTo<ISecretSettingDefinition>();
        managementKey.Should().NotBeAssignableTo<IProviderCredentialSettingDefinition>();
        serviceProvider.GetRequiredService<ISecretStore>().Should().BeOfType<NotifyingSecretStore>();
    }

    [Fact]
    public void AddDesktopServices_WithViewerWindowLimit_RegistersRuntimeAndSettingsEditor()
    {
        using ServiceProvider provider = DependencyInjectionTests.CreateServiceProvider();
        ImageViewerWindowLimitSettingDefinition definition = provider.GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<ImageViewerWindowLimitSettingDefinition>();
        ImageViewerWindowLimitService limit = provider.GetRequiredService<ImageViewerWindowLimitService>();

        IReadOnlyList<ISettingItemViewModel> settings = provider.GetRequiredService<ISettingsItemViewModelProvider>()
            .CreateSettings();
        ISettingItemViewModel setting = settings.Single(item => item.Key == definition.Key);

        ImageViewerWindowLimitSettingViewModel editor = setting.Should().BeOfType<ImageViewerWindowLimitSettingViewModel>().Subject;
        setting.Section.Should().Be(SettingsSections.Appearance);
        editor.Count.Should().Be(3);
        editor.IsLimitEnabled.Should().BeTrue();
        editor.IsInputEnabled.Should().BeTrue();
        limit.Limit.Should().Be(3);
        settings.Where(item => item.Section == SettingsSections.Appearance).OrderBy(item => item.Order)
            .Select(item => item.Key).SkipWhile(key => key != PromptTextSizeSettingDefinition.KeyValue)
            .Take(4).Should().Equal(PromptTextSizeSettingDefinition.KeyValue, ChatTextSizeSettingDefinition.KeyValue,
                ToolTipsSettingDefinition.KeyValue, definition.Key);
    }

    [Fact]
    public void AddDesktopServices_WithPromptTextSizeSetting_RegistersRuntimeAndEditor()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        PromptTextSizeSettingDefinition definition = serviceProvider
            .GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<PromptTextSizeSettingDefinition>();
        IPromptTextSizeService textSizeService = serviceProvider
            .GetRequiredService<IPromptTextSizeService>();
        IReadOnlyList<ISettingItemViewModel> settingItems = serviceProvider
            .GetRequiredService<ISettingsItemViewModelProvider>()
            .CreateSettings();

        textSizeService.CurrentTextSize.Should().Be(definition.DefaultValue);
        settingItems
            .OfType<NumericSettingViewModel>()
            .Should()
            .ContainSingle(setting => string.Equals(
                setting.Key,
                PromptTextSizeSettingDefinition.KeyValue,
                StringComparison.Ordinal));
    }

    [Fact]
    public void AddDesktopServices_WithConfirmDeletionSetting_RegistersRuntimeAndEditor()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        ConfirmDeletionSettingDefinition definition = serviceProvider
            .GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<ConfirmDeletionSettingDefinition>();
        IDeletionConfirmationService confirmationService = serviceProvider
            .GetRequiredService<IDeletionConfirmationService>();
        IReadOnlyList<ISettingItemViewModel> settingItems = serviceProvider
            .GetRequiredService<ISettingsItemViewModelProvider>()
            .CreateSettings();

        confirmationService.IsConfirmationRequired.Should().Be(definition.DefaultValue);
        settingItems
            .OfType<BooleanSettingViewModel>()
            .Should()
            .ContainSingle(setting => string.Equals(
                setting.Key,
                ConfirmDeletionSettingDefinition.KeyValue,
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task AddDesktopServices_WithSaveReferencesSetting_AppliesStoredValueToRuntimeAndEditor()
    {
        SettingsState saved = SettingsState.FromValues(new Dictionary<string, string>
        {
            [SaveReferencesSettingDefinition.KeyValue] = "false"
        });
        ServiceCollection services = DependencyInjectionTests.CreateServices();
        services.AddSingleton<IAppStateStore>(new StubAppStateStore(saved));
        services.AddSingleton<IUiThreadDispatcher>(new ImmediateUiThreadDispatcher());
        using ServiceProvider provider = services.BuildServiceProvider();
        SaveReferencesSetting runtime = provider.GetRequiredService<SaveReferencesSetting>();
        ISettingsStateService state = provider.GetRequiredService<ISettingsStateService>();
        SaveReferencesSettingDefinition definition = provider.GetRequiredService<ISettingsDefinitionCatalog>()
            .GetRequired<SaveReferencesSettingDefinition>();
        ISettingItemViewModel[] referenceSettings = provider.GetRequiredService<ISettingsItemViewModelProvider>()
            .CreateSettings().Where(setting => setting.Section == SettingsSections.References)
            .OrderBy(setting => setting.Order).ToArray();
        using BooleanSettingViewModel editor = referenceSettings[0].Should().BeOfType<BooleanSettingViewModel>().Subject;
        bool wasEnabled = runtime.CurrentValue;

        await state.ApplySavedSettingsAsync(CancellationToken.None);

        wasEnabled.Should().BeTrue();
        referenceSettings.Select(setting => setting.Key).Should().Equal(
            definition.Key, ReferenceCompressionFormatsSettingDefinition.KeyValue);
        runtime.CurrentValue.Should().BeFalse();
        editor.IsChecked.Should().BeFalse();
    }

    [Fact]
    public async Task AddDesktopServices_WithReferenceFormats_RestoresSelectionAndPlacesBothSettingsInReferences()
    {
        SettingsState saved = SettingsState.FromValues(new Dictionary<string, string>
        {
            [ReferenceCompressionFormatsSettingDefinition.KeyValue] = "[\"image/png\"]",
            [SaveReferencesSettingDefinition.KeyValue] = "false"
        });
        ServiceCollection services = DependencyInjectionTests.CreateServices();
        services.AddSingleton<IAppStateStore>(new StubAppStateStore(saved));
        services.AddSingleton<IUiThreadDispatcher>(new ImmediateUiThreadDispatcher());
        using ServiceProvider provider = services.BuildServiceProvider();
        using SettingsViewModel settings = provider.GetRequiredService<SettingsViewModel>();

        await provider.GetRequiredService<ISettingsStateService>().ApplySavedSettingsAsync(CancellationToken.None);

        settings.Settings.Where(setting => setting.Section == SettingsSections.References).Select(setting => setting.Key)
            .Should().Equal(SaveReferencesSettingDefinition.KeyValue, ReferenceCompressionFormatsSettingDefinition.KeyValue);
        settings.Settings.Where(setting => setting.Section == SettingsSections.StorageAndPerformance)
            .Should().NotContain(setting => setting.Key == SaveReferencesSettingDefinition.KeyValue);
        ReferenceCompressionFormatsSettingViewModel editor = settings.Settings.OfType<ReferenceCompressionFormatsSettingViewModel>().Single();
        editor.Options.Where(option => option.IsAllowed).Should().ContainSingle()
            .Which.ContentType.Should().Be(GenerationImageContentTypes.Png);
        provider.GetRequiredService<ReferenceCompressionFormatsSetting>().AllowedContentTypes
            .Should().Equal(GenerationImageContentTypes.Png);
        provider.GetRequiredService<SaveReferencesSetting>().CurrentValue.Should().BeFalse();
    }

    [Fact]
    public void AddDesktopServices_WithApiEndpointService_RegistersSingleton()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IApiEndpointService firstService = serviceProvider.GetRequiredService<IApiEndpointService>();
        IApiEndpointService secondService = serviceProvider.GetRequiredService<IApiEndpointService>();

        firstService.Should().BeSameAs(secondService);
        firstService.BaseAddress.ToString().Should().Be(TestApiConfiguration.BaseAddress);
    }

    [Fact]
    public void AddDesktopServices_WithDataRootMigration_ResolvesSharedServices()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IAtomicArtDataRootMigrationService migrationService =
            serviceProvider.GetRequiredService<IAtomicArtDataRootMigrationService>();
        IAtomicArtDataPathProvider pathProvider =
            serviceProvider.GetRequiredService<IAtomicArtDataPathProvider>();
        IAtomicArtDataPathSwitcher pathSwitcher =
            serviceProvider.GetRequiredService<IAtomicArtDataPathSwitcher>();

        migrationService.Should().NotBeNull();
        pathSwitcher.Should().BeSameAs(pathProvider);
    }

    [Fact]
    public void AddDesktopServices_WithImageGenerationHttpClient_UsesGenerationAttemptTimeout()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        IHttpClientFactory httpClientFactory =
            serviceProvider.GetRequiredService<IHttpClientFactory>();
        using HttpClient httpClient = httpClientFactory.CreateClient(
            nameof(IImageGenerationApiClient));

        httpClient.Timeout.Should().Be(TimeSpan.FromSeconds(
            TestApiConfiguration
                .CreateGenerationOptions()
                .ProviderResponseTimeoutSeconds));
    }

    [Fact]
    public void AddDesktopServices_WithModelCatalogHttpClient_UsesConfiguredTimeout()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();
        IHttpClientFactory httpClientFactory =
            serviceProvider.GetRequiredService<IHttpClientFactory>();
        using HttpClient httpClient = httpClientFactory.CreateClient(
            nameof(IGenerationModelCatalogApiClient));

        httpClient.Timeout.Should().Be(TimeSpan.FromSeconds(
            TestApiConfiguration
                .CreateApiClientOptions()
                .ModelCatalogTimeoutSeconds));
    }

    [Fact]
    public void AddDesktopServices_WithPicaViewer_ResolvesConstructorRegisteredServices()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        IClipboardImageWriter firstClipboardWriter =
            serviceProvider.GetRequiredService<IClipboardImageWriter>();
        IClipboardImageWriter secondClipboardWriter =
            serviceProvider.GetRequiredService<IClipboardImageWriter>();
        IImageViewerWindowFactory firstWindowFactory =
            serviceProvider.GetRequiredService<IImageViewerWindowFactory>();
        IImageViewerWindowFactory secondWindowFactory =
            serviceProvider.GetRequiredService<IImageViewerWindowFactory>();
        IPicaImageFileActions firstFileActions =
            serviceProvider.GetRequiredService<IPicaImageFileActions>();
        IPicaImageFileActions secondFileActions =
            serviceProvider.GetRequiredService<IPicaImageFileActions>();

        firstClipboardWriter.Should().BeSameAs(secondClipboardWriter);
        firstWindowFactory.Should().BeSameAs(secondWindowFactory);
        firstFileActions.Should().BeSameAs(secondFileActions);
    }

    [Fact]
    public void AddDesktopServices_WithUiScaleOptions_RegistersExpectedScaleOptions()
    {
        using ServiceProvider serviceProvider = DependencyInjectionTests.CreateServiceProvider();

        ISettingsDefinitionCatalog catalog = serviceProvider.GetRequiredService<ISettingsDefinitionCatalog>();
        IReadOnlyList<UiScaleOption> scaleOptions = catalog.GetScaleOptions();

        scaleOptions.Should().Equal(
            new UiScaleOption("60%", 0.6),
            new UiScaleOption("80%", 0.8),
            new UiScaleOption("100%", 1.0),
            new UiScaleOption("110%", 1.1),
            new UiScaleOption("125%", 1.25),
            new UiScaleOption("150%", 1.5));
    }

    [Fact]
    public void DesktopAssembly_WithModelCatalogApiSource_DoesNotContainLocalModelOptionProvider()
    {
        IReadOnlyList<string> typeNames = typeof(DependencyInjection)
            .Assembly
            .GetTypes()
            .Select(type => type.Name)
            .ToList();

        typeNames.Should().NotContain("NanoBanana2ImageModelOptionProvider");
        typeNames.Should().NotContain("IImageModelOptionProvider");
    }

    [Fact]
    public void DesktopAppSettings_WithDefaultApiBaseAddress_UsesLocalApiPort()
    {
        string path = TestRepositoryFiles.Find(
            Path.Combine("src", "AtomicArt.Desktop", DesktopConfigurationFile.Name));
        string json = File.ReadAllText(path);
        using JsonDocument document = JsonDocument.Parse(json);
        string? baseAddress = document.RootElement
            .GetProperty("Api")
            .GetProperty("BaseAddress")
            .GetString();

        baseAddress.Should().Be("http://localhost:5000/");
    }

    private static ServiceProvider CreateServiceProvider(string? dataRoot = null)
    {
        return CreateServices(dataRoot).BuildServiceProvider();
    }

    private static bool ContainsTypeName(IReadOnlyList<string> typeNames, Type? type)
    {
        if (type is null)
        {
            return false;
        }

        return typeNames.Contains(type.Name, StringComparer.Ordinal);
    }

    private static ServiceCollection CreateServices(string? dataRoot = null)
    {
        ServiceCollection services = new();
        services.AddSingleton(TestApiConfiguration.Create());
        services.AddIsolatedDesktopServices(dataRoot);

        return services;
    }
}
