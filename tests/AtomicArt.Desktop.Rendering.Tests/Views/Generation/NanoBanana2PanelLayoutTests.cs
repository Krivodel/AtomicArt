using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using SkiaSharp;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Controls.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.Tests.ViewModels.Generation;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Desktop.Views.Generation;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Desktop.Rendering.Tests.Views.Generation;

public sealed class NanoBanana2PanelLayoutTests : DesktopControlTestBase
{
    private const double PanelHeight = 560d;
    private const double CompactPanelWidth = 640d;

    public new static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<DesktopControlTestApplication>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    [Theory]
    [InlineData(949.6363636363631d, 1.1d, false)]
    [InlineData(972.4545454545455d, 1.1d, false)]
    [InlineData(949.6363636363631d, 1.1d, true)]
    public async Task CodexOptions_WithRussianValuesAndUiScale_FitInline(double panelWidth, double uiScale, bool openSettings)
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            TestLocalizationTextProvider text = TestLocalizationTextProvider.Russian;
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(text);
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Grid row = view.FindControl<Grid>("GenerationParametersRow")
                ?? throw new InvalidOperationException("The parameter row was not found.");
            ComboBox textModel = row.Children.OfType<ComboBox>().Single(child => ReferenceEquals(child.ItemsSource, panel.CodexTextModels));
            textModel.PlaceholderText = text.Get(GenerationUiLocalizationKeys.Thinking.TextModel);
            GenerationOptionSelector reasoning = view.FindControl<GenerationOptionSelector>("CodexReasoningSelector")
                ?? throw new InvalidOperationException("The reasoning selector was not found.");

            if (reasoning.Selector is { } selector)
            {
                selector.PlaceholderText = text.Get(GenerationUiLocalizationKeys.Thinking.Label);
            }

            LayoutTransformControl scaled = CreateScaledPanel(view, uiScale);
            double initialWidth = openSettings ? CompactPanelWidth : panelWidth;
            Window window = Show(scaled, initialWidth * uiScale, PanelHeight * uiScale);

            try
            {
                Render(window, frames);

                if (openSettings)
                {
                    Button button = view.FindControl<Button>("TemperatureButton")
                        ?? throw new InvalidOperationException("The settings button was not found.");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render(window, frames);
                    window.Width = panelWidth * uiScale;
                    Render(window, frames);
                }

                ContentControl inline = view.FindControl<ContentControl>("InlineGenerationOptionsHost")
                    ?? throw new InvalidOperationException("The inline host was not found.");
                StackPanel options = view.FindControl<StackPanel>("GenerationOptionsPanel")
                    ?? throw new InvalidOperationException("The options were not found.");
                inline.IsVisible.Should().BeTrue("row width is {0}; fields: {1}; options: {2}", row.Bounds.Width,
                    string.Join("; ", row.Children.Select(child => $"{child.GetType().Name}/{child.Name}: visible={child.IsVisible}, bounds={child.Bounds.Width}, desired={child.DesiredSize.Width}")),
                    string.Join("; ", options.Children.Select(child => $"{child.GetType().Name}/{child.Name}: visible={child.IsVisible}, bounds={child.Bounds.Width}, desired={child.DesiredSize.Width}")));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(1d)]
    [InlineData(1.1d)]
    public async Task GenerationOptions_WhenNarrowingRow_ShrinksFieldsBeforeCollapsingAndRestoresWidths(double scale)
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(TestLocalizationTextProvider.Russian);
            panel.SelectedModelChoice = panel.ModelChoices.Single(choice => choice.ApiImageModel?.Id == "gpt-image-2-6-sunburst");
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Window window = Show(CreateScaledPanel(view, scale), 1840 * scale, PanelHeight * scale);

