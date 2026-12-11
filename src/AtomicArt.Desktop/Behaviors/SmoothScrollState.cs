using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

using AtomicArt.Desktop.Services.UiAnimation;

namespace AtomicArt.Desktop.Behaviors;

internal sealed class SmoothScrollState
{
    internal bool IsRunning => _isRunning;
    internal Vector TargetOffset => _targetOffset;

    private const double CompletionDistance = 0.01d;
    private const double CompletionVelocity = 0.5d;
    private const double FallbackFrameMilliseconds = 16d;
    private const double MaximumFrameMilliseconds = 32d;
    private const double MinimumSmoothSeconds = 0.001d;
    private const double SettlingDivisor = 3d;

    private static readonly TimeSpan FallbackFrameInterval =
        TimeSpan.FromMilliseconds(FallbackFrameMilliseconds);
    private static readonly TimeSpan MaximumFrameInterval =
        TimeSpan.FromMilliseconds(MaximumFrameMilliseconds);

    private readonly ScrollViewer _scrollViewer;
    private readonly DispatcherTimer _fallbackTimer;
    private IUiFrameScheduler? _frameScheduler;
    private TopLevel? _frameSchedulerTopLevel;
    private Vector _targetOffset;
    private Vector _velocity;
    private TimeSpan _lastFrameTime;
    private TimeSpan _duration;
    private bool _hasFrameTime;
    private bool _isDisposed;
    private bool _isFrameRequested;
    private bool _isRunning;
    private Orientation? _trackEnd;
    private int _frameRequestVersion;

    internal SmoothScrollState(ScrollViewer scrollViewer)
    {
        ArgumentNullException.ThrowIfNull(scrollViewer);

        _scrollViewer = scrollViewer;
        _fallbackTimer = new DispatcherTimer
        {
            Interval = FallbackFrameInterval
        };
        _fallbackTimer.Tick += OnFallbackTick;
    }

    internal Vector GetBaseOffset()
    {
        if (_isRunning)
        {
            return _targetOffset;
        }

        return _scrollViewer.Offset;
    }

    internal void Start(Vector targetOffset, TimeSpan duration, Orientation? trackEnd = null)
    {
        _targetOffset = targetOffset;
        _trackEnd = trackEnd;
        UpdateTargetBounds();
        _duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;

        if (_duration == TimeSpan.Zero)
        {
            CompleteAtTarget();

            return;
        }

        if (!_isRunning)
        {
            _isRunning = true;
            _hasFrameTime = false;
            RequestNextFrame();
        }
    }

    internal void InterruptScrollToEnd()
    {
        if (_isRunning && _trackEnd is not null)
        {
            Complete();
        }
    }

    internal void InterruptScroll()
    {
        Complete();
    }

