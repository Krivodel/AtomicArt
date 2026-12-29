using System.Text.Json;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Tests.ViewModels.Generation;

public sealed partial class GenerationChatBranchMapViewModelTests
{
    [Fact]
    public async Task RestoreDeletedPreviewsAsync_WithRecordedParent_DoesNotReinterpretItsImageFileNames()
    {
        GenerationChatHistory original = CreateResponseHistory(RootId, FirstId, LeafId);
        GenerationImageFileNamePolicy fileNames = new();
        GenerationChatHistory history = new(original.Messages.Select((message, index) => index == 3
            ? message with
            {
                Images = message.Images.Append(new GenerationReference("additional", fileNames.BuildFileName(FirstId, SecondId, ".png"),
                    GenerationImageContentTypes.Png)).ToArray()
            }
            : message).ToArray(), includesCardTurn: true);
        GenerationChatGroup group = new(UnrelatedId, SecondId, history.Id, history.ReferenceHashes)
        {
            AncestorCardIds = new Guid[] { RootId, SecondId }
        };
        GenerationItemViewModel leaf = CreateResponseCard(LeafId, LeafId, history, group);
        using GenerationChatBranchMapViewModel map = CreateMap();
        map.Open(new GenerationItemViewModel[] { leaf }, leaf.Id, leaf.Id);

        await map.RestoreDeletedPreviewsAsync(Mock.Of<IGenerationChatStore>(), Mock.Of<IGenerationReferenceStore>(), CancellationToken.None);

        map.Nodes.Select(node => node.Id).Should().Equal(RootId, FirstId, SecondId, LeafId);
        map.Nodes.Single(node => node.Id == FirstId).PreviewCard?.Prompt.Should().Be("Request 1");
        map.Nodes.Single(node => node.Id == LeafId).ParentId.Should().Be(SecondId);
    }

    [Fact]
    public async Task RestoreDeletedPreviewsAsync_WithSavedResponseIds_PreservesTextTurnsAndReusedImagesAfterRestart()
    {
        GenerationChatHistory original = CreateResponseHistory(RootId, FirstId, LeafId);
        GenerationChatHistory history = new(original.Messages.Select((message, index) => message.IsAssistant
            ? message with
            {
                ResponseId = index == 1 ? RootId : index == 3 ? FirstId : LeafId,
                Images = index == 3 ? Array.Empty<GenerationReference>() : original.Messages[1].Images
            }
            : message).ToArray(), includesCardTurn: true);
        history = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(history))
            ?? throw new InvalidOperationException("The saved chat history is unavailable.");
        GenerationItemViewModel leaf = CreateResponseCard(LeafId, LeafId, history);
        using GenerationChatBranchMapViewModel map = CreateMap();
        map.Open(new GenerationItemViewModel[] { leaf }, leaf.Id, leaf.Id);

        await map.RestoreDeletedPreviewsAsync(Mock.Of<IGenerationChatStore>(), Mock.Of<IGenerationReferenceStore>(), CancellationToken.None);

