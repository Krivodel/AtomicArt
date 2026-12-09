using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Desktop.Controls.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests;
using AtomicArt.Desktop.Tests.Common;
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
            panel.SelectedCodexSkill = panel.CodexSkills.Single(skill => skill.Value == ImageGenCodexSkillDefinition.SkillId);
            TestUiFrameScheduler frames = new();
            NanoBanana2PanelView view = new(frames) { DataContext = panel };
            Grid row = view.FindControl<Grid>("GenerationParametersRow")
                ?? throw new InvalidOperationException("The parameter row was not found.");
            ComboBox textModel = row.Children.OfType<ComboBox>().Single(child => child.IsVisible && Grid.GetColumn(child) == 2);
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

    [Fact]
    public async Task CodexOptions_WhenLabelsFinishLoadingAfterFirstLayout_ShowInlineWithoutResizing()
    {
        await DispatchAsync(typeof(NanoBanana2PanelLayoutTests), () =>
        {
            const double PanelWidth = 949.6363636363631d;
            const double UiScale = 1.1d;
            string label = GenerationUiLocalizationKeys.Thinking.ExtraHigh;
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