    internal void Stop()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _isRunning = false;
        _isFrameRequested = false;
        _frameRequestVersion++;
        _fallbackTimer.Stop();
        _fallbackTimer.Tick -= OnFallbackTick;
    }

    private static bool IsClose(Vector current, Vector target, Vector velocity)
    {
        return Math.Abs(current.X - target.X) <= CompletionDistance
            && Math.Abs(current.Y - target.Y) <= CompletionDistance
            && Math.Abs(velocity.X) <= CompletionVelocity
            && Math.Abs(velocity.Y) <= CompletionVelocity;
    }

    private static double SmoothDamp(
        double current,
        double target,
        double currentVelocity,
        double smoothSeconds,
        double deltaSeconds,
        out double nextVelocity)
    {
        double omega = 2d / smoothSeconds;
        double x = omega * deltaSeconds;
        double exponential = 1d / (1d + x + (0.48d * x * x) + (0.235d * x * x * x));
        double change = current - target;
        double temp = (currentVelocity + (omega * change)) * deltaSeconds;
        nextVelocity = (currentVelocity - (omega * temp)) * exponential;

        return target + ((change + temp) * exponential);
    }

    private static TimeSpan ClampDelta(TimeSpan delta)
    {
        if (delta <= MaximumFrameInterval)
        {
            return delta;
        }

        return MaximumFrameInterval;
    }

    private void Complete()
    {
        _velocity = default;
        _isRunning = false;
        _isFrameRequested = false;
        _hasFrameTime = false;
        _frameRequestVersion++;
        _fallbackTimer.Stop();
    }

    private void CompleteAtTarget()
    {
        _scrollViewer.Offset = _targetOffset;
        Complete();
    }

    private TimeSpan GetDelta(TimeSpan frameTime)
    {
        if (!_hasFrameTime)
        {
            _lastFrameTime = frameTime;
            _hasFrameTime = true;

            return FallbackFrameInterval;
        }

        TimeSpan delta = frameTime - _lastFrameTime;
        _lastFrameTime = frameTime;

        if (delta <= TimeSpan.Zero)
        {
            return FallbackFrameInterval;
        }

        return delta;
    }

    private void RequestNextFrame()
    {
        if (!_isRunning || _isFrameRequested || _isDisposed)
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(_scrollViewer);

        if (topLevel is not null)
        {
            IUiFrameScheduler frameScheduler = GetFrameScheduler(topLevel);
            _isFrameRequested = true;
            int frameRequestVersion = ++_frameRequestVersion;
            frameScheduler.RequestAnimationFrame(
                frameTime => OnAnimationFrame(frameTime, frameRequestVersion));

            return;
        }

        if (!_fallbackTimer.IsEnabled)
        {
            _fallbackTimer.Start();
        }
    }

    private IUiFrameScheduler GetFrameScheduler(TopLevel topLevel)
    {
        if (ReferenceEquals(_frameSchedulerTopLevel, topLevel)
            && (_frameScheduler is not null))
        {
            return _frameScheduler;
        }

        _frameSchedulerTopLevel = topLevel;
        _frameScheduler = new AvaloniaUiFrameScheduler(topLevel);

        return _frameScheduler;
    }

    private void Step(TimeSpan frameTime)
    {
        UpdateTargetBounds();
        TimeSpan delta = ClampDelta(GetDelta(frameTime));
        double smoothSeconds = Math.Max(
            MinimumSmoothSeconds,
            _duration.TotalSeconds / SettlingDivisor);
        Vector currentOffset = _scrollViewer.Offset;
        double velocityX = _velocity.X;
        double velocityY = _velocity.Y;
        double x = SmoothDamp(
            currentOffset.X,
            _targetOffset.X,
            velocityX,
            smoothSeconds,
            delta.TotalSeconds,
            out double nextVelocityX);
        double y = SmoothDamp(
            currentOffset.Y,
            _targetOffset.Y,
            velocityY,
            smoothSeconds,
            delta.TotalSeconds,
            out double nextVelocityY);

        _velocity = new Vector(nextVelocityX, nextVelocityY);
        Vector nextOffset = new(x, y);
        _scrollViewer.Offset = nextOffset;

        if (IsClose(nextOffset, _targetOffset, _velocity))
        {
            Complete();
        }
    }

    private void UpdateTargetBounds()
    {
        Vector maximum = _scrollViewer.ScrollBarMaximum;
        _targetOffset = new Vector(
            _trackEnd == Orientation.Horizontal ? maximum.X : Math.Clamp(_targetOffset.X, 0d, maximum.X),
            _trackEnd == Orientation.Vertical ? maximum.Y : Math.Clamp(_targetOffset.Y, 0d, maximum.Y));
    }

    private void OnAnimationFrame(TimeSpan frameTime, int frameRequestVersion)
    {
        if (frameRequestVersion != _frameRequestVersion)
        {
            return;
        }

        _isFrameRequested = false;

        if (!_isRunning || _isDisposed)
        {
            return;
        }

        Step(frameTime);
        RequestNextFrame();
    }

    private void OnFallbackTick(object? sender, EventArgs e)
    {
        if (!_isRunning || _isDisposed)
        {
            return;
        }

        Step(_lastFrameTime + FallbackFrameInterval);
    }
}
