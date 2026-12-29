using System.Text.Json;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Rendering.Tests.ViewModels.Generation;

public sealed partial class GenerationChatViewModelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenCommand_WithEarlierResponseInSameConversation_OpensRequestedSnapshot(bool middle)
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel first = await CompleteSingleResponseAsync(context, "Middle reply");
        GenerationItemViewModel last = await CompleteSingleResponseAsync(context, "Latest reply");
        GenerationItemViewModel requested = middle ? first : root;
        await context.Chat.OpenCommand.ExecuteAsync(last);

        await context.Chat.OpenCommand.ExecuteAsync(requested);

        context.Chat.Messages[^1].Text.Should().Be(middle ? "Middle reply" : "Root reply");
        context.Chat.Messages.Count.Should().Be(middle ? 4 : 2);
        await context.Chat.OpenCommand.ExecuteAsync(last);
        context.Chat.Messages[^1].Text.Should().Be("Latest reply");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SelectCommand_WithEarlierResponseInSameConversation_UsesItsHistoryAndGenerationTarget(bool middle, bool openHistory)
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel first = await CompleteSingleResponseAsync(context, "Middle reply");
        await CompleteSingleResponseAsync(context, "Latest reply");
        GenerationItemViewModel requested = middle ? first : root;
        await context.Chat.OpenBranchMapCommand.ExecuteAsync(null);
        GenerationChatBranchNodeViewModel node = context.Chat.BranchMap.Nodes.Single(candidate => candidate.Id == requested.Id);

        await context.Chat.BranchMap.SelectCommand.ExecuteAsync(node);

        context.Chat.Messages[^1].Text.Should().Be(middle ? "Middle reply" : "Root reply");
        context.Chat.BranchMap.Nodes.Single(candidate => candidate.IsCurrent).Id.Should().Be(requested.Id);

        if (openHistory)
        {
            await context.Chat.BranchMap.OpenNodeCommand.ExecuteAsync(node);
            context.Chat.BranchMap.IsOpen.Should().BeFalse();
            context.Chat.Messages[^1].Text.Should().Be(middle ? "Middle reply" : "Root reply");
        }
        else
        {
            GenerationChatBatch batch = await SubmitParallelAsync(context.Chat, CreateSingleResponseParameters("New branch"));
            batch.History.Messages[^1].Text.Should().Be(middle ? "Middle reply" : "Root reply");
            batch.Group?.SourceCardId.Should().Be(requested.Id);
            GenerationChatMessageViewModel reply = context.Chat.Messages[^1].Responses.Single();
            GenerationChatResult result = context.AddResultCard(batch, "New branch reply");
            await CompleteVariantAsync(reply, () => batch.Runs.Single().Complete(result));
            await context.Chat.ReturnToSourceCommand.ExecuteAsync(null);
            context.Chat.Messages[^1].Text.Should().Be(middle ? "Middle reply" : "Root reply");
            context.Chat.Messages[^1].Groups.Single().Group.Id.Should().Be(batch.Group?.Id ?? Guid.Empty);
        }
    }

    [Fact]
    public async Task OpenCommand_WithSavedGroupAfterContinuation_RestoresItsExactSourceAfterRestart()
    {
        using ChatContext original = new();
        GenerationItemViewModel root = await original.RestoreSourceAsync(original.CreateResult("Root reply"));
        await original.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel middle = await CompleteSingleResponseAsync(original, "Middle reply");
        GenerationChatBatch batch = await SubmitParallelAsync(original.Chat);
        GenerationChatResult result = original.AddResultCard(batch, "Variant reply");
        GenerationChatMessageViewModel reply = original.Chat.Messages[^1].Responses[0];
        await CompleteVariantAsync(reply, () => batch.Runs[0].Complete(result));
        batch.Runs[1].Complete(null);
        GenerationChatGroup group = batch.Group ?? throw new InvalidOperationException();
        GenerationChatHistory context = group.Context ?? throw new InvalidOperationException();
        GalleryItemState[] state = original.Gallery.Items.Select(card => GalleryItemStateTestFactory.CreateGenerated(
            id: card.Id, modelId: LocalCodexImageModel.Id, prompt: card.Prompt, imagePath: null,
            chatId: card.ChatId, chatResult: card.ChatResult,
            chatGroup: card.ChatGroup)).ToArray();
        state = JsonSerializer.Deserialize<GalleryItemState[]>(JsonSerializer.Serialize(state)) ?? throw new InvalidOperationException();
        using ChatContext restored = new();
        restored.Chats.Setup(store => store.LoadAsync(context.Id, It.IsAny<CancellationToken>())).ReturnsAsync(context);

        foreach (GenerationItemViewModel card in original.Gallery.Items)
        {
            if (card.ChatHistory is { } history)
            {
                restored.Chats.Setup(store => store.LoadAsync(history.Id, It.IsAny<CancellationToken>())).ReturnsAsync(history);
            }
        }

        await restored.Gallery.RestoreStateAsync(state, CancellationToken.None);
        await restored.Chat.OpenCommand.ExecuteAsync(restored.Gallery.Items.Single(card => card.Id == middle.Id));

        restored.Chat.Messages[^1].Groups.Should().ContainSingle();
        await restored.Chat.OpenGroupCommand.ExecuteAsync(restored.Chat.Messages[^1].Groups.Single());
        await restored.Chat.ReturnToSourceCommand.ExecuteAsync(null);
        restored.Chat.Messages[^1].Text.Should().Be("Middle reply");
        await restored.Chat.OpenCommand.ExecuteAsync(restored.Gallery.Items.Single(card => card.Id == root.Id));
        restored.Chat.Messages[^1].Groups.Should().BeEmpty();
        restored.Chats.Verify(store => store.LoadAsync(context.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OpenCommand_WithBackgroundMultiImageReply_KeepsExactHistoriesAndSurvivesDeletingOneImage()
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel middle = await CompleteSingleResponseAsync(context, "Middle reply");
        GenerationChatBatch pending = await SubmitParallelAsync(context.Chat, CreateSingleResponseParameters("Next request"));
        GenerationChatMessageViewModel reply = context.Chat.Messages[^1];
        GenerationItemViewModel other = context.AddSourceCard("Unrelated chat");
        await context.Chat.OpenCommand.ExecuteAsync(other);
        GenerationChatResult result = await context.AddResultCardsAsync(pending, 0, 3);

        pending.Runs.Single().Complete(result);
        await AsyncTestWaiter.WaitForConditionAsync(() => !reply.HasPendingResults, CancellationToken.None);

        context.Chat.Messages[0].Text.Should().Be(other.Prompt);
        await context.Chat.OpenCommand.ExecuteAsync(root);
        context.Chat.Messages.Should().HaveCount(2);
        context.Chat.Messages[^1].Text.Should().Be("Root reply");
        await context.Chat.OpenCommand.ExecuteAsync(middle);
        context.Chat.Messages.Should().HaveCount(4);
        context.Chat.Messages[^1].Text.Should().Be("Middle reply");
        GenerationItemViewModel firstImage = context.Gallery.Items.Single(card => card.Id == pending.Runs.Single().Id);
        await context.Chat.OpenCommand.ExecuteAsync(firstImage);
        context.Chat.Messages.Should().HaveCount(6);
        context.Chat.Messages[^1].Should().BeSameAs(reply);
        await context.Gallery.DeleteOrCancelCommand.ExecuteAsync(firstImage);
        context.Chat.HasChat.Should().BeTrue();
        GenerationItemViewModel surviving = context.Gallery.Items.First(card => card.ChatResult?.ResponseId == result.ResponseId);
        await context.Chat.OpenCommand.ExecuteAsync(surviving);
        context.Chat.Messages[^1].Should().BeSameAs(reply);
        reply.Images.Select(image => image.Reference).Should().Equal(result.Images);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveCommand_AfterOrdinaryContinuations_EditsOnlyTheOpenHistory(bool assistant)
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel middle = await CompleteSingleResponseAsync(context, "Middle reply");
        GenerationItemViewModel latest = await CompleteSingleResponseAsync(context, "Latest reply");
        int index = assistant ? 1 : 0;
        GenerationChatMessageViewModel message = context.Chat.Messages[index];
        string original = message.Text;
        message.EditCommand.Execute(null);
        message.EditText = "Edited original";

        await message.SaveCommand.ExecuteAsync(null);

        root.Prompt.Should().Be(middle.ChatHistory?.Messages[0].Text);
        middle.ChatHistory?.Messages[index].Text.Should().Be(original);
        middle.ChatHistory?.Messages.Should().HaveCount(4);
        middle.ChatHistory?.Messages[^1].Text.Should().Be("Middle reply");
        latest.ChatHistory?.Messages.Should().HaveCount(6);
        latest.ChatHistory?.Messages[index].Text.Should().Be("Edited original");
        latest.ChatHistory?.Messages[^1].Text.Should().Be("Latest reply");
        await context.Chat.OpenCommand.ExecuteAsync(root);
        context.Chat.Messages.Should().HaveCount(2);
        context.Chat.Messages[index].Text.Should().Be(original);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task SubmitAsync_AfterEditingAnEarlierTurn_UsesTheSavedTextAndImagesOfTheOpenChat(
        int count, bool deleteSource)
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Original reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel child = await CompleteSingleResponseAsync(context, "Child");

        if (deleteSource)
        {
            await context.Gallery.DeleteOrCancelCommand.ExecuteAsync(root);
        }

        GenerationChatMessageViewModel earlier = context.Chat.Messages[1];
        earlier.EditCommand.Execute(null);
        earlier.RemoveResultCommand.Execute(earlier.Images.Single());
        earlier.EditText = "Edited reply";
        await earlier.SaveCommand.ExecuteAsync(null);
        GenerationChatBatch next = await SubmitParallelAsync(context.Chat,
            CreateSingleResponseParameters("Continue") with { GenerationCount = count });

        foreach (GenerationChatRun run in next.Runs)
        {
            run.Complete(null);
        }

        child.ChatHistory?.Messages[1].Images.Should().BeEmpty();
        next.History.Messages[1].Images.Should().BeEmpty();
        next.History.Messages[1].Text.Should().Be("Edited reply");
        next.History.Messages[1].ResponseId.Should().Be(root.Id);
        next.History.Messages[^1].ResponseId.Should().Be(child.Id);
    }

    [Fact]
    public async Task DeleteOrCancelCommand_AfterContinuingTheParent_UpdatesAndThenRemovesTheEarlierGroup()
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationChatBatch batch = await SubmitParallelAsync(context.Chat);

        for (int index = 0; index < batch.Runs.Count; index++)
        {
            GenerationChatResult result = context.AddResultCard(batch, $"Variant {index}", index);
            GenerationChatRun run = batch.Runs[index];
            await CompleteVariantAsync(context.Chat.Messages[^1].Responses[index], () => run.Complete(result));
        }

        await context.Chat.ReturnToSourceCommand.ExecuteAsync(null);
        GenerationItemViewModel child = await CompleteSingleResponseAsync(context, "Child");
        GenerationChatMessageViewModel earlier = context.Chat.Messages[1];
        earlier.Groups.Single().CountText.Should().Contain("2 variants");

        await context.Gallery.DeleteOrCancelCommand.ExecuteAsync(context.Gallery.Items.Single(card => card.Id == batch.Runs[0].Id));
        earlier.Groups.Single().CountText.Should().Contain("1 variant");
        await context.Gallery.DeleteOrCancelCommand.ExecuteAsync(context.Gallery.Items.Single(card => card.Id == batch.Runs[1].Id));

        earlier.HasGroups.Should().BeFalse();
        context.Chat.Messages[^1].HistoryResponseId.Should().Be(child.Id);
        context.Chat.Messages.SelectMany(message => message.Groups).Should().BeEmpty();
    }

    private static NanoBanana2GenerationParameters CreateSingleResponseParameters(string prompt)
    {
        return new NanoBanana2GenerationParameters(LocalCodexImageModel.Option, "Codex", prompt,
            "auto", "auto", 0d, 1, Array.Empty<AttachedImageDto>());
    }

    private static async Task<GenerationItemViewModel> CompleteSingleResponseAsync(ChatContext context, string reply)
    {
        GenerationChatBatch batch = await SubmitParallelAsync(context.Chat, CreateSingleResponseParameters("Next request"));
        GenerationChatResult result = context.AddResultCard(batch, reply);
        await WaitForBusyChangeAsync(context.Chat, () => batch.Runs.Single().Complete(result));

        return context.Gallery.Items.Single(card => card.Id == batch.Runs.Single().Id);
    }
}
