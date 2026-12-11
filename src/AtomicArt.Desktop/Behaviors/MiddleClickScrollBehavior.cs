using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using AtomicArt.Desktop.Services.UiAnimation;

namespace AtomicArt.Desktop.Behaviors;

public static class MiddleClickScrollBehavior
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(MiddleClickScrollBehavior));

    private static readonly AttachedProperty<MiddleClickScrollSession?> SessionProperty =
        AvaloniaProperty.RegisterAttached<TopLevel, MiddleClickScrollSession?>("Session", typeof(MiddleClickScrollBehavior));

    static MiddleClickScrollBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(ScrollViewer scrollViewer)
    {
        return AttachedPropertyValueAccessor.Get(scrollViewer, IsEnabledProperty);
    }

    public static void SetIsEnabled(ScrollViewer scrollViewer, bool value)
    {
        AttachedPropertyValueAccessor.Set(scrollViewer, IsEnabledProperty, value);
    }

    internal static MiddleClickScrollSession? GetSession(TopLevel topLevel)
    {
        return topLevel.GetValue(SessionProperty);
    }

    private static void FindTargets(Visual source, out ScrollViewer? horizontal, out ScrollViewer? vertical)
    {
        horizontal = null;
        vertical = null;

        for (Visual? current = source; current is not null; current = current.GetVisualParent())
        {
            if (current is ScrollBar)
            {
                horizontal = null;
                vertical = null;
                return;
            }

            if (current is not ScrollViewer viewer || !GetIsEnabled(viewer)
                || !viewer.IsEffectivelyEnabled || !viewer.IsEffectivelyVisible)
            {
                continue;
            }

            if (viewer.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled && viewer.ScrollBarMaximum.X > 0d)
            {
                horizontal ??= viewer;
            }

            if (viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled && viewer.ScrollBarMaximum.Y > 0d)
            {
                vertical ??= viewer;
            }

            if ((horizontal is not null && vertical is not null) || !ScrollViewer.GetIsScrollChainingEnabled(viewer))
            {
                return;
            }
        }
    }

    private static void OnIsEnabledChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs args)
    {
        if (GetIsEnabled(viewer))
        {
            viewer.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble);
        }
        else
        {
            viewer.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);

            if (TopLevel.GetTopLevel(viewer) is { } topLevel && GetSession(topLevel) is { } session && session.Contains(viewer))
            {
                session.Dispose();
            }
        }
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ScrollViewer viewer || e.Pointer.Type != PointerType.Mouse
            || e.GetCurrentPoint(viewer).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed
            || e.Source is not Visual source || TopLevel.GetTopLevel(viewer) is not { } topLevel)
        {
            return;
        }

        FindTargets(source, out ScrollViewer? horizontal, out ScrollViewer? vertical);

        if (horizontal is null && vertical is null)
        {
            return;
        }

        GetSession(topLevel)?.Dispose();
        MiddleClickScrollSession session = new(topLevel, e.Pointer, e.GetPosition(topLevel), horizontal, vertical,
            new AvaloniaUiFrameScheduler(topLevel), TimeProvider.System, () => topLevel.ClearValue(SessionProperty));
        topLevel.SetValue(SessionProperty, session);
        session.Start();
        e.Handled = true;
    }
}
