using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Behaviors;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.Controls.Gallery;
using AtomicArt.Desktop.Views.Gallery;
using AtomicArt.Desktop.Views.Generation;
using AtomicArt.Desktop.Views.Settings;

namespace AtomicArt.Desktop.Tests.Resources;

public sealed class TextBoxStylesTests : AnimatedGalleryControlTestBase
{
    [Theory]
    [InlineData(4, 9, 0, 0)]
    [InlineData(11, 6, 65, 0)]
    [InlineData(19, 0, 185, 0)]
    [InlineData(3, 10, 230, 230)]
    public async Task PromptText_WhenDraggingAcrossATallField_AnchorsSelectionAtTheMousePress(
        int start, int end, int startOffset, int endOffset)
    {
        await DispatchAsync(() =>
        {
            const string text = "Alpha bravo charlie";
            NanoBanana2PanelView panel = new();
            TextBox textBox = panel.FindControl<TextBox>("PromptTextBox") ?? throw new InvalidOperationException();
            textBox.IsEnabled = true;
            textBox.Text = text;

            Show(panel, 800d, 580d, window =>
            {
                textBox.Focus();
                textBox.SelectionStart = 7;
                textBox.SelectionEnd = 15;
                TextPresenter presenter = TextBoxScrollContentAssertions.GetTextPresenter(textBox)
                    .Should().BeOfType<TextPresenter>().Subject;
                Point from = GetTextPosition(presenter, window, start) + new Vector(start == text.Length ? 80d : 0d, startOffset);
                Point to = GetTextPosition(presenter, window, end) + new Vector(0d, endOffset);

                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                window.MouseUp(to, MouseButton.Left);

                textBox.Text.Should().Be(text);
                textBox.SelectionStart.Should().Be(start);
                textBox.SelectionEnd.Should().Be(end);
            });
        });
    }

