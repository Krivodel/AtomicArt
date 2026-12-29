using Microsoft.Extensions.Logging.Abstractions;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Services.State;
using AtomicArt.Desktop.Tests.Services.Gallery.State;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Rendering.Tests.ViewModels.Generation;

public sealed partial class GenerationChatViewModelTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OpenBranchMapCommand_AfterReloadingEditedBranchesFromDisk_RestoresEachResponseAndItsParent(
        bool deleteParent, bool deleteVariant)
    {
        string directory = TestDirectories.GetUniqueDirectoryPath(typeof(GenerationChatViewModelTests));

        try
        {
            AtomicArtDataPathProvider paths = new(directory);
            IAppStateStore state = GalleryStateServiceTests.CreateRealStore(paths);
            using GenerationChatStore chats = new(state, NullLogger<GenerationChatStore>.Instance, paths, new DataRootAccessCoordinator());
            GalleryStateService gallery = GalleryStateServiceTests.CreateService(state,
                new PassthroughTrustedImageFileService(), paths, chats: chats);
            using ChatContext original = new(gallery, chats);
            GenerationItemViewModel root = await original.RestoreSourceAsync(original.CreateResult("Root"));
            await original.Chat.OpenCommand.ExecuteAsync(root);
            GenerationItemViewModel parent = await CompleteSingleResponseAsync(original, "Parent");
            GenerationChatBatch batch = await SubmitParallelAsync(original.Chat);
            GenerationChatResult second = await original.AddResultCardsAsync(batch, 1, 2);
            GenerationChatResult first = await original.AddResultCardsAsync(batch, 0, 3);
            await WaitForBusyChangeAsync(original.Chat, () => batch.Runs[1].Complete(second));
            await WaitForBusyChangeAsync(original.Chat, () => batch.Runs[0].Complete(first));
            await original.Chat.ChooseVariantCommand.ExecuteAsync(original.Chat.Messages[^1].Responses[0]);
            GenerationChatMessageViewModel prompt = original.Chat.Messages[0];
            prompt.EditCommand.Execute(null);
            prompt.EditText = "Only in the first branch";
            await prompt.SaveCommand.ExecuteAsync(null);
            GenerationItemViewModel latest = await CompleteSingleResponseAsync(original, "Latest");
            Guid firstId = batch.Runs[0].Id;
            Guid secondId = batch.Runs[1].Id;
            GenerationItemViewModel[] removed = original.Gallery.Items.Where(card => deleteVariant
                ? GenerationChatIdentity.GetResponseId(card) == firstId : card.Id == firstId).ToArray();

            foreach (GenerationItemViewModel card in removed)
            {
                await original.Gallery.DeleteOrCancelCommand.ExecuteAsync(card);
            }

            if (deleteParent)
            {
                await original.Gallery.DeleteOrCancelCommand.ExecuteAsync(parent);
            }

            await original.Gallery.SaveCurrentStateAsync(CancellationToken.None);
            IAppStateStore reloadedState = GalleryStateServiceTests.CreateRealStore(paths);
            using GenerationChatStore reloadedChats = new(reloadedState, NullLogger<GenerationChatStore>.Instance,
                paths, new DataRootAccessCoordinator());
            GalleryStateService reloadedGallery = GalleryStateServiceTests.CreateService(reloadedState,
                new PassthroughTrustedImageFileService(), paths, chats: reloadedChats);
            using ChatContext restored = new(reloadedGallery, reloadedChats);
            GalleryState saved = await reloadedGallery.LoadAsync(CancellationToken.None);
            await restored.Gallery.RestoreStateAsync(saved.Items, CancellationToken.None);
            await restored.Chat.OpenCommand.ExecuteAsync(restored.Gallery.Items.Single(card => card.Id == root.Id));
            await restored.Chat.OpenBranchMapCommand.ExecuteAsync(null);

            GenerationChatBranchMapViewModel map = restored.Chat.BranchMap;
            map.Nodes.Select(node => node.Id).Should().Equal(root.Id, parent.Id, firstId, secondId, latest.Id);
            map.Nodes.Select(node => node.ParentId).Should().Equal(null, root.Id, parent.Id, parent.Id, firstId);
            map.Nodes.Single(node => node.IsCurrent).Id.Should().Be(root.Id);
            map.Nodes.Single(node => node.Id == parent.Id).IsDeleted.Should().Be(deleteParent);
            map.Nodes.Single(node => node.Id == firstId).IsDeleted.Should().Be(deleteVariant);
            map.Nodes.Single(node => node.Id == parent.Id).PreviewCard?.Prompt.Should().Be(parent.Prompt);
            Guid[] liveIds = map.Nodes.Where(node => !node.IsDeleted).Select(node => node.Id).ToArray();

            foreach (Guid id in liveIds)
            {
                GenerationChatBranchNodeViewModel node = map.Nodes.Single(candidate => candidate.Id == id);
                map.OpenNodeCommand.CanExecute(node).Should().BeTrue();
                await map.OpenNodeCommand.ExecuteAsync(node);
                map.IsOpen.Should().BeFalse();
                restored.Chat.Messages[^1].HistoryResponseId.Should().Be(id);
                restored.Chat.Messages[0].Text.Should().Be(id == firstId || id == latest.Id ? prompt.EditText : root.Prompt);
                await restored.Chat.OpenBranchMapCommand.ExecuteAsync(null);
                map.Nodes.Single(candidate => candidate.IsCurrent).Id.Should().Be(id);
                map.Nodes.Should().HaveCount(5);
            }
        }
        finally
        {
            TestDirectories.DeleteIfExists(directory);
        }
    }
}
