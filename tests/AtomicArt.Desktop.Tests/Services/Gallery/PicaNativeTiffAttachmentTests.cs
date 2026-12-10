using Microsoft.Extensions.DependencyInjection;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using FluentAssertions;
using Moq;
using Pica.Protocol;
using Pica.Viewer;
using Pica.Viewer.Services;
using Pica.Viewer.Views;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Gallery;

public sealed class PicaNativeTiffAttachmentTests : DesktopControlTestBase
{
    public new static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<DesktopControlTestApplication>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    [Theory]
    [InlineData(AtomicArtPicaActions.AttachId, false)]
    [InlineData(AtomicArtPicaActions.AttachId, true)]
    [InlineData(AtomicArtPicaActions.OpenDlss5Id, false)]
    [InlineData(AtomicArtPicaActions.OpenDlss5Id, true)]
    public async Task DispatchCurrentImageAsync_WithNativeTiffNavigation_UsesOnlyDisplayedPageAndKeepsNavigation(string actionId, bool fastLoading)
    {
        await DispatchAsync(typeof(PicaNativeTiffAttachmentTests), async () =>
        {
            using TemporaryDirectory files = new(typeof(PicaNativeTiffAttachmentTests), actionId);
            string tiffPath = Path.Combine(files.DirectoryPath, "layers.tiff");
            string thumbnailPath = Path.Combine(files.DirectoryPath, "layers-preview.png");
            string nextPath = Path.Combine(files.DirectoryPath, "next.png");
            SKColor transparentBlue = new(0, 0, 255, 77);
            await File.WriteAllBytesAsync(tiffPath, await TiffTestImages.CreateAsync(
                EncodedImageTestData.Create(3, 2, SKColors.Red), EncodedImageTestData.Create(1, 4, transparentBlue)));
            await File.WriteAllBytesAsync(nextPath, EncodedImageTestData.Create(7, 5, SKColors.Green));
            await File.WriteAllBytesAsync(thumbnailPath, EncodedImageTestData.Create(9, 6, SKColors.Red));
            List<AttachedImageDto> attachments = [];
            List<byte[]> dlssImages = [];
            AsyncRelayCommand<IReadOnlyList<AttachedImageDto>?> attach = new(images =>
            {
                attachments.AddRange(images ?? Array.Empty<AttachedImageDto>());
                return Task.CompletedTask;
            });
            PicaViewerSessionTestDependencies dependencies = new();
            dependencies.TrustedImageFileService.Setup(service => service.GetTrustedImagePath(It.IsAny<string>(), "model"))
                .Returns((string path, string _) => path);
            dependencies.TrustedImageFileService.Setup(service => service.GetTrustedImagePathOrDefault(thumbnailPath, "model"))
                .Returns(thumbnailPath);
            dependencies.UiThreadDispatcher.Setup(dispatcher => dispatcher.InvokeAsync(It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>()))
                .Returns((Func<Task> action, CancellationToken _) => action());
            dependencies.Dlss5SourceOpener.Setup(opener => opener.OpenFromImagePathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string path, CancellationToken _) =>
                {
                    dlssImages.Add(File.ReadAllBytes(path));
                    return Task.FromResult(true);
                });
            Guid tiffId = Guid.Parse("11111111-1111-1111-1111-111111111111");
            GalleryImageViewerItem[] items =
            [
                new GalleryImageViewerItem(tiffId, new GalleryFileImageViewerSource("model", tiffPath, thumbnailPath)),
                new GalleryImageViewerItem(Guid.Parse("22222222-2222-2222-2222-222222222222"),
                    new GalleryFileImageViewerSource("model", nextPath))
            ];
            GalleryImageViewerRequest request = new(new GalleryStaticImageViewerItemsSource(items), tiffId, attach);
            await using PicaViewerSession session = dependencies.CreateSession();
            await session.PrepareAsync(request, CancellationToken.None);
            PicaViewerRequest prepared = session.Request ?? throw new InvalidOperationException("The viewer request is missing.");
            ServiceCollection services = new();
            services.AddLogging();
            services.AddPicaViewer();
            Mock<IImageViewerStateService> state = new();
            state.Setup(service => service.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ImageViewerState
            {
                IsFastLoadingEnabled = fastLoading,
                IsWindowed = true,
                RememberWindowPlacement = true,
                AutoHideWindowTitleBar = false,
                WindowWidth = 640d,
                WindowHeight = 480d
            });
            services.AddSingleton(state.Object);
            await using ServiceProvider provider = services.BuildServiceProvider();
            ImageViewerWindow window = await provider.GetRequiredService<IImageViewerWindowFactory>()
                .CreateAsync(prepared, session, CancellationToken.None);
            session.AttachWindow(window);
            Control viewerContent = window.Content as Control ?? throw new InvalidOperationException("The viewer content is missing.");
            Image viewerImage = viewerContent.FindControl<Image>("ImageControl") ?? throw new InvalidOperationException("The viewer image is missing.");
            List<PixelSize> displayedSizes = [];
            viewerImage.PropertyChanged += (_, change) =>
            {
                if (change.Property == Image.SourceProperty && viewerImage.Source is Bitmap bitmap)
                {
                    displayedSizes.Add(bitmap.PixelSize);
                }
            };
            window.Show();
            window.CaptureRenderedFrame()?.Dispose();

            try
            {
                Control content = window.Content as Control ?? throw new InvalidOperationException("The viewer content is missing.");
                Image image = content.FindControl<Image>("ImageControl") ?? throw new InvalidOperationException("The image is missing.");
                Control loading = content.FindControl<Control>("AnimationLoadingIndicatorControl")
                    ?? throw new InvalidOperationException("The loading indicator is missing.");
                await WaitForImageAsync(image, loading, new PixelSize(6, 4));
                if (fastLoading)
                {
                    displayedSizes.Should().Contain(new PixelSize(9, 6));
                }

                Navigate(window, RawInputModifiers.Shift);
                await WaitForImageAsync(image, loading, new PixelSize(3, 2));
                PicaActionDefinition action = prepared.Actions.Single(candidate => candidate.Id == actionId);

                ClickAction(window, action);
                if (actionId == AtomicArtPicaActions.AttachId)
                {
                    Navigate(window, RawInputModifiers.Shift);
                }

                await AsyncTestWaiter.WaitForConditionAsync(() => attachments.Count + dlssImages.Count == 1, CancellationToken.None);

                byte[] firstContent = actionId == AtomicArtPicaActions.AttachId ? attachments.Single().Content : dlssImages.Single();
                using SKBitmap first = SKBitmap.Decode(firstContent);
                first.Width.Should().Be(3);
                first.Height.Should().Be(2);
                first.GetPixel(0, 0).Should().Be(SKColors.Red);

                if (actionId == AtomicArtPicaActions.AttachId)
                {
                    await WaitForImageAsync(image, loading, new PixelSize(1, 4));
                    ClickAction(window, action);
                    await AsyncTestWaiter.WaitForConditionAsync(() => attachments.Count == 2, CancellationToken.None);

                    attachments.Should().HaveCount(2);
                    attachments.Should().OnlyContain(attachment => attachment.ContentType == GenerationImageContentTypes.Png);
                    using SKBitmap second = SKBitmap.Decode(attachments[1].Content);
                    second.Width.Should().Be(1);
                    second.Height.Should().Be(4);
                    second.GetPixel(0, 0).Alpha.Should().Be(77);
                    Navigate(window, RawInputModifiers.None);
                    await WaitForImageAsync(image, loading, new PixelSize(7, 5));
                }
            }
            finally
            {
                if (window.IsVisible)
                {
                    window.Close();
                }

                await window.CloseCleanupCompletion;
            }
        });
    }

    private static Task WaitForImageAsync(Image image, Control loading, PixelSize size)
    {
        return AsyncTestWaiter.WaitForConditionAsync(() => image.Dispatcher.Invoke(() => image.Source is Bitmap bitmap
            && bitmap.PixelSize == size && !loading.IsVisible), CancellationToken.None);
    }

    private static void ClickAction(ImageViewerWindow window, PicaActionDefinition action)
    {
        Button button = window.GetVisualDescendants().OfType<Button>()
            .First(candidate => candidate.Tag is PicaActionDefinition definition && definition.Id == action.Id);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Navigate(ImageViewerWindow window, RawInputModifiers modifiers)
    {
        window.KeyPress(Key.D, modifiers, PhysicalKey.D, "d");
        window.KeyRelease(Key.D, modifiers, PhysicalKey.D, "d");
    }
}
