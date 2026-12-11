using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Tests;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.Tests.ViewModels;
using AtomicArt.Desktop.ViewModels.Settings;
using AtomicArt.Desktop.Views.Settings;

namespace AtomicArt.Desktop.Rendering.Tests.Views.Settings;

public sealed class ToolTipAppearanceTests : DesktopControlTestBase
{
    public new static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<DesktopControlTestApplication>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    [Fact]
    public async Task ToolTip_WhenOpened_UsesAtomicColorsAndFontWrapsAndFadesIn()
    {
        await DispatchAsync(typeof(ToolTipAppearanceTests), async () =>
        {
            ToolTip tip = new() { Content = "Детализация анализа референсов. 'Исходная' самая качественная." };
            Button host = new() { Height = 40d, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Content = "Параметр" };
            ToolTip.SetTip(host, tip);
            ToolTip.SetShowDelay(host, 0);
            Window window = Show(host, 500d, 180d);
            window.Background = new SolidColorBrush(Color.Parse("#172133"));

            try
            {
                window.MouseMove(new Point(100d, 20d));
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                ToolTip.GetIsOpen(host).Should().BeTrue();
                tip.Opacity.Should().BeLessThan(1d);
                await Task.Delay(TimeSpan.FromMilliseconds(70d));
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                tip.Opacity.Should().BeGreaterThan(0d).And.BeLessThan(1d);
                await Task.Delay(TimeSpan.FromMilliseconds(160d));
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                tip.Opacity.Should().BeApproximately(1d, 0.01d);
                tip.FontFamily.Should().Be(window.FontFamily);
                tip.FontSize.Should().Be(14d);
                tip.Bounds.Width.Should().BeLessThanOrEqualTo(360d);
                Border chrome = tip.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_Chrome");
                chrome.Background.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(Color.Parse("#172133"));
                TextBlock text = tip.GetVisualDescendants().OfType<TextBlock>().Single();
                text.TextWrapping.Should().Be(TextWrapping.Wrap);
                text.TextLayout.TextLines.Count.Should().BeGreaterThan(1);
                SaveFrame(TopLevel.GetTopLevel(tip) ?? throw new InvalidOperationException("Tooltip popup is not attached."), "tooltip.png");
            }
            finally
            {
                ToolTip.SetIsOpen(host, false);
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ToolTipsSetting_WhenRendered_KeepsTheUnitInsideTheFieldAndSpacedFromTheSwitch()
    {
        await DispatchAsync(typeof(ToolTipAppearanceTests), () =>
        {
            Mock<ISettingsStateService> state = new();
            ToolTipSettings settings = new();
            using ToolTipsSettingViewModel editor = new(new ToolTipsSettingDefinition(), settings, state.Object,
                new TestViewModelErrorHandler(), TestLocalizationTextProvider.Russian);
            ToolTipsSettingView view = new() { DataContext = editor };
            Border panel = new() { Padding = new Thickness(20d), Background = new SolidColorBrush(Color.Parse("#172133")), Child = view };
            Show(panel, 640d, 100d, window =>
            {
                NumericUpDown input = view.GetVisualDescendants().OfType<NumericUpDown>().Single();
                CheckBox toggle = view.GetVisualDescendants().OfType<CheckBox>().Single();
                TextBlock unit = input.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "сек.");
                unit.IsEffectivelyVisible.Should().BeTrue();
                unit.Bounds.Width.Should().BeGreaterThan(10d);
                Rect unitBounds = new Rect(unit.Bounds.Size).TransformToAABB(unit.TransformToVisual(input) ?? throw new InvalidOperationException());
                unitBounds.Right.Should().BeLessThan(input.Bounds.Width);
                (toggle.TranslatePoint(default, input)?.X).Should().BeGreaterThan(input.Bounds.Width + 6d);
                SaveFrame(window, "tooltips-setting.png");
            });
        });
    }

    private static void SaveFrame(TopLevel topLevel, string fileName)
    {
        if (Environment.GetEnvironmentVariable("ATOMICART_TOOLTIP_TEST_ARTIFACTS") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            using WriteableBitmap? frame = topLevel.CaptureRenderedFrame();
            frame?.Save(Path.Combine(directory, fileName));
        }
    }
}
