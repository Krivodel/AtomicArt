using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.ViewModels.Settings;

namespace AtomicArt.Desktop.Tests.ViewModels.Settings;

public sealed class ReferenceCompressionFormatsSettingViewModelTests
{
    [Fact]
    public async Task IsAllowed_WhenChanged_AppliesAndPersistsTheSelection()
    {
        ReferenceCompressionFormatsSettingDefinition definition = new();
        ReferenceCompressionFormatsSetting setting = new();
        Mock<ISettingsStateService> state = new();
        state.Setup(service => service.SaveValueAsync(definition, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        using ReferenceCompressionFormatsSettingViewModel editor = new(definition, setting, state.Object,
            new TestViewModelErrorHandler(), TestLocalizationTextProvider.Default);

        editor.Options.Single(option => option.ContentType == GenerationImageContentTypes.Webp).IsAllowed = false;
        await (editor.SaveCommand.ExecutionTask ?? Task.CompletedTask);

        setting.AllowedContentTypes.Should().NotContain(GenerationImageContentTypes.Webp);
        state.Verify(service => service.SaveValueAsync(definition, setting.GetSerializedValue(), It.IsAny<CancellationToken>()), Times.Once);
        editor.Options.Select(option => option.DisplayName).Should().Equal("PNG", "JPEG", "WebP");
        editor.HasErrorMessage.Should().BeFalse();
    }

    [Fact]
    public void ValueChanged_WhenSettingsAreRestored_UpdatesCheckboxesWithoutWritingAgain()
    {
        ReferenceCompressionFormatsSetting setting = new();
        Mock<ISettingsStateService> state = new();
        using ReferenceCompressionFormatsSettingViewModel editor = new(new ReferenceCompressionFormatsSettingDefinition(),
            setting, state.Object, new TestViewModelErrorHandler(), TestLocalizationTextProvider.Default);

        setting.Apply("[\"image/png\"]");

        editor.Options.Where(option => option.IsAllowed).Should().ContainSingle()
            .Which.ContentType.Should().Be(GenerationImageContentTypes.Png);
        state.Verify(service => service.SaveValueAsync(It.IsAny<ISettingsDefinition>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
