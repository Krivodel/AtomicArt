using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.Services;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.ViewModels.Gallery;

namespace AtomicArt.Desktop.Tests.ViewModels.Gallery;

public sealed class GalleryMultipleResultsTests
{
    [Fact]
    public async Task ApplyCompletedAsync_WithThreeResults_ExpandsOriginalCardInPlaceAndPreservesChatAndDateOrder()
    {
        Mock<ITrustedImageFileService> trusted = new();
        trusted.Setup(service => service.GetTrustedImagePathOrDefault(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string path, string _) => path);
        GalleryItemsController items = new(trusted.Object, GenerationItemStatusDescriptorRegistryTestFactory.Create(),
            TestApiConfiguration.CreateGalleryOrderTimestampPolicy(), TestLocalizationTextProvider.Default);
        Mock<IAnimatedGalleryOperations> animation = new();
        GalleryLifecycleViewStateController view = new(new ImmediateUiThreadDispatcher(), animation.Object, items);
        DateTime requested = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
        Guid correlation = Guid.Parse("11111111-1111-1111-1111-111111111111");
        GenerationStartSnapshot start = new(LocalCodexImageModel.Id, "Codex", "Separate objects", "auto", "auto",
            1, 1, requested);
        await view.ApplyStartedAsync(new GenerationLifecycleEvent(correlation, GenerationLifecycleStatus.Started,
            start, null, null), CancellationToken.None);
        GenerationItemViewModel original = items.Items.Single();
        original.IsFavorite = true;
        Guid newer = Guid.Parse("22222222-2222-2222-2222-222222222222");
        await view.ApplyStartedAsync(GalleryLifecycleTestFactory.CreateStartedEvent(newer, requested.AddMinutes(1),
            1, 0), CancellationToken.None);
        GenerationReference[] references = Enumerable.Range(0, 3)
            .Select(index => new GenerationReference(new string((char)('a' + index), 64), $"{index}.png", "image/png")).ToArray();
        GenerationChatResult reply = new("Objects", references[0]) { Images = references };
        GalleryCompletedItemUpdate[] updates = references.Select((reference, index) =>
        {
            GenerationItemDto item = new(GenerationImageIdentity.Create(correlation, index), LocalCodexImageModel.Id,
                "Codex", start.Prompt, "auto", "1K", requested, GenerationItemStatus.Generated, reference.FileName);

            return new GalleryCompletedItemUpdate(item, reference.FileName, null, reply);
        }).ToArray();

        await view.ApplyCompletedAsync(correlation, updates, CancellationToken.None);

        items.Items.Should().HaveCount(4);
        items.Items[0].CorrelationId.Should().Be(newer);
        items.Items[1].Should().BeSameAs(original);
        GenerationItemViewModel[] results = items.Items.Skip(1).ToArray();
        results.Select(item => item.ImagePath).Should().Equal(references.Select(reference => reference.FileName));
        results.Should().OnlyContain(item => item.IsFavorite && item.ChatHistory != null);
        results.Select(item => item.ChatResult?.Image).Should().Equal(references);
        GenerationChatHistory[] histories = results.Select(item => item.ChatHistory
            ?? throw new InvalidOperationException()).ToArray();
        histories.Should().OnlyContain(history => history.Messages.Last().Images.SequenceEqual(references));
        histories[1].Messages[0].Should().BeSameAs(histories[0].Messages[0]);
        histories[2].Messages[0].Should().BeSameAs(histories[0].Messages[0]);
        DateTime?[] timestamps = items.Items.Select(item => item.GalleryOrderTimestampUtc).ToArray();
        timestamps.Should().BeInDescendingOrder().And.OnlyHaveUniqueItems();
        new GalleryOrderTimestampNormalizer(TestApiConfiguration.CreateGalleryOrderTimestampPolicy())
            .Normalize(items.CreateStateSnapshot()).Select(item => item.GalleryOrderTimestampUtc).Should().Equal(timestamps);
        animation.Verify(service => service.ApplyMixedMutationAsync(It.IsAny<IReadOnlyList<object>>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
