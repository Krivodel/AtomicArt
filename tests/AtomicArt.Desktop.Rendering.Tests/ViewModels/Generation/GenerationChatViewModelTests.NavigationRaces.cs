using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Generation.State;
using AtomicArt.Desktop.Tests.ViewModels.Generation;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Rendering.Tests.ViewModels.Generation;

public sealed partial class GenerationChatViewModelTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Collapse_WhenLoadingAnotherChat_KeepsTheOriginalChatClosed(bool group, bool toggle)
    {
        using ChatContext context = new();
        GenerationItemViewModel source = await context.RestoreSourceAsync(context.CreateResult("Source"));
        await context.Chat.OpenCommand.ExecuteAsync(source);
        GenerationChatBatch batch = await SubmitParallelAsync(context.Chat);
        GenerationChatResult result = context.AddResultCard(batch, "First choice");
        await CompleteVariantAsync(context.Chat.Messages[^1].Responses[0], () => batch.Runs[0].Complete(result));
        await WaitForBusyChangeAsync(context.Chat, () => batch.Runs[1].Complete(null));
        await context.Chat.ReturnToSourceCommand.ExecuteAsync(null);
        GenerationItemViewModel other = context.Gallery.Items.Single(card => card.Id == batch.Runs[0].Id);
        long version = context.Chat.ConversationVersion;
        TaskCompletionSource<bool> apply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Panel.Setup(panel => panel.TryApplyPresetAsync(It.IsAny<GenerationPanelPreset>(), It.IsAny<CancellationToken>()))
            .Returns(apply.Task);

        Task opening = group
            ? context.Chat.OpenGroupCommand.ExecuteAsync(context.Chat.Messages[^1].Groups.Single())
            : context.Chat.OpenCommand.ExecuteAsync(other);
        opening.IsCompleted.Should().BeFalse();
        (toggle ? context.Chat.ToggleCommand : context.Chat.CollapseCommand).Execute(null);
        apply.SetResult(true);
        await opening;

        context.Chat.IsExpanded.Should().BeFalse();
        context.Chat.IsLoading.Should().BeFalse();
        context.Chat.ConversationVersion.Should().Be(version);
        context.Chat.Messages[^1].Text.Should().Be("Source");
    }

    [Fact]
    public async Task OpenCommand_WithPendingContinuation_KeepsOneEditableSessionAfterCompletion()
    {
        using ChatContext context = new();
        GenerationItemViewModel source = await context.RestoreSourceAsync(context.CreateResult("Source"));
        await context.Chat.OpenCommand.ExecuteAsync(source);
        GenerationChatBatch batch = await SubmitParallelAsync(context.Chat, CreateSingleResponseParameters("Pending"));
        GenerationChatMessageViewModel reply = context.Chat.Messages[^1];
        GenerationItemViewModel pending = context.AddPendingCard(batch);
        await context.Chat.OpenCommand.ExecuteAsync(context.AddSourceCard("Other"));

        await context.Chat.OpenCommand.ExecuteAsync(pending);
        context.Chat.Messages[^1].Should().BeSameAs(reply);
        GenerationChatRun run = batch.Runs.Single();
        GenerationChatResult result = context.CompletePendingCard(pending, run, "Completed");
        await WaitForBusyChangeAsync(context.Chat, () => run.Complete(result));
        reply.EditCommand.Execute(null);
        reply.EditText = "Edited";
        await reply.SaveCommand.ExecuteAsync(null);
        await context.Chat.OpenCommand.ExecuteAsync(source);
        await context.Chat.OpenCommand.ExecuteAsync(pending);

        context.Chat.Messages[^1].Should().BeSameAs(reply);
        context.Chat.Messages[^1].Text.Should().Be("Edited");
        pending.ChatHistory?.Messages[^1].Text.Should().Be("Edited");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task GenerateCommand_WhenNavigationOvertakesPreparation_KeepsTheOriginalDestination(
        bool fromGallery, bool fromMap)
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel next = await CompleteSingleResponseAsync(context, "Next reply");
        await context.Chat.OpenCommand.ExecuteAsync(root);
        if (fromGallery)
        {
            context.Chat.Collapse();
        }
        else if (fromMap)
        {
            await context.Chat.OpenBranchMapCommand.ExecuteAsync(null);
            await context.Chat.BranchMap.SelectCommand.ExecuteAsync(context.Chat.BranchMap.Nodes.Single(node => node.Card == root));
        }

        TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<IGenerationPanelStateService> state = new();
        Mock<IGenerationRunDispatcher> dispatcher = new();
        List<GenerationRunRequest> requests = [];
        dispatcher.Setup(service => service.EnqueueAsync(It.IsAny<GenerationRunRequest>(), It.IsAny<CancellationToken>()))
            .Callback<GenerationRunRequest, CancellationToken>((request, _) => requests.Add(request))
            .Returns(Task.CompletedTask);
        LocalCodexSettings settings = new();
        using UniversalNanoBananaPanelViewModel panel = UniversalNanoBananaPanelViewModelTests.CreateViewModel(
            imageModelOptionCatalog: new ImageModelOptionCatalog(settings), dispatcher: dispatcher.Object,
            generationPanelStateService: state.Object, localCodexSettings: settings);
        panel.ConnectChat(context.Chat);
        panel.Prompt = "Original prompt";
        state.Setup(service => service.SaveAsync(It.IsAny<string>(), It.IsAny<GenerationPanelState>(), It.IsAny<CancellationToken>()))
            .Returns(saved.Task);

        Task generating = panel.GenerateCommand.ExecuteAsync(null);
        generating.IsCompleted.Should().BeFalse();
        await context.Chat.OpenCommand.ExecuteAsync(next);
        panel.Prompt = "New draft";
        saved.SetResult();
        await generating;

        GenerationRunRequest request = requests.Should().ContainSingle().Which;
        request.ChatRun?.Complete(null);
        request.Request.Prompt.Should().Be("Original prompt");
        (request.ChatRun is null).Should().Be(fromGallery);
        (request.StartSnapshot.ChatHistory?.Messages[^1].Text).Should().Be(fromGallery ? null : "Root reply");
        (request.StartSnapshot.ChatGroup?.SourceCardId).Should().Be(fromMap ? root.Id : null);
        context.Chat.Messages[^1].Text.Should().Be("Next reply");
        panel.Prompt.Should().Be("New draft");
    }

    [Fact]
    public async Task SubmitAsync_WhenTheSourceIsDeletedDuringPreparation_DoesNotDispatchAnOrphanedRequest()
    {
        using ChatContext context = new();
        GenerationItemViewModel source = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(source);
        GenerationChatViewModel.Submission submission = CaptureSubmission(context.Chat, CreateSingleResponseParameters("Continue"));
        TaskCompletionSource retained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.References.Setup(store => store.RetainAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<GenerationReference>>(),
            It.IsAny<CancellationToken>())).Returns(retained.Task);
        bool dispatched = false;

        Task preparing = context.Chat.SubmitAsync(submission, (_, _) =>
        {
            dispatched = true;
            return Task.CompletedTask;
        }, CancellationToken.None);
        preparing.IsCompleted.Should().BeFalse();
        await context.Gallery.DeleteOrCancelCommand.ExecuteAsync(source);
        retained.SetResult();
        await preparing;

        dispatched.Should().BeFalse();
        context.Chat.HasChat.Should().BeFalse();
        context.References.Verify(store => store.Release(It.IsAny<Guid>()), Times.Once);
    }

    [Fact]
    public async Task SelectCommand_WhenSupersededDuringLoading_NeverActivatesTheStaleBranch()
    {
        using ChatContext context = new();
        GenerationItemViewModel root = await context.RestoreSourceAsync(context.CreateResult("Root reply"));
        await context.Chat.OpenCommand.ExecuteAsync(root);
        GenerationItemViewModel middle = await CompleteSingleResponseAsync(context, "Middle reply");
        await CompleteSingleResponseAsync(context, "Latest reply");
        await context.Chat.OpenBranchMapCommand.ExecuteAsync(null);
        GenerationChatBranchMapViewModel map = context.Chat.BranchMap;
        TaskCompletionSource<bool> apply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Panel.SetupSequence(panel => panel.TryApplyPresetAsync(It.IsAny<GenerationPanelPreset>(), It.IsAny<CancellationToken>()))
            .Returns(apply.Task).ReturnsAsync(true);
        long version = context.Chat.ConversationVersion;

        Task stale = map.SelectCommand.ExecuteAsync(map.Nodes.Single(node => node.Card == root));
        Task latest = map.SelectCommand.ExecuteAsync(map.Nodes.Single(node => node.Card == middle));
        apply.SetResult(true);
        await Task.WhenAll(stale, latest);

        context.Chat.ConversationVersion.Should().Be(version + 1);
        context.Chat.Messages[^1].Text.Should().Be("Middle reply");
        map.SelectedNode?.Card.Should().BeSameAs(middle);
        map.IsComposerOpen.Should().BeTrue();
    }
}