            try
            {
                Render(window, frames);
                Grid row = view.FindControl<Grid>("GenerationParametersRow") ?? throw new InvalidOperationException();
                Button settings = view.FindControl<Button>("TemperatureButton") ?? throw new InvalidOperationException();
                ComboBox[] fields = GetVisibleFields(row);
                fields.Should().HaveCount(9);
                double[] widths = fields.Select(field => field.Bounds.Width).ToArray();

                window.Width -= (GetFreeRowWidth(row) + 40) * scale;
                Render(window, frames);
                double[] intermediate = fields.Select(field => field.Bounds.Width).ToArray();

                window.Width -= 60 * scale;
                Render(window, frames);

                settings.IsEffectivelyVisible.Should().BeFalse();
                GetFreeRowWidth(row).Should().BeInRange(-1d, 2d);
                for (int i = 0; i < fields.Length; i++)
                {
                    ComboBox field = fields[i];
                    field.IsEffectivelyVisible.Should().BeTrue();
                    intermediate[i].Should().BeLessThan(widths[i], "field {0} should start shrinking", field.SelectedItem);
                    field.Bounds.Width.Should().BeLessThan(intermediate[i], "field {0} should keep shrinking", field.SelectedItem);
                    field.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible)
                        .Should().OnlyContain(text => !text.TextLayout.TextLines.Any(line => line.HasCollapsed));
                }

                window.Width += 60 * scale;
                double intermediateWidth = window.Width;
                Render(window, frames);
                fields.Select(field => field.Bounds.Width).Should().Equal(intermediate);

                window.Width -= 110 * scale;
                Render(window, frames);
                settings.IsEffectivelyVisible.Should().BeFalse();

                GenerationModelParameterViewModel background = panel.AdditionalOptions.Single();
                GenerationOptionViewModel original = background.SelectedOption;
                background.ApplyValue("opaque");
                Render(window, frames);
                settings.IsEffectivelyVisible.Should().BeTrue();

                background.SelectedOption = original;
                window.Width = CompactPanelWidth * scale;
                Render(window, frames);
                settings.IsEffectivelyVisible.Should().BeTrue();

                window.Width = intermediateWidth;
                Render(window, frames);
                GetVisibleFields(row).Select(field => field.Bounds.Width).Should().Equal(intermediate);

