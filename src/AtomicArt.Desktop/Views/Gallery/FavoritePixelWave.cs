using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using AtomicArt.Desktop.Services.UiAnimation;

namespace AtomicArt.Desktop.Views.Gallery;

internal sealed class FavoritePixelWave : Control
{
    internal double Progress { get; private set; }

    private const int DurationMilliseconds = 520;

    private readonly AnimatedTransformState _motion;
    private readonly Border _hover;
    private readonly ScaleTransform _accentScale = new();
    private readonly IBrush _fill;
    private readonly IBrush _hoverFill;
    private readonly RadialGradientBrush _glow;

    internal FavoritePixelWave(Border surface, Border hover, Control accent)
    {
        IsHitTestVisible = false;
        Progress = accent.IsVisible ? 1d : 0d;
        _motion = AnimatedTransformState.GetOrCreate(surface);
        _hover = hover;
        _fill = GetBrush(surface, "GalleryFavoriteInfoBackgroundBrush");
        _hoverFill = GetBrush(surface, "GalleryFavoriteInfoHoverBrush");
        Color glowColor = GetBrush(surface, "GalleryFavoriteAccentBrush").Color;
        _glow = new RadialGradientBrush
        {
            GradientStops =
            [
                new GradientStop(glowColor, 0d),
                new GradientStop(Colors.Transparent, 1d)
            ]
        };
        accent.RenderTransform = _accentScale;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 0d || height <= 0d || Progress <= 0d)
        {
            return;
        }

        double covered = height * Ease((Progress - 0.05d) / 0.86d);
        Rect fill = new(0d, height - covered, width, covered);
        context.DrawRectangle(_fill, null, fill);
        if (_hover.Opacity > 0d)
        {
            using (context.PushOpacity(_hover.Opacity))
            {
                context.DrawRectangle(_hoverFill, null, fill);
            }
        }

        using (context.PushClip(new Rect(Bounds.Size)))
        {
            context.Custom(new FavoritePixelWaveDrawOperation(new Rect(Bounds.Size), Progress));
            double glow = Math.Sin(Math.PI * Progress);
            using (context.PushOpacity(0.45d * glow * glow))
            {
                context.DrawEllipse(_glow, null, new Point(width / 2d, height), 39d, 39d);
            }
        }
    }

    internal void Play(UiAnimationScheduler scheduler, bool favorite, Action completed)
    {
        scheduler.Cancel(this);
        double target = favorite ? 1d : 0d;
        double duration = DurationMilliseconds * (favorite ? 1d : 0.72d) * Math.Abs(target - Progress);
        _ = scheduler.AnimateValueAsync(this, Progress, target, (int)Math.Round(duration), 0,
            MotionEasing.Linear, ApplyProgress, completed);
    }

    internal void Reset()
    {
        _motion.Scale.ScaleX = 1d;
        _motion.Scale.ScaleY = 1d;
        _motion.Translate.Y = 0d;
        _accentScale.ScaleX = 1d;
    }

    private static ISolidColorBrush GetBrush(Control surface, string key)
    {
        return surface.FindResource(key) as ISolidColorBrush
            ?? throw new InvalidOperationException($"Missing gallery color brush '{key}'.");
    }

    private static double Ease(double fraction)
    {
        return 0.5d - 0.5d * Math.Cos(Math.PI * Math.Clamp(fraction, 0d, 1d));
    }

    private void ApplyProgress(double progress)
    {
        Progress = progress;
        double pulse = Math.Sin(Math.Tau * (progress - 0.15d)) * Ease(progress / 0.21d) * Ease((1d - progress) / 0.52d);
        double scale = 1d + 0.018d * pulse;
        _motion.Scale.ScaleX = scale;
        _motion.Scale.ScaleY = scale;
        _motion.Translate.Y = -2.3d * pulse;
        _accentScale.ScaleX = Ease(progress / 0.84d);
        InvalidateVisual();
    }
}