    [Theory]
    [InlineData("prompt-input", false)]
    [InlineData("metadata-text", true)]
    public async Task PromptText_WithFractionalScrollOffset_MovesByTheFullOffset(string styleClass, bool isReadOnly)
    {
        await DispatchAsync(() =>
        {
            TextBox textBox = new()
            {
                AcceptsReturn = true,
                Height = 80d,
                IsReadOnly = isReadOnly,
                Text = string.Join(
                    Environment.NewLine,
                    Enumerable.Range(1, 20).Select(lineNumber => $"Line {lineNumber}")),
                Width = 300d
            };
            textBox.Classes.Add(styleClass);
            Window window = Show(textBox);

            try
            {
                ScrollViewer scrollViewer = GetScrollViewer(textBox);
                ScrollContentPresenter viewport = GetScrollPresenter(textBox);
                Control textPresenter = TextBoxScrollContentAssertions.GetTextPresenter(textBox);
                double initialTop = GetTextTopAtOffset(12d);

                double firstTop = GetTextTopAtOffset(12.25d);
                double secondTop = GetTextTopAtOffset(12.75d);

                (initialTop - firstTop).Should().BeApproximately(0.25d, 0.01d);
                (initialTop - secondTop).Should().BeApproximately(0.75d, 0.01d);
                textPresenter.CacheMode.Should().BeNull();
                TextOptions.GetTextHintingMode(textPresenter).Should().Be(TextHintingMode.None);
                TextOptions.GetBaselinePixelAlignment(textPresenter).Should().Be(BaselinePixelAlignment.Unaligned);

                double GetTextTopAtOffset(double offset)
                {
                    scrollViewer.Offset = new Vector(0d, offset);
                    window.CaptureRenderedFrame();
                    return (textPresenter.TranslatePoint(default, viewport)
                        ?? throw new InvalidOperationException("Text presenter position was not resolved.")).Y;
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task TextBox_WhenScrolled_UsesFullViewportAndKeepsThemeInset()
    {
        await DispatchAsync(() =>
        {
            TextBox textBox = new()
            {
                AcceptsReturn = true,
                Height = 80d,
                Text = string.Join(
                    Environment.NewLine,
                    Enumerable.Range(1, 20).Select(lineNumber => $"Line {lineNumber}")),
                Width = 300d
            };
            Window window = Show(textBox);

            try
            {
                Thickness themePadding = GetThemePadding(textBox);

                TextBoxScrollContentAssertions.AssertUsesScrollableInsets(
                    textBox,
                    window,
                    themePadding);
                AssertUsesScrollEdgeFade(
                    textBox,
                    window,
                    themePadding);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ProductionViews_WhenShown_AllTextBoxesUseConfiguredInsetsAndScrollEdgeFade()
    {
        await DispatchAsync(() =>
        {
            Control[] views =
            [
                new SecretSettingView(),
                new DataRootSettingView(),
                new ApiBaseAddressSettingView(),
                new NanoBanana2PanelView(),
                new GenerationMetadataOverlayView()
            ];
            int textBoxCount = 0;

            foreach (Control view in views)
            {
                Window window = Show(view, 750d, 780d);

                try
                {
                    IReadOnlyList<TextBox> textBoxes = view
                        .GetVisualDescendants()
                        .OfType<TextBox>()
                        .ToList();
                    textBoxCount += textBoxes.Count;

                    foreach (TextBox textBox in textBoxes)
                    {
                        Thickness expectedInsets = textBox.Classes
                            .Contains("metadata-text")
                            ? GetMetadataTextScrollInsets(textBox)
                            : GetThemePadding(textBox);
                        Control textPresenter =
                            TextBoxScrollContentAssertions.GetTextPresenter(textBox);
                        ScrollContentPresenter scrollPresenter =
                            GetScrollPresenter(textBox);
                        IReadOnlyList<TextBlock> placeholders = textBox
                            .GetVisualDescendants()
                            .OfType<TextBlock>()
                            .Where(textBlock =>
                                string.Equals(
                                    textBlock.Name,
                                    "PART_Placeholder",
                                    StringComparison.Ordinal)
                                || string.Equals(
                                    textBlock.Name,
                                    "PART_FloatingPlaceholder",
                                    StringComparison.Ordinal))
                            .ToList();

                        textPresenter.Margin.Should().Be(expectedInsets);
                        placeholders.Should().NotBeEmpty();
                        placeholders.Should().OnlyContain(
                            placeholder => placeholder.Margin == expectedInsets);
                        ScrollFadeMaskBehavior.GetInsets(scrollPresenter)
                            .Should()
                            .Be(expectedInsets);
                        scrollPresenter.OpacityMask.Should()
                            .BeOfType<LinearGradientBrush>();
                    }
                }
                finally
                {
                    window.Close();
                }
            }

            textBoxCount.Should().Be(5);
        });
    }

    private static Point GetTextPosition(TextPresenter presenter, Window window, int index)
    {
        Rect character = presenter.TextLayout.HitTestTextPosition(index);
        return presenter.TranslatePoint(new Point(character.Left + 0.5d, character.Center.Y), window)
            ?? throw new InvalidOperationException("The text position could not be translated to the test window.");
    }

    private static Thickness GetThemePadding(TextBox textBox)
    {
        textBox.TryFindResource(
                "TextControlThemePadding",
                out object? paddingResource)
            .Should()
            .BeTrue();

        return paddingResource.Should()
            .BeOfType<Thickness>()
            .Subject;
    }

    private static Thickness GetMetadataTextScrollInsets(TextBox textBox)
    {
        textBox.TryFindResource(
                "MetadataTextScrollInsets",
                out object? insetsResource)
            .Should()
            .BeTrue();

        return insetsResource.Should()
            .BeOfType<Thickness>()
            .Subject;
    }

    private static ScrollContentPresenter GetScrollPresenter(TextBox textBox)
    {
        return textBox
            .GetVisualDescendants()
            .OfType<ScrollContentPresenter>()
            .Single();
    }

    private static ScrollViewer GetScrollViewer(TextBox textBox)
    {
        return textBox
            .GetVisualDescendants()
            .OfType<ScrollViewer>()
            .Single();
    }

    private static void AssertUsesScrollEdgeFade(
        TextBox textBox,
        Window window,
        Thickness fadeInsets)
    {
        ScrollViewer scrollViewer = GetScrollViewer(textBox);
        ScrollContentPresenter scrollPresenter = GetScrollPresenter(textBox);
        LinearGradientBrush opacityMask = scrollPresenter.OpacityMask
            .Should()
            .BeOfType<LinearGradientBrush>()
            .Subject;
        (double topFadeEnd, double bottomFadeStart) =
            ScrollFadeMaskBehavior.CalculateFadeOffsets(
                scrollPresenter.Bounds.Height,
                fadeInsets.Top,
                fadeInsets.Bottom);

        scrollViewer.OpacityMask.Should().BeNull();
        scrollPresenter.ClipToBounds.Should().BeTrue();
        scrollPresenter.Bounds.Size.Should().Be(scrollPresenter.Viewport);
        ScrollFadeMaskBehavior.GetInsets(scrollPresenter)
            .Should()
            .Be(fadeInsets);
        opacityMask.GradientStops.Should().HaveCount(4);
        opacityMask.GradientStops[0].Color.A.Should().Be(0);
        opacityMask.GradientStops[0].Offset.Should().Be(0d);
        opacityMask.GradientStops[1].Color.A.Should().Be(byte.MaxValue);
        opacityMask.GradientStops[1].Offset.Should().BeApproximately(
            topFadeEnd,
            0.001d);
        opacityMask.GradientStops[2].Color.A.Should().Be(byte.MaxValue);
        opacityMask.GradientStops[2].Offset.Should().BeApproximately(
            bottomFadeStart,
            0.001d);
        opacityMask.GradientStops[3].Color.A.Should().Be(0);
        opacityMask.GradientStops[3].Offset.Should().Be(1d);
        (opacityMask.GradientStops[1].Offset
         * scrollPresenter.Bounds.Height)
            .Should()
            .BeApproximately(fadeInsets.Top, 0.001d);
        ((1d - opacityMask.GradientStops[2].Offset)
         * scrollPresenter.Bounds.Height)
            .Should()
            .BeApproximately(fadeInsets.Bottom, 0.001d);

        scrollViewer.Offset = new Vector(
            0d,
            scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        window.CaptureRenderedFrame();

        scrollPresenter.Offset.Y.Should().BeGreaterThan(0d);
        scrollPresenter.OpacityMask.Should().BeSameAs(opacityMask);
        opacityMask.GradientStops[0].Color.A.Should().Be(0);
        opacityMask.GradientStops[3].Color.A.Should().Be(0);
    }

}
