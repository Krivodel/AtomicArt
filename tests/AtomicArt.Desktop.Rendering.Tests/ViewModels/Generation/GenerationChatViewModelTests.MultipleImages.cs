using System.Text.Json;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FluentAssertions;
using Moq;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Desktop.Views.Generation;

namespace AtomicArt.Desktop.Rendering.Tests.ViewModels.Generation;

public sealed partial class GenerationChatViewModelTests
{
    [Fact]
    public async Task ChatView_WithImageVariants_DoesNotPaintHiddenCaptionsOverTheImages()
    {
        await DispatchAsync(typeof(GenerationChatCaptionTestApplication), async () =>
        {
            using ChatContext context = new();
            await context.Chat.OpenCommand.ExecuteAsync(await context.RestoreSourceAsync());
            using GenerationReferencePreviewLoader loader = context.CreateDelayedPreviewLoader(new TaskCompletionSource(), Task.CompletedTask,
                color: SKColors.Transparent);
            GenerationChatView view = new() { DataContext = context.Chat, PreviewLoader = loader };
            Window window = Show(view, 1000d, 900d);

            try
            {
                await WaitForFramesAsync(window, () => view.IsPresented);
                GenerationChatBatch batch = await SubmitParallelAsync(context.Chat);
                GenerationChatResult first = await context.AddResultCardsAsync(batch, 0, 3);
                GenerationChatResult second = await context.AddResultCardsAsync(batch, 1, 2);
                first = first with { Text = string.Join(" ", Enumerable.Repeat("Unwanted caption", 40)) };
                second = second with { Text = first.Text };
                await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[0].Complete(first));
                await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[1].Complete(second));
                TimeSpan fade = Assert.IsType<TimeSpan>(view.FindResource("GenerationChatEditorFadeDuration"));
                await Task.Delay(fade * 3);
                window.CaptureRenderedFrame()?.Dispose();
                GenerationChatMessageViewModel message = context.Chat.Messages.Last();
                GenerationChatMessageView reply = view.GetVisualDescendants().OfType<GenerationChatMessageView>()
                    .Single(control => ReferenceEquals(control.DataContext, message));
                Border bubble = reply.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("generation-chat-bubble"));
                Avalonia.Point origin = bubble.TranslatePoint(default, window) ?? throw new InvalidOperationException();
                using Bitmap actualFrame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException();
                SaveRenderedFrame(actualFrame, "variants-hidden-captions.png");
                using SKBitmap actual = CaptureRenderedBitmap(window);

                foreach (GenerationChatMessageViewModel response in message.Responses)
                {
                    response.Text = string.Empty;
                }

                window.CaptureRenderedFrame()?.Dispose();
                using SKBitmap expected = CaptureRenderedBitmap(window);
                int differentPixels = 0;

                for (int y = Math.Max(0, (int)origin.Y); y < Math.Min(actual.Height, origin.Y + bubble.Bounds.Height); y++)
                {
                    for (int x = Math.Max(0, (int)origin.X); x < Math.Min(actual.Width, origin.X + bubble.Bounds.Width); x++)
                    {
                        if (actual.GetPixel(x, y) != expected.GetPixel(x, y))
                        {
                            differentPixels++;
                        }
                    }
                }

                differentPixels.Should().Be(0, "hidden captions must not contribute pixels to the image response");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task SubmitAsync_WithOrdinaryReplyThenExplicitVariants_KeepsOnlyTheExplicitRunsInTheGroup()
    {
        using ChatContext context = new();
        GenerationItemViewModel source = await context.RestoreSourceAsync();
        await context.Chat.OpenCommand.ExecuteAsync(source);
        NanoBanana2GenerationParameters ordinary = new(LocalCodexImageModel.Option, "Codex", "Send the previous images",
            "auto", "auto", 0d, 1, Array.Empty<AttachedImageDto>());
        GenerationChatBatch first = await SubmitParallelAsync(context.Chat, ordinary);
        GenerationChatBatch variants = await SubmitParallelAsync(context.Chat);

        first.Group.Should().BeNull();
        variants.Group.Should().NotBeNull();
        GetReplies(context.Chat).Length.Should().Be(2);
        await context.Chat.ReturnToSourceCommand.ExecuteAsync(null);
        context.Chat.Messages.Last().Groups.Should().BeEmpty();
        context.Chat.Messages[1].Groups.Should().ContainSingle();
        GenerationChatResult result = await context.AddResultCardsAsync(first, 0, 3);
        await WaitForBusyChangeAsync(context.Chat, () => first.Runs[0].Complete(result));

        context.Chat.Messages.Last().Images.Should().HaveCount(3);
        context.Chat.Messages.Last().CanChooseVariant.Should().BeFalse();
        context.Chat.Messages.Last().Groups.Should().BeEmpty();
        context.Chat.Messages[1].Groups.Single().CountText.Should().Contain("2 variants");

        foreach (GenerationChatRun run in variants.Runs)
        {
            run.Complete(null);
        }
    }

    [Fact]
    public async Task OpenGroupAsync_AfterDeletingOnePngAndRestarting_RestoresTwoCompleteVariants()
    {
        using ChatContext original = new();
        GenerationItemViewModel source = await original.RestoreSourceAsync();
        await original.Chat.OpenCommand.ExecuteAsync(source);
        GenerationChatBatch batch = await SubmitParallelAsync(original.Chat);
        GenerationChatResult first = await original.AddResultCardsAsync(batch, 0, 3);
        GenerationChatResult second = await original.AddResultCardsAsync(batch, 1, 2);
        await WaitForBusyChangeAsync(original.Chat, () => batch.Runs[0].Complete(first));
        await WaitForBusyChangeAsync(original.Chat, () => batch.Runs[1].Complete(second));
        await original.Gallery.DeleteOrCancelCommand.ExecuteAsync(original.Gallery.Items.Single(card => card.Id == batch.Runs[0].Id));
        GetReplies(original.Chat).Count(reply => reply.CanChooseVariant).Should().Be(2);
        using ChatContext restored = new();

        foreach (GenerationItemViewModel card in original.Gallery.Items)
        {
            if (card.ChatHistory is { } history)
            {
                restored.Chats.Setup(store => store.LoadAsync(history.Id, It.IsAny<CancellationToken>())).ReturnsAsync(history);
            }
        }

        GenerationChatHistory groupContext = batch.Group?.Context ?? throw new InvalidOperationException();
        restored.Chats.Setup(store => store.LoadAsync(groupContext.Id, It.IsAny<CancellationToken>())).ReturnsAsync(groupContext);
        GalleryItemState[] state = JsonSerializer.Deserialize<GalleryItemState[]>(JsonSerializer.Serialize(
            original.Gallery.Items.Select(card => card.CreateState()).ToArray())) ?? throw new InvalidOperationException();
        await restored.Gallery.RestoreStateAsync(state, CancellationToken.None);
        await restored.Chat.OpenCommand.ExecuteAsync(restored.Gallery.Items.Single(card => card.Id == source.Id));

        GenerationChatGroupViewModel link = restored.Chat.Messages.Last().Groups.Single();
        link.CountText.Should().Contain("2 variants");
        await restored.Chat.OpenGroupCommand.ExecuteAsync(link);

        GenerationChatMessageViewModel[] replies = GetReplies(restored.Chat);
        replies.Select(reply => reply.Images.Count).Should().Equal(3, 2);
        replies.Select(reply => reply.Text).Should().Equal(first.Text, second.Text);
        await restored.Chat.ChooseVariantCommand.ExecuteAsync(replies[0]);
        restored.Chat.Messages.Last().Images.Select(image => image.Reference).Should().Equal(first.Images);
        await restored.Chat.OpenBranchMapCommand.ExecuteAsync(null);
        restored.Chat.BranchMap.Nodes.Should().HaveCount(3).And.OnlyContain(node => !node.IsDeleted);
    }

    [Fact]
    public async Task SubmitAsync_WithTwoMultiImageResults_ShowsOneReplyPerRunAndOpensItsFullChat()
    {
        using ChatContext context = new();
        GenerationItemViewModel source = await context.RestoreSourceAsync();
        await context.Chat.OpenCommand.ExecuteAsync(source);
        GenerationChatBatch batch = await SubmitParallelAsync(context.Chat);
        GenerationChatResult first = await context.AddResultCardsAsync(batch, 0, 3);
        GenerationChatResult second = await context.AddResultCardsAsync(batch, 1, 2);

        await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[1].Complete(second));
        await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[0].Complete(first));

