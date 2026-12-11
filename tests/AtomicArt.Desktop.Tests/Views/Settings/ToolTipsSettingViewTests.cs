using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using FluentAssertions;
using Moq;
using SukiUI.Theme;
using Xunit;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.ViewModels;
using AtomicArt.Desktop.ViewModels.Settings;
using AtomicArt.Desktop.Views.Settings;

namespace AtomicArt.Desktop.Tests.Views.Settings;

public sealed class ToolTipsSettingViewTests : DesktopControlTestBase
{
    [Theory]
    [InlineData(true, "0.6")]
    [InlineData(false, "0.6")]
    [InlineData(true, "0,6")]
    [InlineData(false, "0,6")]
    public async Task DelayInput_WhenCommitted_SavesWithoutInterruptingTypingAndSharesARowWithTheSwitch(bool withEnter, string inputText)
    {
        await DispatchAsync(async () =>
        {
            ToolTipSettings settings = new();
            Mock<ISettingsStateService> state = new();
            state.Setup(service => service.SaveValueAsync(It.IsAny<ISettingsDefinition>(), It.IsAny<string>(),
                It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            using ToolTipsSettingViewModel editor = new(new ToolTipsSettingDefinition(), settings, state.Object,
                new TestViewModelErrorHandler(), TestLocalizationTextProvider.Default);
            ToolTipsSettingView view = new() { DataContext = editor };
            TextBox nextInput = new();
            StackPanel content = new() { Children = { view, nextInput } };
            Window window = Show(content);

            try
            {
                NumericUpDown input = view.GetVisualDescendants().OfType<NumericUpDown>().Single();
                CheckBox checkbox = view.GetVisualDescendants().OfType<CheckBox>().Single();
                TextBox text = input.GetVisualDescendants().OfType<TextBox>().Single();
                input.Value.Should().Be(0.8m);
                input.Increment.Should().Be(0.1m);
                input.ShowButtonSpinner.Should().BeTrue();
                checkbox.IsChecked.Should().BeTrue();
                Rect inputBounds = input.Bounds;
                (checkbox.TranslatePoint(default, input)?.Y).Should().BeLessThan(inputBounds.Height);
                (checkbox.TranslatePoint(default, input)?.X).Should().BeGreaterThan(inputBounds.Width + 6d);
                NumericUpDownExtensions.GetUnit(input).Should().Be("sec.");
                text.Focus().Should().BeTrue();
                text.SelectionStart = 0;
                text.SelectionEnd = text.Text?.Length ?? 0;

                foreach (char character in inputText)
                {
                    window.KeyTextInput(character.ToString());
                }

                text.IsFocused.Should().BeTrue();
                settings.DelaySeconds.Should().Be(0.8m);

                if (withEnter)
                {
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                }
                else
                {
                    nextInput.Focus();
                }

                await (editor.ApplyCommand.ExecutionTask ?? Task.CompletedTask);

                settings.DelaySeconds.Should().Be(0.6m);
                editor.IsEnabled = false;
                await (editor.ApplyCommand.ExecutionTask ?? Task.CompletedTask);
                input.IsEffectivelyEnabled.Should().BeFalse();
                input.Value.Should().Be(0.6m);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