        map.Nodes.Select(node => node.Id).Should().Equal(RootId, FirstId, LeafId);
        map.Nodes.Single(node => node.Id == FirstId).PreviewCard?.ChatResult?.IsTextReply.Should().BeTrue();
        map.Nodes.Single(node => node.Id == LeafId).ParentId.Should().Be(FirstId);
    }

    [Fact]
    public void Open_WithSequentialResponsesInOneConversation_KeepsEachResponseAndGroupsItsImages()
    {
        GenerationChatHistory rootHistory = CreateResponseHistory(RootId);
        GenerationChatHistory firstHistory = CreateResponseHistory(RootId, FirstId);
        GenerationChatHistory leafHistory = CreateResponseHistory(RootId, FirstId, LeafId);
        GenerationItemViewModel root = CreateResponseCard(RootId, RootId, rootHistory);
        GenerationItemViewModel first = CreateResponseCard(FirstId, FirstId, firstHistory);
        GenerationItemViewModel additionalImage = CreateResponseCard(SecondId, FirstId, firstHistory);
        GenerationItemViewModel leaf = CreateResponseCard(LeafId, LeafId, leafHistory);
        using GenerationChatBranchMapViewModel map = CreateMap();

        map.Open(new GenerationItemViewModel[] { root, first, additionalImage, leaf }, leaf.Id, leaf.Id);

        map.Nodes.Select(node => node.Id).Should().Equal(RootId, FirstId, LeafId);
        map.Nodes.Single(node => node.Id == FirstId).ParentId.Should().Be(RootId);
        map.Nodes.Single(node => node.Id == LeafId).ParentId.Should().Be(FirstId);
        map.Nodes.Single(node => node.IsCurrent).Card.Should().BeSameAs(leaf);
    }

    [Fact]
    public async Task RestoreDeletedPreviewsAsync_FromConversationRoot_LoadsRelatedResponsesWithoutUnrelatedHistories()
    {
        GenerationChatHistory rootHistory = CreateResponseHistory(RootId);
        GenerationChatHistory firstHistory = CreateResponseHistory(RootId, FirstId);
        GenerationItemViewModel root = CreateResponseCard(RootId, RootId, rootHistory);
        GenerationItemViewModel first = CreateResponseCard(FirstId, FirstId, firstHistory);
        GenerationItemViewModel unrelated = CreateCard(UnrelatedId, chatId: Guid.NewGuid());
        root.ChatHistory = null;
        first.ChatHistory = null;
        Mock<IGenerationChatStore> chats = new(MockBehavior.Strict);
        chats.Setup(store => store.LoadAsync(rootHistory.Id, It.IsAny<CancellationToken>())).ReturnsAsync(rootHistory);
        chats.Setup(store => store.LoadAsync(firstHistory.Id, It.IsAny<CancellationToken>())).ReturnsAsync(firstHistory);
        using GenerationChatBranchMapViewModel map = CreateMap();
        map.Open(new GenerationItemViewModel[] { root, first, unrelated }, root.Id, root.Id);

        await map.RestoreDeletedPreviewsAsync(chats.Object, Mock.Of<IGenerationReferenceStore>(), CancellationToken.None);

        map.Nodes.Select(node => node.Id).Should().Equal(RootId, FirstId);
        map.Nodes.Single(node => node.Id == FirstId).ParentId.Should().Be(RootId);
        chats.Verify(store => store.LoadAsync(firstHistory.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RestoreDeletedPreviewsAsync_WithAnUnrelatedDeletedRoot_ReadsOnlyOneHistoryForThatConversation()
    {
        GenerationItemViewModel root = CreateCard(RootId);
        GenerationChatHistory first = CreateResponseHistory(UnrelatedId, FirstId);
        GenerationChatHistory second = CreateResponseHistory(UnrelatedId, FirstId, SecondId);
        GenerationItemViewModel earlier = CreateCard(FirstId, chatId: first.Id,
            result: new GenerationChatResult("Earlier", null).WithIdentity(FirstId, UnrelatedId));
        GenerationItemViewModel later = CreateCard(SecondId, chatId: second.Id,
            result: new GenerationChatResult("Later", null).WithIdentity(SecondId, UnrelatedId));
        Mock<IGenerationChatStore> chats = new(MockBehavior.Strict);
        chats.Setup(store => store.LoadAsync(first.Id, It.IsAny<CancellationToken>())).ReturnsAsync(first);
        chats.Setup(store => store.LoadAsync(second.Id, It.IsAny<CancellationToken>())).ReturnsAsync(second);
        using GenerationChatBranchMapViewModel map = CreateMap();
        map.Open(new GenerationItemViewModel[] { root, earlier, later }, root.Id, root.Id);

        await map.RestoreDeletedPreviewsAsync(chats.Object, Mock.Of<IGenerationReferenceStore>(), CancellationToken.None);
        await map.RestoreDeletedPreviewsAsync(chats.Object, Mock.Of<IGenerationReferenceStore>(), CancellationToken.None);

        map.Nodes.Should().ContainSingle().Which.Id.Should().Be(RootId);
        chats.Verify(store => store.LoadAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RestoreDeletedPreviewsAsync_WithSiblingHistories_ScansGalleryPerBatchAndReusesLoadedHistories()
    {
        Guid[] ids = [RootId, FirstId, SecondId, LeafId];
        List<GenerationItemViewModel> cards = [];
        Mock<IGenerationChatStore> chats = new(MockBehavior.Strict);
        foreach (Guid id in ids)
        {
            GenerationChatHistory history = id == RootId ? CreateResponseHistory(id) : CreateResponseHistory(RootId, id);
            GenerationItemViewModel card = CreateResponseCard(id, id, history);
            card.ChatHistory = null;
            cards.Add(card);
            chats.Setup(store => store.LoadAsync(history.Id, It.IsAny<CancellationToken>())).ReturnsAsync(history);
        }

        Mock<IReadOnlyList<GenerationItemViewModel>> gallery = new();
        gallery.Setup(items => items.GetEnumerator()).Returns(() => cards.GetEnumerator());
        using GenerationChatBranchMapViewModel map = CreateMap();
        map.Open(gallery.Object, RootId, RootId);
        gallery.Invocations.Clear();
        IGenerationReferenceStore references = Mock.Of<IGenerationReferenceStore>();

        await map.RestoreDeletedPreviewsAsync(chats.Object, references, CancellationToken.None);

        map.Nodes.Select(node => node.Id).Should().BeEquivalentTo(ids);
        gallery.Verify(items => items.GetEnumerator(), Times.AtMost(3));
        gallery.Invocations.Clear();

        await map.RestoreDeletedPreviewsAsync(chats.Object, references, CancellationToken.None);

        gallery.Verify(items => items.GetEnumerator(), Times.AtMostOnce);
        chats.Verify(store => store.LoadAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(ids.Length));
    }

    [Fact]
    public async Task RestoreDeletedPreviewsAsync_WithLegacyConversationIds_RestoresDeletedResponsesFromGeneratedImages()
    {
        GenerationChatHistory history = CreateResponseHistory(RootId, FirstId, LeafId);
        GenerationItemViewModel leaf = CreateResponseCard(LeafId, LeafId, history);
        Mock<IGenerationReferenceStore> references = new(MockBehavior.Strict);
        references.Setup(store => store.GetExistingFilePathAsync(It.IsAny<GenerationReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GenerationReference image, CancellationToken _) => Path.Combine("History", image.FileName));
        using GenerationChatBranchMapViewModel map = CreateMap();
        map.Open(new GenerationItemViewModel[] { leaf }, leaf.Id, leaf.Id);

        await map.RestoreDeletedPreviewsAsync(Mock.Of<IGenerationChatStore>(), references.Object, CancellationToken.None);

        map.Nodes.Select(node => node.Id).Should().Equal(RootId, FirstId, LeafId);
        map.Nodes.Count(node => node.IsDeleted).Should().Be(2);
        map.Nodes.Single(node => node.Id == FirstId).ParentId.Should().Be(RootId);
        map.Nodes.Single(node => node.Id == FirstId).PreviewCard?.Prompt.Should().Be("Request 1");
        map.Nodes.Single(node => node.Id == LeafId).ParentId.Should().Be(FirstId);
    }

    private static GenerationChatHistory CreateResponseHistory(params Guid[] responseIds)
    {
        DateTime created = new(2026, 12, 13, 3, 0, 0, DateTimeKind.Utc);
        GenerationImageFileNamePolicy fileNames = new();
        GenerationChatMessage[] messages = responseIds.SelectMany((responseId, index) => new GenerationChatMessage[]
        {
            new(false, $"Request {index}", created.AddMinutes(index), Array.Empty<GenerationReference>()),
            new(true, $"Reply {index}", created.AddMinutes(index).AddSeconds(10),
                new GenerationReference[] { new(responseId.ToString("N"), fileNames.BuildFileName(responseId, responseId, ".png"), GenerationImageContentTypes.Png) })
            {
                SourceCardId = RootId,
                ResponseId = responseId
            }
        }).ToArray();

        return new GenerationChatHistory(messages, includesCardTurn: true);
    }

    private static GenerationItemViewModel CreateResponseCard(Guid cardId, Guid responseId, GenerationChatHistory history,
        GenerationChatGroup? group = null)
    {
        GenerationChatMessage reply = history.Messages[^1];
        GenerationChatResult result = new(reply.Text, reply.Images[0])
        {
            ResponseId = responseId,
            ConversationId = RootId,
            Images = reply.Images
        };
        GenerationItemViewModel card = CreateCard(cardId, group: group, chatId: history.Id, result: result, history: history);
        card.CreatedAtUtc = history.Messages[^2].CreatedAtUtc;
        card.CompletedAtUtc = reply.CreatedAtUtc;

        return card;
    }
}
