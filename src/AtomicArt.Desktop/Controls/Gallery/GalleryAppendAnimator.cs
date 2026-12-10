using Avalonia;
using Avalonia.Controls;
using AtomicArt.Desktop.Services.UiAnimation;

namespace AtomicArt.Desktop.Controls.Gallery;

internal sealed class GalleryAppendAnimator : GalleryScheduledAnimator
{
    public GalleryAppendAnimator(UiAnimationScheduler animationScheduler)
        : base(animationScheduler)
    {
    }

    public async Task AnimateAppendBatchAsync(
        GalleryOperationCoordinator context,
        IReadOnlyList<object> batch,
        IReadOnlyDictionary<Guid, Vector>? spawnOffsets = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(batch);

        List<Task> animations = [];
        for (int i = 0; i < batch.Count; i++)
        {
            Guid id = context.GetItemId(batch[i]);
            if (!context.CardControls.TryGetValue(id, out Control? control))
            {
                continue;
            }

            Vector offset = spawnOffsets is not null && spawnOffsets.TryGetValue(id, out Vector origin)
                ? origin : new Vector(0d, 14d);
            animations.Add(AnimationScheduler.AnimateAsync(
                control,
                new List<MotionFrame>
                {
                    new(offset.X, offset.Y, 0.96d, 0d, 0d),
                    MotionFrame.Identity
                },
                AnimationTiming.ScaleTime(360, GalleryMotionTimings.SpawnSpeed),
                AnimationTiming.ScaleTime(i * 28, GalleryMotionTimings.SpawnSpeed),
                MotionEasing.EaseOut));
        }

        await Task.WhenAll(animations);
    }
}
