using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Behaviors;
using AtomicArt.Desktop.Tests.Common;

namespace AtomicArt.Desktop.Tests.Behaviors;

public sealed class MiddleClickScrollBehaviorTests : DesktopControlTestBase
{
    [Fact]
    public async Task MiddleDrag_WhenReleased_StopsAndRestoresCursorAndCapture()
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            Show(viewer, window =>
            {
                Cursor? original = window.Cursor;
                MiddleClickScrollBehavior.GetIsEnabled(viewer).Should().BeTrue();
                window.MouseDown(new Point(50d, 50d), MouseButton.Middle);
                MiddleClickScrollSession session = MiddleClickScrollBehavior.GetSession(window)
                    ?? throw new InvalidOperationException("Autoscroll did not start.");
                session.Mode.Should().Be(MiddleClickScrollMode.Initial);
                window.Cursor.Should().NotBeSameAs(original);
                window.MouseMove(new Point(50d, 150d), RawInputModifiers.MiddleMouseButton);
                session.Mode.Should().Be(MiddleClickScrollMode.Holding);
                window.MouseMove(new Point(50d, 50d), RawInputModifiers.MiddleMouseButton);

                window.MouseUp(new Point(50d, 50d), MouseButton.Middle);

                session.IsActive.Should().BeFalse();
                MiddleClickScrollBehavior.GetSession(window).Should().BeNull();
                window.Cursor.Should().BeSameAs(original);
            });
        });
    }

    [Theory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Middle)]
    [InlineData(MouseButton.Right)]
    public async Task MiddleClick_WithoutDragging_TogglesUntilTheNextClick(MouseButton stopButton)
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            Show(viewer, window =>
            {
                window.MouseDown(new Point(50d, 50d), MouseButton.Middle);
                window.MouseUp(new Point(50d, 50d), MouseButton.Middle);
                MiddleClickScrollSession session = MiddleClickScrollBehavior.GetSession(window)
                    ?? throw new InvalidOperationException("Autoscroll did not remain active after a click.");
                session.Mode.Should().Be(MiddleClickScrollMode.Toggled);
                window.MouseMove(new Point(50d, 150d));
                session.Mode.Should().Be(MiddleClickScrollMode.Toggled);

                window.MouseDown(new Point(50d, 150d), stopButton);
                window.MouseUp(new Point(50d, 150d), stopButton);

                MiddleClickScrollBehavior.GetSession(window).Should().BeNull();
                session.IsActive.Should().BeFalse();
            });
        });
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("detach")]
    [InlineData("escape")]
    [InlineData("capture")]
    [InlineData("wheel")]
    [InlineData("resize")]
    public async Task ActiveSession_WhenInterrupted_CleansUp(string action)
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            Show(viewer, window =>
            {
                window.MouseDown(new Point(50d, 50d), MouseButton.Middle);
                MiddleClickScrollSession session = MiddleClickScrollBehavior.GetSession(window)
                    ?? throw new InvalidOperationException("Autoscroll did not start.");

                switch (action)
                {
                    case "disable":
                        MiddleClickScrollBehavior.SetIsEnabled(viewer, false);
                        break;
                    case "detach":
                        window.Content = null;
                        break;
                    case "escape":
                        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                        window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                        break;
                    case "capture":
                        IPointer? pointer = null;
                        window.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer,
                            RoutingStrategies.Tunnel, handledEventsToo: true);
                        window.MouseMove(new Point(50d, 150d), RawInputModifiers.MiddleMouseButton);
                        pointer?.Capture(viewer);
                        window.MouseMove(new Point(50d, 160d), RawInputModifiers.MiddleMouseButton);
                        break;
                    case "wheel":
                        window.MouseWheel(new Point(50d, 50d), new Vector(0d, -1d), RawInputModifiers.None);
                        break;
                    case "resize":
                        window.Width += 100d;
                        window.CaptureRenderedFrame();
                        break;
                }

                session.IsActive.Should().BeFalse();
                MiddleClickScrollBehavior.GetSession(window).Should().BeNull();
                window.MouseUp(new Point(50d, 50d), MouseButton.Middle);
            });
        });
    }

    [Fact]
    public async Task MiddleClick_WithAxesInDifferentAncestors_SelectsEachNearestScrollableArea()
    {
        await DispatchAsync(() =>
        {
            ScrollViewer inner = CreateViewer();
            inner.Width = 2000d;
            inner.Height = 200d;
            ScrollViewer outer = new()
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = inner
            };
            Show(outer, window =>
            {
                Point origin = inner.TranslatePoint(new Point(50d, 50d), window)
                    ?? throw new InvalidOperationException("Nested scroll viewer is not attached.");
                window.MouseDown(origin, MouseButton.Middle);
                MiddleClickScrollSession session = MiddleClickScrollBehavior.GetSession(window)
                    ?? throw new InvalidOperationException("Nested autoscroll did not start.");

                session.Contains(inner).Should().BeTrue();
                session.Contains(outer).Should().BeTrue();
                session.Dispose();
                window.MouseUp(origin, MouseButton.Middle);
            });
        });
    }

    [Fact]
    public async Task MiddleClick_InsideNestedScrollViewer_ChoosesTheInnermostScrollableArea()
    {
        await DispatchAsync(() =>
        {
            ScrollViewer inner = CreateViewer();
            inner.Height = 200d;
            ScrollViewer outer = new()
            {
                Content = new StackPanel { Children = { inner, new Border { Height = 2000d } } }
            };
            Show(outer, window =>
            {
                window.MouseDown(new Point(50d, 50d), MouseButton.Middle);
                MiddleClickScrollSession session = MiddleClickScrollBehavior.GetSession(window)
                    ?? throw new InvalidOperationException("Nested autoscroll did not start.");

                session.Contains(inner).Should().BeTrue();
                session.Contains(outer).Should().BeFalse();
                session.Dispose();
                window.MouseUp(new Point(50d, 50d), MouseButton.Middle);
            });
        });
    }

    [Fact]
    public async Task MiddleClick_InsideTextBox_AlsoUsesTheGlobalBehavior()
    {
        await DispatchAsync(() =>
        {
            TextBox text = new()
            {
                AcceptsReturn = true,
                Text = string.Join(Environment.NewLine, Enumerable.Repeat("Scrollable line", 100))
            };
            Show(text, window =>
            {
                ScrollViewer viewer = text.GetVisualDescendants().OfType<ScrollViewer>().First();
                MiddleClickScrollBehavior.GetIsEnabled(viewer).Should().BeTrue();

                window.MouseDown(new Point(50d, 50d), MouseButton.Middle);

                MiddleClickScrollSession session = MiddleClickScrollBehavior.GetSession(window)
                    ?? throw new InvalidOperationException("TextBox autoscroll did not start.");
                session.Contains(viewer).Should().BeTrue();
                session.Dispose();
                window.MouseUp(new Point(50d, 50d), MouseButton.Middle);
            });
        });
    }

    [Theory]
    [InlineData(1d, 100.47546d)]
    [InlineData(2d, 21.86724d)]
    public async Task Frame_WhenPointerRemainsStill_UsesChromiumVelocityAndRespectsContentScale(double scale, double expectedOffset)
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            MiddleClickScrollBehavior.SetIsEnabled(viewer, false);
            LayoutTransformControl scaled = new() { LayoutTransform = new ScaleTransform(scale, scale), Child = viewer };
            Show(scaled, window =>
            {
                Point origin = new(50d, 50d);
                TestUiFrameScheduler frames = new();
                using MiddleClickScrollSession session = StartSession(window, origin, frames, null, viewer);
                frames.HasQueuedFrame.Should().BeFalse();
                window.MouseMove(new Point(50d, 65d), RawInputModifiers.MiddleMouseButton);
                frames.HasQueuedFrame.Should().BeFalse();
                window.MouseMove(new Point(50d, 150d), RawInputModifiers.MiddleMouseButton);

                frames.RunFrame(TimeSpan.FromMilliseconds(100d));

                viewer.Offset.Y.Should().BeApproximately(expectedOffset, 0.01d);
                frames.RequestedFrameCount.Should().Be(2);
                session.Dispose();
                Vector stoppedOffset = viewer.Offset;
                frames.RunFrame(TimeSpan.FromMilliseconds(200d));
                viewer.Offset.Should().Be(stoppedOffset);
                frames.HasQueuedFrame.Should().BeFalse();
                session.IsActive.Should().BeFalse();
                window.MouseUp(new Point(50d, 150d), MouseButton.Middle);
            });
        });
    }

    [Fact]
    public async Task Frame_AtBoundary_PausesUntilTheContentGrows()
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            MiddleClickScrollBehavior.SetIsEnabled(viewer, false);
            Show(viewer, window =>
            {
                TestUiFrameScheduler frames = new();
                using MiddleClickScrollSession session = StartSession(window, new Point(50d, 50d), frames, null, viewer);
                window.MouseMove(new Point(50d, 150d), RawInputModifiers.MiddleMouseButton);
                frames.RunFrame(TimeSpan.FromSeconds(10d));
                viewer.Offset.Y.Should().Be(viewer.ScrollBarMaximum.Y);
                frames.HasQueuedFrame.Should().BeFalse();
                double previousOffset = viewer.Offset.Y;
                Control content = (Control)(viewer.Content ?? throw new InvalidOperationException());

                content.Height += 2000d;
                window.UpdateLayout();
                frames.RunFrame(TimeSpan.FromSeconds(10.1d));

                viewer.Offset.Y.Should().BeApproximately(previousOffset + 100.47546d, 0.01d);
                frames.HasQueuedFrame.Should().BeTrue();
                session.Dispose();
                window.MouseUp(new Point(50d, 150d), MouseButton.Middle);
            });
        });
    }

    [Fact]
    public async Task Frame_WithOverflowInBothDirections_ScrollsBothAxes()
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            Control content = (Control)(viewer.Content ?? throw new InvalidOperationException());
            content.Width = 2000d;
            MiddleClickScrollBehavior.SetIsEnabled(viewer, false);
            Show(viewer, window =>
            {
                viewer.Offset = new Vector(500d, 500d);
                TestUiFrameScheduler frames = new();
                using MiddleClickScrollSession session = StartSession(window, new Point(150d, 150d), frames, viewer, viewer);
                window.MouseMove(new Point(250d, 50d), RawInputModifiers.MiddleMouseButton);

                frames.RunFrame(TimeSpan.FromMilliseconds(100d));

                viewer.Offset.X.Should().BeApproximately(600.47546d, 0.01d);
                viewer.Offset.Y.Should().BeApproximately(399.52454d, 0.01d);
                session.Dispose();
                window.MouseUp(new Point(250d, 50d), MouseButton.Middle);
            });
        });
    }

    [Theory]
    [InlineData(MouseButton.Middle, 100d)]
    [InlineData(MouseButton.Left, 2000d)]
    [InlineData(MouseButton.Right, 2000d)]
    public async Task PointerPress_WithoutAScrollableMiddleClick_DoesNotStart(MouseButton button, double contentHeight)
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            Control content = (Control)(viewer.Content ?? throw new InvalidOperationException());
            content.Height = contentHeight;
            Show(viewer, window =>
            {
                window.MouseDown(new Point(50d, 50d), button);

                MiddleClickScrollBehavior.GetSession(window).Should().BeNull();
                window.MouseUp(new Point(50d, 50d), button);
            });
        });
    }

    [Fact]
    public async Task MiddleClick_WhenAChildHandlesIt_DoesNotReplaceItsExistingAction()
    {
        await DispatchAsync(() =>
        {
            ScrollViewer viewer = CreateViewer();
            Control content = (Control)(viewer.Content ?? throw new InvalidOperationException());
            content.PointerPressed += (_, e) => e.Handled = true;
            Show(viewer, window =>
            {
                window.MouseDown(new Point(50d, 50d), MouseButton.Middle);

                MiddleClickScrollBehavior.GetSession(window).Should().BeNull();
                window.MouseUp(new Point(50d, 50d), MouseButton.Middle);
            });
        });
    }

    private static ScrollViewer CreateViewer()
    {
        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border { Height = 2000d, Background = Brushes.Transparent }
        };
    }

    private static MiddleClickScrollSession StartSession(Window window, Point origin, TestUiFrameScheduler frames,
        ScrollViewer? horizontal, ScrollViewer? vertical)
    {
        IPointer? pointer = null;
        EventHandler<PointerPressedEventArgs> handler = (_, e) => pointer = e.Pointer;
        window.AddHandler(InputElement.PointerPressedEvent, handler, RoutingStrategies.Tunnel);
        window.MouseDown(origin, MouseButton.Middle);
        window.RemoveHandler(InputElement.PointerPressedEvent, handler);
        MiddleClickScrollSession session = new(window, pointer ?? throw new InvalidOperationException("Mouse input did not provide a pointer."),
            origin, horizontal, vertical, frames, frames, () => { });
        session.Start();

        return session;
    }
}
