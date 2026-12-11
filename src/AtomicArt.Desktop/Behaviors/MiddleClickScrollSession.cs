using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using AtomicArt.Desktop.Services.UiAnimation;

namespace AtomicArt.Desktop.Behaviors;

internal sealed class MiddleClickScrollSession : IDisposable
{
    internal MiddleClickScrollMode Mode { get; private set; }
    internal bool IsActive => _started && !_disposed;

    private readonly TopLevel _root;
    private readonly IPointer _pointer;
    private readonly Point _origin;
    private readonly ScrollViewer? _horizontal;
    private readonly ScrollViewer? _vertical;
    private readonly Dictionary<ScrollViewer, ScrollContentPresenter?> _targets;
    private readonly IUiFrameScheduler _frames;
    private readonly TimeProvider _clock;
    private readonly Action _ended;
    private readonly ChromiumAutoScrollCursors _cursors = new();
    private readonly Cursor? _originalCursor;
    private Vector _velocity;
    private long _lastTimestamp;
    private bool _framePending;
    private bool _keepCaptureOnRelease;
    private bool _started;
    private bool _disposed;

    internal MiddleClickScrollSession(TopLevel root, IPointer pointer, Point origin,
        ScrollViewer? horizontal, ScrollViewer? vertical, IUiFrameScheduler frames,
        TimeProvider clock, Action ended)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        _pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
        _origin = origin;
        _horizontal = horizontal;
        _vertical = vertical;
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ended = ended ?? throw new ArgumentNullException(nameof(ended));
        _originalCursor = root.Cursor;
        _targets = new ScrollViewer?[] { horizontal, vertical }.OfType<ScrollViewer>().Distinct()
            .ToDictionary(viewer => viewer, viewer => viewer.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _root.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
        _root.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        _root.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
        _root.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
        _root.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        _root.PointerCaptureLost -= OnPointerCaptureLost;
        _root.SizeChanged -= OnRootSizeChanged;

        if (_root is WindowBase window)
        {
            window.Deactivated -= OnWindowDeactivated;
            window.Closed -= OnWindowClosed;
        }

        foreach (ScrollViewer viewer in _targets.Keys)
        {
            viewer.DetachedFromVisualTree -= OnTargetDetached;
            viewer.PropertyChanged -= OnTargetChanged;
        }

        _root.SetCurrentValue(InputElement.CursorProperty, _originalCursor);

        if (ReferenceEquals(_pointer.Captured, _root))
        {
            _pointer.Capture(null);
        }

        (_frames as IDisposable)?.Dispose();
        _cursors.Dispose();
        _ended();
    }

    internal bool Contains(ScrollViewer viewer)
    {
        return _targets.ContainsKey(viewer);
    }

    internal void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _lastTimestamp = _clock.GetTimestamp();
        _root.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.PointerCaptureLost += OnPointerCaptureLost;
        _root.SizeChanged += OnRootSizeChanged;

        if (_root is WindowBase window)
        {
            window.Deactivated += OnWindowDeactivated;
            window.Closed += OnWindowClosed;
        }

        foreach (ScrollViewer viewer in _targets.Keys)
        {
            SmoothScrollBehavior.InterruptScroll(viewer);
            viewer.DetachedFromVisualTree += OnTargetDetached;
            viewer.PropertyChanged += OnTargetChanged;
        }

