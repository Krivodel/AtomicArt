using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Desktop.Controls.Generation;
using AtomicArt.Desktop.Controls.Settings;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.ViewModels;
using AtomicArt.Desktop.ViewModels.Settings;
using AtomicArt.Desktop.Views.Settings;

namespace AtomicArt.Desktop.Tests.Services.Settings;

public sealed class ToolTipResourceBindingTests : DesktopControlTestBase
{
    [Fact]
    public async Task CompressionFormats_WhenHovered_OnlyTheHeadingOpensTheTip()
    {
        await DispatchAsync(() =>
        {
            Mock<ISettingsStateService> state = new();
            using ReferenceCompressionFormatsSettingViewModel editor = new(new ReferenceCompressionFormatsSettingDefinition(),
                new ReferenceCompressionFormatsSetting(), state.Object, new TestViewModelErrorHandler(), TestLocalizationTextProvider.Default);
            ReferenceCompressionFormatsSettingView view = new() { DataContext = editor, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
            Show(view, window =>
            {
                ToolTipSettings settings = new();
                using ToolTipResourceBinding binding = new(window.Resources, settings);
                settings.SetOptions(true, 0m);
                TextBlock heading = view.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Classes.Contains("settings-label") && text.IsEffectivelyVisible);
                Control headingHost = heading.GetVisualParent() as Control
                    ?? throw new InvalidOperationException("The format heading has no pointer host.");
                SettingItemControl row = view.GetVisualDescendants().OfType<SettingItemControl>().Single();
                ToolTip.GetTip(row).Should().BeNull();
                Point headingPoint = heading.TranslatePoint(new Point(heading.Bounds.Width / 2d, heading.Bounds.Height / 2d), window)
                    ?? throw new InvalidOperationException("The format heading is not attached.");

                foreach (CheckBox checkbox in view.GetVisualDescendants().OfType<CheckBox>())
                {
                    Point point = checkbox.TranslatePoint(new Point(checkbox.Bounds.Width / 2d, checkbox.Bounds.Height / 2d), window)
                        ?? throw new InvalidOperationException("The format checkbox is not attached.");
                    window.MouseMove(point);
                    ToolTip.GetIsOpen(headingHost).Should().BeFalse();
                    ToolTip.GetIsOpen(row).Should().BeFalse();
                    ToolTip.GetIsOpen(checkbox).Should().BeFalse();
                }

                ToolTip.GetTip(headingHost).Should().NotBeNull();
                ToolTip.GetShowDelay(headingHost).Should().Be(0);
                window.MouseMove(headingPoint);
                ToolTip.GetIsOpen(headingHost).Should().BeTrue();
            });
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PointerHover_OverTheIconOrSelector_ShowsTheSameTipAndHonorsTheSwitch(bool overIcon)
    {
        await DispatchAsync(() =>
        {
            ComboBox combo = new() { ItemsSource = new string[] { "Auto" }, SelectedIndex = 0 };
            GenerationOptionSelector selector = new()
            {
                Height = 40d,
                Selector = combo,
                ResetIcon = Geometry.Parse("M0,0 L16,16 M16,0 L0,16")
            };
            selector.Classes.Add("has-tooltip");
            ToolTip.SetTip(selector, "Параметр.");
            StackPanel content = new() { Children = { selector, new Border { Height = 100d, Background = Brushes.Transparent } } };
            Show(content, window =>
            {
                ToolTipSettings settings = new();
                using ToolTipResourceBinding binding = new(window.Resources, settings);
                settings.SetOptions(true, 0m);
                Control target = overIcon
                    ? selector.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("generation-option-reset"))
                    : combo;
                Point point = target.TranslatePoint(new Point(target.Bounds.Width / 2d, target.Bounds.Height / 2d), window)
                    ?? throw new InvalidOperationException("The option is not attached.");

                window.MouseMove(point);

                ToolTip.GetIsOpen(selector).Should().BeTrue();
                settings.SetOptions(false, 0.7m);
                ToolTip.GetIsOpen(selector).Should().BeFalse();
                ToolTip.GetServiceEnabled(selector).Should().BeFalse();
                ToolTip.GetShowDelay(selector).Should().Be(700);
                window.MouseMove(new Point(20d, 100d));
                window.MouseMove(point);
                ToolTip.GetIsOpen(selector).Should().BeFalse();
            });
        });
    }

    [Fact]
    public async Task ResourceChanges_AfterDisposal_NoLongerAffectTheControls()
    {
        await DispatchAsync(() =>
        {
            Button button = new() { Classes = { "has-tooltip" } };
            Show(button, window =>
            {
                ToolTipSettings settings = new();
                ToolTipResourceBinding binding = new(window.Resources, settings);
                ToolTip.GetShowDelay(button).Should().Be(800);
                binding.Dispose();

                settings.SetOptions(false, 1m);

                ToolTip.GetServiceEnabled(button).Should().BeTrue();
                ToolTip.GetShowDelay(button).Should().Be(800);
            });
        });
    }
}