        GenerationChatMessageViewModel[] replies = GetReplies(context.Chat);
        replies.Should().HaveCount(2);
        replies.Select(reply => reply.Text).Should().Equal(first.Text, second.Text);
        replies.Select(reply => reply.Images.Count).Should().Equal(3, 2);
        replies.Select(reply => reply.ImageSet.ColumnCount).Should().Equal(3, 2);
        replies.Should().OnlyContain(reply => reply.CanChooseVariant);
        context.Gallery.Items.Should().HaveCount(6);
        await context.Chat.ReturnToSourceCommand.ExecuteAsync(null);
        context.Chat.Messages.Last().Groups.Single().CountText.Should().Contain("2 variants");
        await context.Chat.OpenGroupCommand.ExecuteAsync(context.Chat.Messages.Last().Groups.Single());
        await context.Chat.ChooseVariantCommand.ExecuteAsync(replies[0]);
        context.Chat.Messages.Last().Images.Select(image => image.Reference).Should().Equal(first.Images);
        context.Chat.Messages.Last().Text.Should().Be(first.Text);
        context.Chat.Messages.Last().ShowsText.Should().BeTrue();
        await context.Chat.OpenBranchMapCommand.ExecuteAsync(null);
        context.Chat.BranchMap.Nodes.Should().HaveCount(3);
        context.Chat.BranchMap.Nodes.Count(node => node.ParentId == source.Id).Should().Be(2);
        GenerationChatResult restored = JsonSerializer.Deserialize<GenerationChatResult>(JsonSerializer.Serialize(first))
            ?? throw new InvalidOperationException();
        restored.ResponseId.Should().Be(batch.Runs[0].Id);
        restored.Images.Should().Equal(first.Images);
    }

    [Fact]
    public async Task SubmitAsync_WithOneResponseContainingThreePreviousImages_ContinuesTheSameChatWithoutVariants()
    {
        using ChatContext context = new();
        GenerationItemViewModel source = await context.RestoreSourceAsync();
        await context.Chat.OpenCommand.ExecuteAsync(source);
        NanoBanana2GenerationParameters parameters = new(LocalCodexImageModel.Option, "Codex", "Send the three previous images",
            "auto", "auto", 0d, 1, Array.Empty<AttachedImageDto>());
        GenerationChatBatch batch = await SubmitParallelAsync(context.Chat, parameters);
        GenerationChatResult result = await context.AddResultCardsAsync(batch, 0, 3);

        await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[0].Complete(result));

        batch.Group.Should().BeNull();
        result.ConversationId.Should().Be(source.Id);
        context.Chat.Messages.Last().Images.Should().HaveCount(3);
        context.Chat.Messages.Should().OnlyContain(message => !message.CanChooseVariant && !message.IsVariantChoice && !message.HasGroups);
        context.Chat.CanAddVariants.Should().BeFalse();
        await context.Chat.OpenBranchMapCommand.ExecuteAsync(null);
        context.Chat.BranchMap.Nodes.Select(node => node.Id).Should().Equal(source.Id, batch.Runs[0].Id);
        context.Chat.BranchMap.Nodes.Single(node => node.Id == batch.Runs[0].Id).ParentId.Should().Be(source.Id);
        context.Chat.BranchMap.CloseCommand.Execute(null);
        await context.Chat.OpenCommand.ExecuteAsync(source);
        context.Chat.Messages.Should().HaveCount(2);

        foreach (GenerationItemViewModel card in context.Gallery.Items.Where(card => card.Id != source.Id).ToArray())
        {
            await context.Chat.OpenCommand.ExecuteAsync(card);
            context.Chat.Messages.Last().Images.Select(image => image.Reference).Should().Equal(result.Images);
        }
    }

    [Fact]
    public async Task ChatView_WithTwoMultiImageVariants_RendersOneMessageWithSharedActionsAndOpensTheClickedImage()
    {
        await DispatchAsync(typeof(GenerationChatViewModelTests), async () =>
        {
            using ChatContext context = new();
            await context.Chat.OpenCommand.ExecuteAsync(await context.RestoreSourceAsync());
            GenerationChatView view = new() { DataContext = context.Chat };
            Window window = Show(view, 1000d, 900d);

            try
            {
                await WaitForFramesAsync(window, () => view.IsPresented);
                GenerationChatBatch batch = await SubmitParallelAsync(context.Chat);
                GenerationChatResult first = await context.AddResultCardsAsync(batch, 0, 3);
                GenerationChatResult second = await context.AddResultCardsAsync(batch, 1, 2);
                await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[0].Complete(first));
                await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[1].Complete(second));
                await WaitForFramesAsync(window, () => view.GetVisualDescendants().OfType<Button>()
                    .Count(button => ReferenceEquals(button.Command, context.Chat.ChooseVariantCommand) && button.IsVisible) == 2);
                window.CaptureRenderedFrame();
                GenerationChatMessageViewModel groupedMessage = context.Chat.Messages.Last();
                groupedMessage.Responses.Should().HaveCount(2);
                groupedMessage.Snapshot().Images.Should().HaveCount(5);
                groupedMessage.Text.Should().Be(first.Text + Environment.NewLine + Environment.NewLine + second.Text);
                GenerationChatMessageView bubble = view.GetVisualDescendants().OfType<GenerationChatMessageView>()
                    .Single(control => ReferenceEquals(control.DataContext, groupedMessage));
                bubble.GetVisualDescendants().OfType<Border>().Count(border => border.Classes.Contains("generation-chat-bubble"))
                    .Should().Be(1);
                bubble.GetVisualDescendants().OfType<StackPanel>().Count(panel => panel.Classes.Contains("generation-chat-tools"))
                    .Should().Be(1);
                bubble.GetVisualDescendants().OfType<GenerationChatResponseView>().Should().HaveCount(2);
                foreach (GenerationChatResponseView response in bubble.GetVisualDescendants().OfType<GenerationChatResponseView>())
                {
                    response.GetVisualDescendants().OfType<GenerationChatReveal>().First().ContentVisible.Should().BeFalse();
                    response.GetVisualDescendants().OfType<TextBox>().Single().IsVisible.Should().BeFalse();
                }

                GenerationChatMessageViewModel reply = GetReplies(context.Chat).Single(message => message.ResponseId == batch.Runs[0].Id);

                await reply.OpenResultCommand.ExecuteAsync(reply.Images[1]);

                context.ImageViewer.Verify(viewer => viewer.OpenAsync(
                    It.Is<GalleryImageViewerRequest>(request =>
                        request.ItemsSource.GetItems().Count == 3 && request.SelectedItemId == request.ItemsSource.GetItems()[1].Id),
                    It.IsAny<CancellationToken>()), Times.Once);

                await context.Chat.ChooseVariantCommand.ExecuteAsync(reply);
                GenerationChatMessageViewModel fullReply = context.Chat.Messages.Last();
                await WaitForFramesAsync(window, () => view.IsPresented && view.GetVisualDescendants()
                    .OfType<GenerationChatMessageView>().Any(control => ReferenceEquals(control.DataContext, fullReply)));
                GenerationChatMessageView fullMessage = view.GetVisualDescendants().OfType<GenerationChatMessageView>()
                    .Single(control => ReferenceEquals(control.DataContext, fullReply));
                TextBox editor = fullMessage.FindControl<TextBox>("MessageEditor") ?? throw new InvalidOperationException();
                editor.Text.Should().Be(first.Text);
                editor.GetVisualAncestors().OfType<GenerationChatReveal>().First().ContentVisible.Should().BeTrue();
                editor.Bounds.Height.Should().BeGreaterThan(0d);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