        _pointer.Capture(_root);
        UpdateCursor();
    }

    private static double GetScale(ScrollViewer? viewer, TopLevel root, bool horizontal)
    {
        Matrix? transform = viewer?.TransformToVisual(root);
        double scale = transform is Matrix matrix ? Math.Abs(horizontal ? matrix.M11 : matrix.M22) : 1d;

        return double.IsFinite(scale) && scale > 0d ? scale : 1d;
    }

    private static bool CanAdvanceAxis(double offset, double maximum, double velocity)
    {
        return (velocity > 0d && offset < maximum) || (velocity < 0d && offset > 0d);
    }

    private bool CanAdvance()
    {
        return (_horizontal is { } horizontal && CanAdvanceAxis(horizontal.Offset.X, horizontal.ScrollBarMaximum.X, _velocity.X))
            || (_vertical is { } vertical && CanAdvanceAxis(vertical.Offset.Y, vertical.ScrollBarMaximum.Y, _velocity.Y));
    }

    private bool HasCapture()
    {
        if (!_disposed && !ReferenceEquals(_pointer.Captured, _root))
        {
            Dispose();
        }

        return !_disposed;
    }

    private void AdvanceToNow()
    {
        long now = _clock.GetTimestamp();
        double seconds = _clock.GetElapsedTime(_lastTimestamp, now).TotalSeconds;
        _lastTimestamp = now;

        foreach (KeyValuePair<ScrollViewer, ScrollContentPresenter?> target in _targets)
        {
            if (_disposed)
            {
                return;
            }

            ScrollViewer viewer = target.Key;
            double width = target.Value?.Bounds.Width ?? viewer.Bounds.Width;
            double height = target.Value?.Bounds.Height ?? viewer.Bounds.Height;
            double deltaX = ReferenceEquals(viewer, _horizontal) && width > 0d
                ? _velocity.X * seconds * viewer.Viewport.Width / width : 0d;
            double deltaY = ReferenceEquals(viewer, _vertical) && height > 0d
                ? _velocity.Y * seconds * viewer.Viewport.Height / height : 0d;

            if (deltaX != 0d || deltaY != 0d)
            {
                Vector next = new(Math.Clamp(viewer.Offset.X + deltaX, 0d, viewer.ScrollBarMaximum.X),
                    Math.Clamp(viewer.Offset.Y + deltaY, 0d, viewer.ScrollBarMaximum.Y));
                viewer.SetCurrentValue(ScrollViewer.OffsetProperty, next);
            }
        }
    }

    private void UpdateCursor()
    {
        if (_disposed)
        {
            return;
        }

        _root.SetCurrentValue(InputElement.CursorProperty,
            _cursors.Get(_velocity, _horizontal?.ScrollBarMaximum.X > 0d, _vertical?.ScrollBarMaximum.Y > 0d));
    }

    private void RequestFrame()
    {
        if (_disposed || _framePending || !CanAdvance())
        {
            return;
        }

        _framePending = true;
        _frames.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan frameTime)
    {
        _framePending = false;

        if (!HasCapture())
        {
            return;
        }

        AdvanceToNow();
        RequestFrame();
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer, _pointer) || !HasCapture())
        {
            return;
        }

        AdvanceToNow();

        if (_disposed)
        {
            return;
        }

        Vector distance = e.GetPosition(_root) - _origin;
        distance = new Vector(distance.X / GetScale(_horizontal ?? _vertical, _root, true),
            distance.Y / GetScale(_vertical ?? _horizontal, _root, false));
        Vector velocity = ChromiumAutoScrollPhysics.CalculateVelocity(distance);

        if (velocity != _velocity)
        {
            _velocity = velocity;

            if (Mode == MiddleClickScrollMode.Initial)
            {
                Mode = MiddleClickScrollMode.Holding;
            }

            UpdateCursor();
        }

        RequestFrame();
        e.Handled = true;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Dispose();
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer, _pointer))
        {
            return;
        }

        if (Mode == MiddleClickScrollMode.Initial && e.InitialPressMouseButton == MouseButton.Middle)
        {
            Mode = MiddleClickScrollMode.Toggled;
            _keepCaptureOnRelease = true;
        }
        else if (Mode == MiddleClickScrollMode.Holding)
        {
            Dispose();
        }

        e.Handled = true;
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        Dispose();
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        Dispose();
        e.Handled = true;
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(e.Pointer, _pointer))
        {
            if (_keepCaptureOnRelease && !_disposed)
            {
                _keepCaptureOnRelease = false;
                _pointer.Capture(_root);
            }
            else
            {
                Dispose();
            }
        }
    }

    private void OnRootSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        Dispose();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        Dispose();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    private void OnTargetDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        Dispose();
    }

    private void OnTargetChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_disposed && (e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty))
        {
            _lastTimestamp = _clock.GetTimestamp();
            UpdateCursor();
            RequestFrame();
        }
    }
}
