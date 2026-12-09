using System.Text.Json;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Tests.ViewModels.Generation;

public sealed class GenerationChatMessageViewModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisplayText_WithWhitespace_PreservesReadingCopyingAndEditing(bool assistant)
    {
        const string Original = "          First line\r\n\r\nSecond line          \n\n\n\n\n";
        GenerationChatMessage message = new(assistant, Original,
            new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc), Array.Empty<GenerationReference>())
        {
            SourceCardId = assistant ? Guid.Parse("11111111-1111-1111-1111-111111111111") : null,
            Skill = assistant ? new GenerationChatSkill("test-skill", "# Skill\nPreserve the style.") : null,
            ToolEvents = assistant ? new GenerationChatToolEvent[]
            {
                new GenerationChatToolEvent("item/completed", new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc),
                    JsonSerializer.SerializeToElement(new { item = new { type = "imageView", path = "reference.png" } }))
            } : null
        };
        Mock<IGenerationReferenceStore> references = new();
        GenerationChatMediaService media = GenerationChatMediaServiceTestFactory.Create(
            references.Object, Mock.Of<IAtomicArtDataPathProvider>());
        RecordingTextClipboardService clipboard = new();
        GenerationChatMessage? saved = null;
        using GenerationChatMessageViewModel viewModel = new(
            message, media, references.Object,
            new NanoBanana2PanelTextFormatter(TestLocalizationTextProvider.Default), clipboard,
            (_, edited, _) =>
            {
                saved = edited;
                return Task.CompletedTask;
            }, new TestViewModelErrorHandler(), Mock.Of<IDialogService>());

        viewModel.DisplayText.Should().Be(Original);
        await viewModel.CopyCommand.ExecuteAsync(null);
        clipboard.Text.Should().Be(Original);
        viewModel.EditCommand.Execute(null);
        viewModel.EditText.Should().Be(Original);
        viewModel.EditText = "Draft\n\n";
        viewModel.DisplayText.Should().Be("Draft\n\n");
        await viewModel.CopyCommand.ExecuteAsync(null);
        clipboard.Text.Should().Be(Original);
        viewModel.CancelCommand.Execute(null);

        viewModel.DisplayText.Should().Be(Original);
        viewModel.Snapshot().Text.Should().Be(Original);
        viewModel.Snapshot().SourceCardId.Should().Be(message.SourceCardId);
        viewModel.EditCommand.Execute(null);
        await viewModel.SaveCommand.ExecuteAsync(null);

        string expectedSaved = assistant ? Original : Original.Trim();
        saved?.Text.Should().Be(expectedSaved);
        saved?.SourceCardId.Should().Be(message.SourceCardId);
        (saved?.ToolEvents).Should().BeEquivalentTo(message.ToolEvents);
        (saved?.Skill).Should().Be(message.Skill);
        viewModel.DisplayText.Should().Be(expectedSaved);
        viewModel.Snapshot().Text.Should().Be(expectedSaved);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void CompleteImage_WithRecordedMetadata_PreservesSkillForIndividualRepliesAndVariantGroups(bool textReply, bool variantChoice)
    {
        GenerationChatToolEvent[] toolEvents =
        [
            new GenerationChatToolEvent("item/completed", new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc),
                JsonSerializer.SerializeToElement(new { item = new { type = "commandExecution", command = "Read SKILL.md" } }))
        ];
        GenerationChatMessage message = new(true, string.Empty, new DateTime(2026, 11, 24), Array.Empty<GenerationReference>());
        Mock<IGenerationReferenceStore> references = new();
        GenerationChatMediaService media = GenerationChatMediaServiceTestFactory.Create(
            references.Object, Mock.Of<IAtomicArtDataPathProvider>());
        using GenerationChatMessageViewModel viewModel = new(message, media, references.Object,
            new NanoBanana2PanelTextFormatter(TestLocalizationTextProvider.Default), Mock.Of<ITextClipboardService>(),
            (_, _, _) => Task.CompletedTask, new TestViewModelErrorHandler(), Mock.Of<IDialogService>());
        Guid runId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        viewModel.IsVariantChoice = variantChoice;
        viewModel.AddPendingImage(runId);
        GenerationChatResult reply = new("Reply", textReply ? null : new GenerationReference("hash", "image.png", "image/png"))
        {
            IsTextReply = textReply,
            ToolEvents = toolEvents,
            Skill = new GenerationChatSkill("test-skill", "# Skill\nPreserve the style.")
        };

        viewModel.CompleteImage(runId, reply);

        if (variantChoice)
        {
            viewModel.Snapshot().ToolEvents.Should().BeNull();
        }
        else
        {
            viewModel.Snapshot().ToolEvents.Should().Equal(toolEvents);
        }

        viewModel.Snapshot().Skill.Should().Be(reply.Skill);
        viewModel.Snapshot().Text.Should().Be("Reply");
    }

    [Fact]
    public async Task Cancel_WithAttachmentPreparing_DiscardsLateImageAndRestoresCommandState()
    {
        Mock<IGenerationReferenceStore> references = new();
        Mock<IAttachedImagePreparationService> preparation = new();
        TaskCompletionSource<AttachedImageDto?> prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
        preparation.Setup(service => service.PrepareAsync(It.IsAny<AttachedImageDto>(),
                It.IsAny<ImageModelOption>(), It.IsAny<CancellationToken>()))
            .Returns(prepared.Task);
        GenerationChatMessage message = new(false, "Original", new DateTime(2026, 11, 24), Array.Empty<GenerationReference>());
        GenerationChatMediaService media = GenerationChatMediaServiceTestFactory.Create(
            references.Object, Mock.Of<IAtomicArtDataPathProvider>(), preparation: preparation.Object);
        using GenerationChatMessageViewModel viewModel = new(
            message, media, references.Object,
            new NanoBanana2PanelTextFormatter(TestLocalizationTextProvider.Default), Mock.Of<ITextClipboardService>(),
            (_, _, _) => Task.CompletedTask, new TestViewModelErrorHandler(), Mock.Of<IDialogService>());
        AttachedImageDto image = new("draft.png", "image/png", new byte[] { 1, 2, 3 });
        viewModel.EditCommand.Execute(null);
        Task attachment = viewModel.AttachImageInputsCommand.ExecuteAsync(
            new ImageAttachmentInput[] { ImageAttachmentInput.FromImage(image) });
        viewModel.IsLoading.Should().BeTrue();
        viewModel.SaveCommand.CanExecute(null).Should().BeFalse();

        viewModel.CancelCommand.Execute(null);
        prepared.SetResult(image);
        await attachment;

        viewModel.IsEditing.Should().BeFalse();
        viewModel.IsLoading.Should().BeFalse();
        viewModel.Images.Should().BeEmpty();
        references.Verify(store => store.SaveAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AttachedImageDto>>(),
            It.IsAny<CancellationToken>()), Times.Never);
        viewModel.EditCommand.Execute(null);
        viewModel.PickImagesCommand.CanExecute(null).Should().BeTrue();
        viewModel.SaveCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Dispose_WithSaveStillRunning_ReleasesEditLeaseAfterSaveEnds()
    {
        Mock<IGenerationReferenceStore> references = new();
        TaskCompletionSource saving = new();
        GenerationChatMessage message = new(
            false, "Original", new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc), Array.Empty<GenerationReference>());
        GenerationChatMediaService media = GenerationChatMediaServiceTestFactory.Create(
            references.Object, Mock.Of<IAtomicArtDataPathProvider>());
        using GenerationChatMessageViewModel viewModel = new(
            message, media, references.Object,
            new NanoBanana2PanelTextFormatter(TestLocalizationTextProvider.Default), Mock.Of<ITextClipboardService>(),
            (_, _, _) => saving.Task, new TestViewModelErrorHandler(), Mock.Of<IDialogService>());
        viewModel.EditCommand.Execute(null);
        Task save = viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.Dispose();
        references.Verify(store => store.Release(It.IsAny<Guid>()), Times.Never);
        saving.SetException(new OperationCanceledException());
        await save;

        viewModel.IsEditing.Should().BeFalse();
        viewModel.IsLoading.Should().BeFalse();
        references.Verify(store => store.Release(It.Is<Guid>(id => id != Guid.Empty)), Times.Once);
    }
}
