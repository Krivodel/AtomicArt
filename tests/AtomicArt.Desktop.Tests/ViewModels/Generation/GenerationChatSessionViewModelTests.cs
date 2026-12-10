using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.Tests.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Tests.ViewModels.Generation;

public sealed class GenerationChatSessionViewModelTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OpenGroupAsync_WithThreeResultsAndOneDeletedCard_PreservesRemainingChoicesWithoutDuplicatingImages(int deletedIndex)
    {
        DateTime created = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
        GenerationReference[] images = Enumerable.Range(0, 3)
            .Select(index => new GenerationReference(new string((char)('a' + index), 64), $"{index}.png", "image/png")).ToArray();
        Guid firstId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        GenerationChatHistory context = new(new GenerationChatMessage[]
        {
            new(false, "Separate objects", created, Array.Empty<GenerationReference>())
        });
        GenerationChatGroup group = new(Guid.NewGuid(), firstId, context.Id, context.ReferenceHashes)
        {
            Context = context
        };
        GenerationChatHistory history = new(context.Messages.Append(
            new GenerationChatMessage(true, "Three objects", created, images) { SourceCardId = firstId }).ToArray(), true);
        GalleryItemState[] cards = images.Select((image, index) => GalleryItemStateTestFactory.CreateGenerated(
            id: GenerationImageIdentity.Create(firstId, index), imagePath: image.FileName,
            chatHistory: history, chatResult: new GenerationChatResult("Three objects", image) { Images = images },
            chatGroup: group)).ToArray();
        using GalleryViewModel gallery = GalleryViewModelTestFactory.CreateViewModel();
        await gallery.RestoreStateAsync(cards, CancellationToken.None);
        Mock<IGenerationReferenceStore> references = new();
        using GenerationChatSessionViewModel session = CreateSession(references.Object);
        session.Connect(gallery, Mock.Of<IGenerationPanelPresetTarget>());

        await session.OpenGroupAsync(group, gallery.Items[0], CancellationToken.None);

        GenerationChatMessageViewModel reply = session.Messages.Last();
        reply.Images.Select(image => image.Reference).Should().Equal(images);
        reply.Images.Should().OnlyContain(image => image.CanChoose && !image.IsPending && !image.IsFailed);
        GenerationItemViewModel removed = gallery.Items[deletedIndex];
        await gallery.DeleteOrCancelCommand.ExecuteAsync(removed);

        gallery.Items.Should().HaveCount(2);
        reply.Images.Should().HaveCount(2).And.OnlyContain(image => image.CanChoose);
        reply.Images.Select(session.GetVariantCard).Should().Equal(gallery.Items);
        gallery.Items.Should().OnlyContain(card => card.ChatHistory != null
            && card.ChatHistory.Messages.Last().Images.Count == 3);
        await session.OpenSessionAsync(gallery.Items[0], null, CancellationToken.None);
        session.Messages.Last().Images.Select(image => image.Reference).Should().Equal(images);
    }

    [Fact]
    public void GetResultCardIds_WithMultipleImages_IncludesEveryCardForChatContextUpdates()
    {
        Guid id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        GenerationReference[] images = Enumerable.Range(0, 3)
            .Select(index => new GenerationReference(new string((char)('a' + index), 64), $"{index}.png", "image/png")).ToArray();
        GenerationChatRun run = new(id);
        run.Complete(new GenerationChatResult("Objects", images[0]) { Images = images });

        IReadOnlyList<Guid> cardIds = run.GetResultCardIds();

        cardIds.Should().Equal(Enumerable.Range(0, 3).Select(index => GenerationImageIdentity.Create(id, index)));
    }

    private static GenerationChatSessionViewModel CreateSession(IGenerationReferenceStore references)
    {
        GenerationChatMediaService media = GenerationChatMediaServiceTestFactory.Create(references,
            Mock.Of<IAtomicArtDataPathProvider>());
        Mock<TimeProvider> clock = new();
        clock.Setup(provider => provider.GetUtcNow()).Returns(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        clock.SetupGet(provider => provider.LocalTimeZone).Returns(TimeZoneInfo.Utc);

        return new GenerationChatSessionViewModel(media, references,
            new NanoBanana2PanelTextFormatter(TestLocalizationTextProvider.Default), Mock.Of<ITextClipboardService>(),
            new TestViewModelErrorHandler(), Mock.Of<IDialogService>(), Mock.Of<IGenerationChatStore>(),
            new GenerationChatDateFormatter(TestLocalizationTextProvider.Default, new TestLocalizationService(), clock.Object));
    }
}
