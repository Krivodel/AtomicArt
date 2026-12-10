using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.Services;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.Views.Gallery;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Desktop.Tests.Views.Gallery;

public sealed class GalleryPreviewTransparencyTests : DesktopControlTestBase
{
    public new static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<DesktopControlTestApplication>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    [Theory]
    [InlineData(0d, 1d)]
    [InlineData(0.25d, 1d)]
    [InlineData(0.5d, 1d)]
    [InlineData(0d, 1.25d)]
    [InlineData(0.5d, 1.5d)]
    [InlineData(0.25d, 1.75d)]
    public async Task Checkerboard_WithFractionalPositionAndDisplayScaling_HasSharpEdges(double offset, double scaling)
    {
        await DispatchAsync(typeof(GalleryPreviewTransparencyTests), () =>
        {
            using MemoryStream source = new(EncodedImageTestData.Create(1, 1, SKColors.Transparent), writable: false);
            using Bitmap bitmap = new(source);
            GenerationItemViewModel item = new(GenerationItemDtoTestFactory.Create(), 0, "source.png",
                GenerationItemStatusDescriptorRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);
            GenerationPreviewControl control = new() { DataContext = item, PreviewSize = 241d };
            Window window = Show(control, 241d, 241d);

            try
            {
                window.SetRenderScaling(scaling);
                Image preview = control.FindControl<Image>("PreviewImage")
                    ?? throw new InvalidOperationException("The preview image is missing.");
                preview.Source = bitmap;
                Border pattern = control.FindControl<Border>("PreviewSurface")
                    ?? throw new InvalidOperationException("The checkerboard is missing.");
                pattern.RenderTransform = new TranslateTransform(offset, offset);
                using SKBitmap rendered = CaptureRenderedBitmap(window);
                HashSet<SKColor> colors = [];

                for (int y = 10; y < 230; y++)
                {
                    for (int x = 10; x < 230; x++)
                    {
                        colors.Add(rendered.GetPixel(x, y));
                    }
                }

                colors.Should().HaveCount(2);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Preview_WithUnloadedOrClearedImage_DoesNotShowCheckerboard()
    {
        await DispatchAsync(typeof(GalleryPreviewTransparencyTests), () =>
        {
            using MemoryStream source = new(EncodedImageTestData.Create(1, 1, SKColors.Transparent), writable: false);
            using Bitmap bitmap = new(source);
            GenerationItemViewModel item = new(GenerationItemDtoTestFactory.Create(), 0, "source.png",
                GenerationItemStatusDescriptorRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);
            GenerationPreviewControl control = new() { DataContext = item, PreviewSize = 100d };
            Window window = Show(control, 100d, 100d);

            try
            {
                Border pattern = control.FindControl<Border>("PreviewSurface")
                    ?? throw new InvalidOperationException("The checkerboard is missing.");
                Image preview = control.FindControl<Image>("PreviewImage")
                    ?? throw new InvalidOperationException("The preview image is missing.");

                pattern.Classes.Should().NotContain("has-transparency");
                preview.Source = bitmap;
                pattern.Classes.Should().Contain("has-transparency");
                preview.Source = null;
                pattern.Classes.Should().NotContain("has-transparency");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Preview_WithOpaqueImage_KeepsOriginalSingleImageSurface()
    {
        await DispatchAsync(typeof(GalleryPreviewTransparencyTests), () =>
        {
            using MemoryStream source = new(EncodedImageTestData.Create(1, 1, SKColors.Red, SKEncodedImageFormat.Jpeg), writable: false);
            using Bitmap bitmap = new(source);
            GenerationItemViewModel item = new(GenerationItemDtoTestFactory.Create(), 0, "source.jpg",
                GenerationItemStatusDescriptorRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);
            GenerationPreviewControl control = new() { DataContext = item, PreviewSize = 100d };
            Window window = Show(control, 100d, 100d);

            try
            {
                Border surface = control.FindControl<Border>("PreviewSurface")
                    ?? throw new InvalidOperationException("The preview surface is missing.");
                Image preview = control.FindControl<Image>("PreviewImage")
                    ?? throw new InvalidOperationException("The preview image is missing.");
                IBrush? originalBackground = surface.Background;

                preview.Source = bitmap;

                surface.Child.Should().BeSameAs(preview);
                surface.Classes.Should().NotContain("has-transparency");
                surface.Background.Should().BeSameAs(originalBackground);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Preview_WithTransparentPixels_ShowsPicaCheckerboardAndKeepsOpaquePixels()
    {
        await DispatchAsync(typeof(GalleryPreviewTransparencyTests), () =>
        {
            using SKBitmap pixels = new(40, 40);
            using SKCanvas canvas = new(pixels);
            canvas.Clear(SKColors.Transparent);
            using SKPaint paint = new() { Color = SKColors.Red };
            canvas.DrawRect(0, 0, 20, 40, paint);
            using SKImage source = SKImage.FromBitmap(pixels);
            using SKData encoded = source.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("The test preview must encode.");
            using Stream content = encoded.AsStream();
            using Bitmap bitmap = new(content);
            GenerationItemViewModel item = new(GenerationItemDtoTestFactory.Create(), 0, "source.png",
                GenerationItemStatusDescriptorRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);
            GenerationPreviewControl control = new() { DataContext = item, PreviewSize = 100d };
            Window window = Show(control, 100d, 100d);

            try
            {
                Image preview = control.FindControl<Image>("PreviewImage")
                    ?? throw new InvalidOperationException("The preview image is missing.");
                preview.Source = bitmap;

                using SKBitmap rendered = CaptureRenderedBitmap(window);

                Color light = control.FindResource("ViewerCheckerboardLightColor") is Color lightColor
                    ? lightColor : throw new InvalidOperationException("The light checkerboard color is missing.");
                Color dark = control.FindResource("ViewerCheckerboardDarkColor") is Color darkColor
                    ? darkColor : throw new InvalidOperationException("The dark checkerboard color is missing.");
                rendered.GetPixel(20, 22).Should().Be(SKColors.Red);
                rendered.GetPixel(72, 22).Should().Be(new SKColor(light.R, light.G, light.B, light.A));
                rendered.GetPixel(77, 22).Should().Be(new SKColor(dark.R, dark.G, dark.B, dark.A));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
