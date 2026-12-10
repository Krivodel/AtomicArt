using Microsoft.Extensions.Logging.Abstractions;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Controls.Gallery;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.UiAnimation;
using AtomicArt.Desktop.Tests.Services.UiAnimation;

namespace AtomicArt.Desktop.Tests.Services.Gallery;

public sealed class GalleryMixedMutationRunnerTests
{
    [Fact]
    public async Task RunAsync_WhenMultipleMixedMutationsAreBatched_UsesLastFinalItems()
    {
        TestUiFrameScheduler frameScheduler = new();
        UiAnimationScheduler animationScheduler = new(frameScheduler);
        GalleryLayoutService layout = new();
        GalleryMotionAnimator animator = GalleryMotionAnimatorTestFactory.Create(
            animationScheduler,
            new GalleryOverlayEffects(animationScheduler),
            layout);
        GalleryMixedMutationRunner runner = new(animator, layout, NullLogger<GalleryMixedMutationRunner>.Instance);
        List<object> items = [];
        GalleryOperationCoordinator context = CreateContext(frameScheduler, items);
        Guid firstId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();
        Guid thirdId = Guid.NewGuid();
        GalleryOperation firstOperation = new MixedMutationGalleryOperation(new List<object> { firstId });
        GalleryOperation secondOperation = new MixedMutationGalleryOperation(new List<object> { secondId, thirdId });

        Task animation = runner.RunAsync(
            new List<GalleryOperation> { firstOperation, secondOperation },
            context,
            CancellationToken.None);

        frameScheduler.RunNextFrame(TimeSpan.Zero);
        frameScheduler.RunNextFrame(TimeSpan.FromSeconds(1));
        await animation;

        items.Should().Equal(secondId, thirdId);
        firstOperation.Completion.Task.IsCompletedSuccessfully.Should().BeTrue();
        secondOperation.Completion.Task.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WithAdditionalResults_SpawnsCardsFromExistingCardAndKeepsItsControl()
    {
        TestUiFrameScheduler frames = new();
        List<AppliedMotionFrame> applied = [];
        UiAnimationScheduler scheduler = UiAnimationSchedulerTestFactory.Create(frames, applied);
        GalleryLayoutService layout = new();
        GalleryMotionAnimator animator = GalleryMotionAnimatorTestFactory.Create(scheduler,
            new GalleryOverlayEffects(scheduler), layout);
        GalleryMixedMutationRunner runner = new(animator, layout, NullLogger<GalleryMixedMutationRunner>.Instance);
        Guid originalId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();
        List<object> items = [originalId];
        GalleryOperationCoordinator context = CreateContext(frames, items);
        layout.RenderCards(context);
        Avalonia.Controls.Control original = context.CardControls[originalId];
        GalleryOperation operation = new MixedMutationGalleryOperation(new object[] { originalId, secondId });

        Task animation = runner.RunAsync(new GalleryOperation[] { operation }, context, CancellationToken.None);
        AppliedMotionFrame initial = applied.First(frame => ReferenceEquals(frame.Control, context.CardControls[secondId]));
        initial.Frame.Y.Should().Be(-GalleryLayoutService.CardHeight);
        initial.Frame.Opacity.Should().Be(0d);
        frames.RunNextFrame(TimeSpan.Zero);
        frames.RunNextFrame(TimeSpan.FromSeconds(1));
        await animation;

        context.CardControls[originalId].Should().BeSameAs(original);
        applied.Last(frame => ReferenceEquals(frame.Control, context.CardControls[secondId])).Frame
            .Should().Be(MotionFrame.Identity);
        items.Should().Equal(originalId, secondId);
        operation.Completion.Task.IsCompletedSuccessfully.Should().BeTrue();
    }

    private static GalleryOperationCoordinator CreateContext(
        IUiFrameScheduler frameScheduler,
        IList<object> items)
    {
        return GalleryOperationCoordinatorTestFactory.CreateAttached(
            frameScheduler,
            items);
    }
}
