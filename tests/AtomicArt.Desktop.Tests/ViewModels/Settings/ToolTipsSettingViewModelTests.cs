using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.ViewModels.Settings;

namespace AtomicArt.Desktop.Tests.ViewModels.Settings;

public sealed class ToolTipsSettingViewModelTests
{
    [Fact]
    public async Task IsEnabled_WhenToggled_PersistsTheSwitchAndKeepsTheDelay()
    {
        ToolTipsSettingDefinition definition = new();
        ToolTipSettings settings = new();
        settings.SetOptions(true, 0.7m);
        Mock<ISettingsStateService> state = CreateState();
        using ToolTipsSettingViewModel editor = CreateEditor(settings, state.Object, definition);

        editor.IsEnabled = false;
        await (editor.ApplyCommand.ExecutionTask ?? Task.CompletedTask);

        settings.IsEnabled.Should().BeFalse();
        settings.DelaySeconds.Should().Be(0.7m);
        editor.IsInputEnabled.Should().BeFalse();
        state.Verify(service => service.SaveValueAsync(definition, settings.GetSerializedValue(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ApplyCommand_WithAFractionalDelay_PersistsTheValue()
    {
        ToolTipSettings settings = new();
        Mock<ISettingsStateService> state = CreateState();
        using ToolTipsSettingViewModel editor = CreateEditor(settings, state.Object);
        editor.DelaySeconds = 0.6m;

        await editor.ApplyCommand.ExecuteAsync(null);

        settings.DelaySeconds.Should().Be(0.6m);
        editor.HasErrorMessage.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public async Task ApplyCommand_WithAnEmptyOrInvalidDelay_DoesNotSave(int? value)
    {
        ToolTipSettings settings = new();
        Mock<ISettingsStateService> state = CreateState();
        using ToolTipsSettingViewModel editor = CreateEditor(settings, state.Object);
        editor.DelaySeconds = value;

        editor.ApplyCommand.CanExecute(null).Should().BeFalse();
        await editor.ApplyCommand.ExecuteAsync(null);

        settings.DelaySeconds.Should().Be(0.8m);
        state.Verify(service => service.SaveValueAsync(It.IsAny<ISettingsDefinition>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void ValueChanged_WhenSettingsAreRestored_UpdatesTheEditorWithoutSavingAgain()
    {
        ToolTipSettings settings = new();
        Mock<ISettingsStateService> state = CreateState();
        using ToolTipsSettingViewModel editor = CreateEditor(settings, state.Object);

        settings.Apply("{\"IsEnabled\":false,\"DelaySeconds\":1.2}");

        editor.IsEnabled.Should().BeFalse();
        editor.DelaySeconds.Should().Be(1.2m);
        state.Verify(service => service.SaveValueAsync(It.IsAny<ISettingsDefinition>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<ISettingsStateService> CreateState()
    {
        Mock<ISettingsStateService> state = new();
        state.Setup(service => service.SaveValueAsync(It.IsAny<ISettingsDefinition>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        return state;
    }

    private static ToolTipsSettingViewModel CreateEditor(ToolTipSettings settings, ISettingsStateService state,
        ToolTipsSettingDefinition? definition = null)
    {
        return new ToolTipsSettingViewModel(definition ?? new ToolTipsSettingDefinition(), settings, state,
            new TestViewModelErrorHandler(), TestLocalizationTextProvider.Default);
    }
}