                window.Width = 1840 * scale;
                Render(window, frames);
                GetVisibleFields(row).Select(field => field.Bounds.Width).Should().Equal(widths);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(1d)]
    [InlineData(1.1d)]
    public async Task CodexApi_WhenQualityChangesInNarrowRow_KeepsBackgroundInsideInlineHost(double scale)
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(TestLocalizationTextProvider.Russian);
            panel.SelectedModelChoice = panel.ModelChoices.Single(choice => choice.ApiImageModel?.Id == "gpt-image-2-6-sunburst");
            panel.SelectedQuality = "High";
            panel.SelectedComplexity = "Low";
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Window window = Show(CreateScaledPanel(view, scale), 1840 * scale, PanelHeight * scale);

            try
            {
                Render(window, frames);
                Grid row = view.FindControl<Grid>("GenerationParametersRow") ?? throw new InvalidOperationException();
                ContentControl host = view.FindControl<ContentControl>("InlineGenerationOptionsHost") ?? throw new InvalidOperationException();
                ComboBox quality = view.FindControl<ComboBox>("QualityComboBox") ?? throw new InvalidOperationException();
                window.Width -= (GetFreeRowWidth(row) + 100) * scale;
                Render(window, frames);
                double width = row.Bounds.Width;

                foreach (string value in new[] { "Low", "High", "Max", "Low" })
                {
                    quality.SelectedItem = panel.QualityLevels.Single(level => level.Value == value);
                    Render(window, frames);

                    panel.SelectedQuality.Should().Be(value);
                    row.Bounds.Width.Should().Be(width);
                    host.IsEffectivelyVisible.Should().BeTrue();
                    ComboBox background = GetVisibleFields(row).Single(field => field.DataContext == panel.AdditionalOptions.Single());
                    Point right = background.TranslatePoint(new Point(background.Bounds.Width, 0), host)
                        ?? throw new InvalidOperationException();
                    right.X.Should().BeLessThanOrEqualTo(host.Bounds.Width + 0.01, "quality {0} must leave room for the entire background field", value);
                    GetFreeRowWidth(row).Should().BeInRange(-1d, 2d);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task CodexOptions_WhenLabelsFinishLoadingAfterFirstLayout_ShowInlineWithoutResizing()
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            const double PanelWidth = 949.6363636363631d;
            const double UiScale = 1.1d;
            string label = new('W', 80);
            Mock<ILocalizationTextProvider> text = new();
            text.Setup(provider => provider.Get(It.IsAny<string>())).Returns((string key) =>
                key == GenerationUiLocalizationKeys.Thinking.ExtraHigh ? label : TestLocalizationTextProvider.Russian.Get(key));
            text.Setup(provider => provider.Format(It.IsAny<string>(), It.IsAny<object[]>()))
                .Returns((string key, object[] values) => TestLocalizationTextProvider.Russian.Format(key, values));
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(text.Object);
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Grid row = view.FindControl<Grid>("GenerationParametersRow")
                ?? throw new InvalidOperationException("The parameter row was not found.");
            ContentControl inline = view.FindControl<ContentControl>("InlineGenerationOptionsHost")
                ?? throw new InvalidOperationException("The inline host was not found.");
            double widthAtLoad = 0d;
            bool collapsedAtLoad = false;
            view.Loaded += (_, _) =>
            {
                widthAtLoad = row.Bounds.Width;
                collapsedAtLoad = !inline.IsVisible;
                label = TestLocalizationTextProvider.Russian.Get(GenerationUiLocalizationKeys.Thinking.ExtraHigh);
                panel.SelectedCodexReasoningEffort?.RefreshLocalization();
            };
            Window window = Show(CreateScaledPanel(view, UiScale), PanelWidth * UiScale, PanelHeight * UiScale);

            try
            {
                Render(window, frames);

                widthAtLoad.Should().BePositive();
                collapsedAtLoad.Should().BeTrue();
                row.Bounds.Width.Should().Be(widthAtLoad);
                inline.IsVisible.Should().BeTrue();
                frames.HasQueuedFrame.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ReferenceEditor_WithScaledImage_DrawsOnOriginalPixelsAndKeepsSourceUntouched()
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), async () =>
        {
            using UniversalNanoBananaPanelViewModel panel = await CreateOpenAIPanelAsync();
            ReferenceEditorViewModel editor = panel.ReferenceEditor;
            await editor.OpenCommand.ExecuteAsync(null);
            editor.ModeIndex = (int)GenerationEditLayerKind.Markup;
            editor.BrushSize = 36;
            ReferenceEditorView view = new() { DataContext = editor };
            Window window = Show(view, 1000, 680);

            try
            {
                ReferenceEditorCanvas canvas = view.GetVisualDescendants().OfType<ReferenceEditorCanvas>().Single();
                canvas.Bounds.Size.Should().Be(new Size(1280, 720));
                Point from = canvas.TranslatePoint(new Point(270, 360), window) ?? throw new InvalidOperationException();
                Point to = canvas.TranslatePoint(new Point(900, 360), window) ?? throw new InvalidOperationException();
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(to);
                window.MouseUp(to, MouseButton.Left);
                editor.Strokes.Should().ContainSingle();
                Button colorButton = view.GetVisualDescendants().OfType<ReferenceMarkupPalette>().Single()
                    .GetVisualDescendants().OfType<Button>().Single(button => button.Flyout is not null);
                colorButton.Flyout?.ShowAt(colorButton);
                window.Dispatcher.RunJobs(DispatcherPriority.Loaded);
                window.UpdateLayout();
                Flyout flyout = colorButton.Flyout.Should().BeOfType<Flyout>().Subject;
                Control content = flyout.Content as Control ?? throw new InvalidOperationException();
                MarkupColorWheel wheel = content.GetVisualDescendants().OfType<MarkupColorWheel>().Single();
                TextBox hex = content.GetVisualDescendants().OfType<TextBox>().Single();
                hex.Text = "#FF0000";
                editor.SelectedColor.Should().Be("#FF0000");
                Point hue = wheel.TranslatePoint(new Point(wheel.Bounds.Width / 2, 16), window) ?? throw new InvalidOperationException();
                window.MouseDown(hue, MouseButton.Left);
                window.MouseUp(hue, MouseButton.Left);
                SKColor chosen = SKColor.Parse(editor.SelectedColor);
                chosen.Blue.Should().Be(255);
                chosen.Red.Should().BeInRange(126, 130);
                chosen.Green.Should().Be(0);
                hex.Text.Should().Be(editor.SelectedColor);
                editor.SelectedSwatch.Should().Be(-1);
                flyout.Hide();
                window.Dispatcher.RunJobs(DispatcherPriority.Loaded);
                Point dot = canvas.TranslatePoint(new Point(640, 500), window) ?? throw new InvalidOperationException();
                window.MouseDown(dot, MouseButton.Left);
                window.MouseUp(dot, MouseButton.Left);
                await editor.ApplyCommand.ExecuteAsync(null);

                GenerationEditLayerDto layer = editor.AppliedLayer ?? throw new InvalidOperationException(editor.ErrorMessage);
                layer.Kind.Should().Be(GenerationEditLayerKind.Markup);
                using SKBitmap result = SKBitmap.Decode(layer.Content);
                result.GetPixel(640, 360).Should().Be(SKColor.Parse(ReferenceEditorViewModel.Colors[0]));
                result.GetPixel(640, 500).Should().Be(chosen);
                result.GetPixel(640, 300).Alpha.Should().Be(0);
                using SKBitmap original = SKBitmap.Decode(panel.AttachedImages[0].Content);
                original.GetPixel(640, 360).Should().Be(SKColors.SlateGray);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Resolution_WhenSwitchingFromBuiltInCodexToOpenAI_DisplaysFirstSizeAndKeepsCompatibleSelection()
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(TestLocalizationTextProvider.Russian);
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Window window = Show(CreateScaledPanel(view, 1), 1600, 360);

            try
            {
                Render(window, frames);
                ComboBox models = view.FindControl<ComboBox>("ModelComboBox") ?? throw new InvalidOperationException();
                ComboBox resolution = view.FindControl<ComboBox>("ResolutionComboBox") ?? throw new InvalidOperationException();
                models.SelectedItem = panel.ModelChoices.Single(choice => choice.Model.Id == "gpt-image-2-6-sunburst");
                Render(window, frames);

                ComboBox aspect = view.FindControl<ComboBox>("AspectRatioComboBox") ?? throw new InvalidOperationException();
                aspect.IsEffectivelyVisible.Should().BeTrue();
                panel.SelectedResolution.Should().Be("1K");
                resolution.SelectedIndex.Should().Be(0);
                resolution.GetVisualDescendants().OfType<TextBlock>()
                    .Should().Contain(block => block.IsEffectivelyVisible && block.Text == "1K");
                resolution.SelectedIndex = 2;
                Render(window, frames);
                aspect.IsEffectivelyVisible.Should().BeTrue();
                panel.SelectedResolution.Should().Be("4K");
                models.SelectedItem = panel.ModelChoices.Single(choice => choice.Model.Id == "gpt-image-2-6-flare");
                Render(window, frames);

                panel.SelectedResolution.Should().Be("4K");
                resolution.GetVisualDescendants().OfType<TextBlock>()
                    .Should().Contain(block => block.IsEffectivelyVisible && block.Text == "4K");
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("gpt-image-2-6-sunburst", "Модель GPT Image 2.6 Sunburst.")]
    [InlineData("gpt-image-2-6-flare", "Модель GPT Image 2.6 Flare.")]
    public async Task CodexApi_WhenPanelExpands_ShowsModelThenImageSettingsInOrder(string imageModelId, string modelTip)
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(TestLocalizationTextProvider.Russian);
            panel.SelectedModelChoice = panel.ModelChoices.Single(choice => choice.ApiImageModel?.Id == imageModelId);
            panel.SelectedQuality = "Xhigh";
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Window window = Show(CreateScaledPanel(view, 1), CompactPanelWidth, PanelHeight);

            try
            {
                Render(window, frames);
                Grid row = view.FindControl<Grid>("GenerationParametersRow") ?? throw new InvalidOperationException();
                ComboBox source = view.FindControl<ComboBox>("ModelComboBox")
                    ?? throw new InvalidOperationException();
                window.Width = 1840;
                Render(window, frames);

                ComboBox[] fields = GetVisibleFields(row);
                fields.Select(field => field.SelectedItem).Should().Equal(
                    panel.SelectedModelChoice, panel.SelectedCodexTextModel,
                    panel.SelectedAspectRatioOption, panel.SelectedResolution, panel.SelectedCodexReasoningEffort,
                    panel.SelectedQualityOption, panel.SelectedComplexityOption,
                    panel.AdditionalOptions.Single().SelectedOption, panel.GenerationCount);
                fields[0].Should().BeSameAs(source);
                source.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text)
                    .Should().Contain(panel.SelectedModelChoice?.Label.DisplayName);
                ToolTip.GetTip(source).Should().BeOfType<string>().Which.Should().StartWith(modelTip);
                fields[^1].Bounds.Right.Should().BeLessThanOrEqualTo(row.Bounds.Width + 5);

                source.IsDropDownOpen = true;
                Render(window, frames);
                Control item = source.ContainerFromIndex(source.SelectedIndex) ?? throw new InvalidOperationException();
                item.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text)
                    .Should().Contain(panel.SelectedModelChoice?.Label.DisplayName);
                ToolTip.GetTip(item).Should().Be(modelTip);
                source.IsDropDownOpen = false;
                window.Width = CompactPanelWidth;
                Render(window, frames);
                Button settings = view.FindControl<Button>("TemperatureButton") ?? throw new InvalidOperationException();
                settings.IsEffectivelyVisible.Should().BeTrue();
                settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render(window, frames);

                source.SelectedItem.Should().BeSameAs(panel.SelectedModelChoice);
                panel.SelectedModelChoice?.ApiImageModel?.Id.Should().Be(imageModelId);
                panel.SelectedQuality.Should().Be("Xhigh");
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(640)]
    [InlineData(1600)]
    public async Task CodexApi_WithPresetSize_ShowsImageSettingsAndPreservesTextModel(int width)
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            using UniversalNanoBananaPanelViewModel panel = CreateCodexPanel(TestLocalizationTextProvider.Russian);
            LocalCodexTextModel? textModel = panel.SelectedCodexTextModel;
            panel.SelectedModelChoice = panel.ModelChoices.Single(choice => choice.ApiImageModel?.Id == "gpt-image-2-6-flare");
            panel.SelectedResolution = "2K";
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Window window = Show(CreateScaledPanel(view, 1), width, 640);

            try
            {
                Render(window, frames);
                Button settings = view.FindControl<Button>("TemperatureButton") ?? throw new InvalidOperationException();
                if (settings.IsVisible)
                {
                    settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render(window, frames);
                }

                ComboBox chooser = view.FindControl<ComboBox>("ModelComboBox")
                    ?? throw new InvalidOperationException();
                chooser.SelectedItem.Should().BeSameAs(panel.SelectedModelChoice);
                ComboBox resolution = view.FindControl<ComboBox>("CodexResolutionComboBox") ?? throw new InvalidOperationException();
                resolution.IsEffectivelyVisible.Should().BeTrue();
                resolution.GetVisualAncestors().Should().NotContain(control => control is GenerationOptionSelector);
                resolution.Items.Cast<string>().Should().Equal("1K", "2K", "4K");
                resolution.SelectedItem.Should().Be("2K");
                resolution.SelectedItem = "4K";
                Render(window, frames);

                panel.SelectedCodexTextModel.Should().BeSameAs(textModel);
                panel.SelectedResolution.Should().Be("4K");
                panel.QualityLevels.Select(level => level.Value).Should().Equal("Low", "Medium", "High", "Xhigh", "Max");
                panel.SupportsComplexity.Should().BeTrue();
                panel.AdditionalOptions.Select(option => option.Name).Should().Equal(GenerationParameterNames.Background);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(640)]
    [InlineData(1180)]
    [InlineData(1600)]
    public async Task OpenAIOptions_WithPresetSize_KeepModelFieldsAndParallelCountAccessible(int width)
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), async () =>
        {
            using UniversalNanoBananaPanelViewModel panel = await CreateOpenAIPanelAsync();
            panel.SelectedResolution = "2K";
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Window window = Show(CreateScaledPanel(view, 1), width, 360);

            try
            {
                Render(window, frames);
                Grid row = view.FindControl<Grid>("GenerationParametersRow") ?? throw new InvalidOperationException();
                ComboBox count = view.FindControl<ComboBox>("GenerationCountComboBox") ?? throw new InvalidOperationException();
                count.Bounds.Width.Should().BeGreaterThan(60);
                Button settings = view.FindControl<Button>("TemperatureButton") ?? throw new InvalidOperationException();
                ContentControl inline = view.FindControl<ContentControl>("InlineGenerationOptionsHost") ?? throw new InvalidOperationException();
                if (!inline.IsVisible)
                {
                    settings.IsEffectivelyVisible.Should().BeTrue();
                    settings.Bounds.Width.Should().BeGreaterThan(0);
                    Grid slot = view.FindControl<Grid>("GenerationOptionsSlot") ?? throw new InvalidOperationException();
                    slot.Bounds.Width.Should().BeGreaterThanOrEqualTo(settings.Bounds.Width);
                }

                count.Bounds.Right.Should().BeLessThanOrEqualTo(row.Bounds.Width + 5);
                ComboBox resolution = view.FindControl<ComboBox>("ResolutionComboBox") ?? throw new InvalidOperationException();
                resolution.SelectedItem.Should().Be(panel.SelectedResolution);
                resolution.IsEffectivelyVisible.Should().BeTrue();
                panel.AdditionalOptions.Select(option => option.Name).Should().Equal(GenerationParameterNames.Background);
                GenerationAttachmentStripView attachments = view.GetVisualDescendants().OfType<GenerationAttachmentStripView>().Single();
                TextBox prompt = view.FindControl<TextBox>("PromptTextBox") ?? throw new InvalidOperationException();
                attachments.Bounds.Width.Should().Be(prompt.Bounds.Width);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static async Task<UniversalNanoBananaPanelViewModel> CreateOpenAIPanelAsync()
    {
        UniversalNanoBananaPanelViewModel panel = UniversalNanoBananaPanelViewModelTests.CreateViewModel(
            textProvider: TestLocalizationTextProvider.Russian);
        panel.SelectedModel = panel.AvailableModels.Single(model => model.Id == "gpt-image-2-6-sunburst");
        await panel.AttachImagesCommand.ExecuteAsync(new AttachedImageDto[]
        {
            new("source.png", GenerationImageContentTypes.Png, EncodedImageTestData.Create(1280, 720, SKColors.SlateGray))
        });

        return panel;
    }

    private static UniversalNanoBananaPanelViewModel CreateCodexPanel(ILocalizationTextProvider text)
    {
        LocalCodexSettings settings = new();
        ImageModelOptionCatalog catalog = new(settings);
        catalog.Initialize(ApiModelMetadataTestCatalog.LoadCatalog());
        UniversalNanoBananaPanelViewModel panel = UniversalNanoBananaPanelViewModelTests.CreateViewModel(
            imageModelOptionCatalog: catalog, localCodexSettings: settings, textProvider: text);
        panel.SelectedModel = panel.AvailableModels.Single(option => option.Id == LocalCodexImageModel.Id);
        LocalCodexTextModel model = new("gpt-6.1-sol", "GPT-6.1-Sol", new[] { "high", "xhigh" }, "xhigh");
        panel.CodexTextModels = new LocalCodexTextModel[] { model };
        panel.SelectedCodexTextModel = model;

        return panel;
    }

    private static double GetFreeRowWidth(Grid row)
    {
        ComboBox count = row.Children.OfType<ComboBox>().Single(field => field.Name == "GenerationCountComboBox");
        return row.ColumnDefinitions[Grid.GetColumn(count)].ActualWidth - count.DesiredSize.Width;
    }

    private static ComboBox[] GetVisibleFields(Grid row)
    {
        return row.GetVisualDescendants().OfType<ComboBox>()
            .Where(field => field.IsEffectivelyVisible)
            .OrderBy(field => field.TranslatePoint(default, row)?.X)
            .ToArray();
    }

    private static LayoutTransformControl CreateScaledPanel(NanoBanana2PanelView view, double uiScale)
    {
        Border border = new() { Child = view };
        border.Classes.Add("generation-panel");

        return new LayoutTransformControl { LayoutTransform = new ScaleTransform(uiScale, uiScale), Child = border };
    }

    private static void Render(Window window, TestUiFrameScheduler frames)
    {
        window.CaptureRenderedFrame();
        window.Dispatcher.RunJobs(DispatcherPriority.Loaded);
        window.UpdateLayout();
        window.CaptureRenderedFrame();

        if (frames.HasQueuedFrame)
        {
            frames.RunNextFrame(TimeSpan.Zero);
            frames.RunNextFrame(TimeSpan.FromSeconds(1d));
        }

        window.CaptureRenderedFrame();
    }
}
