using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using AtomicArt.Desktop.Behaviors;
using AtomicArt.Desktop.Controls;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.UiAnimation;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Desktop.Views.Gallery;

namespace AtomicArt.Desktop.Views.Generation;

public partial class GenerationChatView : UserControl
{
    public bool IsPresented => _isPresented;
    public GenerationReferencePreviewLoader? PreviewLoader
    {
        get => GetValue(PreviewLoaderProperty);
        internal set => SetValue(PreviewLoaderProperty, value);
    }

    public static readonly DirectProperty<GenerationChatView, bool> IsPresentedProperty =
        AvaloniaProperty.RegisterDirect<GenerationChatView, bool>(
            nameof(IsPresented), view => view.IsPresented);
    public static readonly StyledProperty<GenerationReferencePreviewLoader?> PreviewLoaderProperty =
        AvaloniaProperty.Register<GenerationChatView, GenerationReferencePreviewLoader?>(nameof(PreviewLoader));

    internal ILogger<GenerationChatView> PresentationLogger { get; set; } = NullLogger<GenerationChatView>.Instance;

    private const int BranchFadeMilliseconds = 180;
    private const int DimensionReadBatchSize = 8;

    private readonly CollectionChangedSubscription _messagesSubscription;
    private readonly ConditionalWeakTable<IReadOnlyList<GenerationChatMessageViewModel>, ReadingPosition> _positions = new();
    private GenerationChatViewModel? _chat;
    private AvaloniaUiFrameScheduler? _frames;
    private UiAnimationScheduler? _animation;
    private ScrollViewer? _scrollViewer;
    private bool _isPresented;
    private bool _positionReady;
    private bool _arrivalQueued;
    private int _arrivalVersion;
    private int _presentationVersion;
    private int _resizeVersion;
    private bool _followMessageResize;

    public GenerationChatView()
    {
        _messagesSubscription = new CollectionChangedSubscription(OnMessagesChanged);
        InitializeComponent();
        ChatItems.TemplateApplied += OnChatItemsTemplateApplied;
        AddHandler(PointerWheelChangedEvent, OnPointerScrolled, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    internal void TrackMessageResize(GenerationChatMessageView message, TimeSpan duration)
    {
        if (_scrollViewer is not { } scroll || !IsPresented
            || (_chat?.Messages.LastOrDefault() != message.DataContext)
            || scroll.ScrollBarMaximum.Y - scroll.Offset.Y > 1d)
        {
            return;
        }

        int version = ++_resizeVersion;
        _followMessageResize = true;
        DispatcherTimer.RunOnce(() =>
        {
            if (version == _resizeVersion)
            {
                _followMessageResize = false;
            }
        }, duration, DispatcherPriority.Loaded);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        BindChat();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        UnbindChat();
        _frames?.Dispose();
        _frames = null;
        _animation = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (this.IsAttachedToVisualTree())
        {
            BindChat();
        }
    }

    private void BindChat()
    {
        UnbindChat();

        if (DataContext is GenerationChatViewModel chat)
        {
            _chat = chat;
            _messagesSubscription.ReplaceSource(chat.Messages);
            chat.PropertyChanging += OnChatChanging;
            chat.PropertyChanged += OnChatChanged;
            chat.BranchMap.PropertyChanging += OnChatChanging;
            chat.BranchMap.PropertyChanged += OnChatChanged;
            UpdatePresentation();
        }
    }

    private void UnbindChat()
    {
        if (_chat is { } chat)
        {
            RememberPosition();
            _messagesSubscription.Clear();
            chat.PropertyChanging -= OnChatChanging;
            chat.PropertyChanged -= OnChatChanged;
            chat.BranchMap.PropertyChanging -= OnChatChanging;
            chat.BranchMap.PropertyChanged -= OnChatChanged;
            _chat = null;
        }

        UpdatePresentation();
    }

    private void UpdatePresentation()
    {
        int version = ++_presentationVersion;
        _positionReady = false;
        CancelArrivalScroll();

        if (_chat?.IsExpanded != true)
        {
            _animation?.Cancel(PreviousBranch);

            if (_scrollViewer is { } scroll)
            {
                _animation?.Cancel(scroll);
                scroll.Opacity = 1d;
                scroll.IsHitTestVisible = true;
            }

            ClearPreviousBranch();
            SetAndRaise(IsPresentedProperty, ref _isPresented, false);

            return;
        }

        if (!_chat.BranchMap.IsOpen)
        {
            Dispatcher.UIThread.Post(() => _ = TryPreparePresentationAsync(version), DispatcherPriority.Loaded);
        }
    }

    private async Task TryPreparePresentationAsync(int version)
    {
        try
        {
            await PreparePresentationAsync(version);
        }
        catch (Exception ex)
        {
            PresentationLogger.LogError(ex, "Could not prepare the chat history for display");

            if (version == _presentationVersion)
            {
                _chat?.CollapseCommand.Execute(null);
            }
        }
    }

    private async Task PreparePresentationAsync(int version)
    {
        if (version != _presentationVersion || _scrollViewer is not { } scroll
            || TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }

        await PrepareImageLayoutAsync(version);

        if (version != _presentationVersion)
        {
            return;
        }

        RestorePosition(scroll);
        scroll.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Loaded);

        if (version != _presentationVersion)
        {
            return;
        }

        await Task.WhenAll(scroll.GetVisualDescendants()
                    .OfType<GenerationReferencePreviewControl>().Select(preview => preview.PreviewLoad));

        if (version != _presentationVersion)
        {
            return;
        }

        scroll.UpdateLayout();
        RestorePosition(scroll);
        topLevel.RequestAnimationFrame(_ => Present(version, topLevel, scroll));
    }

    private async Task PrepareImageLayoutAsync(int version)
    {
        if (_chat is null || PreviewLoader is not { } loader)
        {
            return;
        }

        IGrouping<string?, GenerationChatImageViewModel>[] images = _chat.Messages.SelectMany(message => message.Images)
            .Where(image => image.Reference is not null).GroupBy(image => image.Reference?.Hash).ToArray();

        foreach (IGrouping<string?, GenerationChatImageViewModel>[] batch in images.Chunk(DimensionReadBatchSize))
        {
            if (version != _presentationVersion)
            {
                return;
            }

            PreviewImageDimensions?[] dimensions = await Task.WhenAll(batch.Select(group => group.First().Reference is { } reference
                ? loader.ReadDimensionsAsync(reference, CancellationToken.None)
                : Task.FromResult<PreviewImageDimensions?>(null)));

            if (version != _presentationVersion)
            {
                return;
            }

            for (int index = 0; index < batch.Length; index++)
            {
                if (dimensions[index] is { Width: > 0, Height: > 0 } size)
                {
                    foreach (GenerationChatImageViewModel image in batch[index])
                    {
                        image.PreviewAspectRatio = size.AspectRatio;
                    }
                }
            }
        }
    }

    private void Present(int version, TopLevel topLevel, ScrollViewer scroll)
    {
        if (version != _presentationVersion)
        {
            return;
        }

        _positionReady = true;
        SetAndRaise(IsPresentedProperty, ref _isPresented, true);
        scroll.IsHitTestVisible = true;

        if (PreviousBranch.IsVisible || scroll.Opacity < 1d)
        {
            _frames ??= new AvaloniaUiFrameScheduler(topLevel);
            _animation ??= new UiAnimationScheduler(_frames);

            if (PreviousBranch.IsVisible)
            {
                _ = _animation.AnimateValueAsync(PreviousBranch, 1d, 0d, BranchFadeMilliseconds, 0,
                    MotionEasing.EaseOut, opacity => PreviousBranch.Opacity = opacity, ClearPreviousBranch);
            }
            else
            {
                _ = _animation.AnimateValueAsync(scroll, 0d, 1d, BranchFadeMilliseconds, 0,
                    MotionEasing.EaseOut, opacity => scroll.Opacity = opacity);
            }
        }
    }

    private void ClearPreviousBranch()
    {
        PreviousBranch.IsVisible = false;
        RenderTargetBitmap? snapshot = PreviousBranchImage.Source as RenderTargetBitmap;
        PreviousBranchImage.Source = null;
        snapshot?.Dispose();
    }

    private void CancelArrivalScroll()
    {
        _resizeVersion++;
        _followMessageResize = false;
        _arrivalVersion++;
        _arrivalQueued = false;

        if (_scrollViewer is { } scroll)
        {
            SmoothScrollBehavior.CancelScrollToEnd(scroll);
        }
    }

    private void RememberPosition()
    {
        if (!_positionReady || _chat is null || _scrollViewer is not { } scroll)
        {
            return;
        }

        _positions.Remove(_chat.Messages);

        if (scroll.ScrollBarMaximum.Y - scroll.Offset.Y <= 1d)
        {
            return;
        }

        Control? anchor = scroll.CurrentAnchor;
        GenerationChatMessageViewModel? message = anchor?.DataContext as GenerationChatMessageViewModel;
        double top = anchor?.TranslatePoint(default, scroll)?.Y ?? 0d;
        _positions.Add(_chat.Messages, new ReadingPosition(message, top, scroll.Offset.Y));
    }

    private void RestorePosition(ScrollViewer scroll)
    {
        if (_chat is null || !_positions.TryGetValue(_chat.Messages, out ReadingPosition? position))
        {
            scroll.ScrollToEnd();
            return;
        }

        double offset = position.Offset;

        if (position.Message is { } message && ChatItems.ContainerFromItem(message) is { } anchor
            && anchor.TranslatePoint(default, scroll) is { } location)
        {
            offset = scroll.Offset.Y + location.Y - position.Top;
        }

        scroll.Offset = new Vector(scroll.Offset.X, offset);
    }

    private void OnChatChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (e.PropertyName is nameof(GenerationChatViewModel.IsExpanded) or nameof(GenerationChatViewModel.ConversationVersion)
            or nameof(GenerationChatBranchMapViewModel.IsOpen))
        {
            RememberPosition();
        }

        if (e.PropertyName != nameof(GenerationChatViewModel.ConversationVersion)
            || !_positionReady || _scrollViewer is not { } scroll || TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }

        _animation?.Cancel(PreviousBranch);
        scroll.IsHitTestVisible = false;

        if (PreviousBranchImage.Source is not null)
        {
            PreviousBranch.Opacity = 1d;

            return;
        }

        try
        {
            PreviousBranchImage.Source = VisualSnapshotRenderer.Capture(topLevel, scroll);
        }
        catch (Exception ex)
        {
            PresentationLogger.LogWarning(ex, "Could not capture the previous chat history");
        }

        PreviousBranch.IsVisible = PreviousBranchImage.Source is not null;
        PreviousBranch.Opacity = 1d;
        scroll.Opacity = PreviousBranch.IsVisible ? 1d : 0d;
    }

    private void OnChatChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GenerationChatViewModel.Messages))
        {
            _messagesSubscription.ReplaceSource(_chat?.Messages);
        }

        if (e.PropertyName is nameof(GenerationChatViewModel.IsExpanded)
            or nameof(GenerationChatBranchMapViewModel.IsOpen)
            or nameof(GenerationChatViewModel.ConversationVersion))
        {
            UpdatePresentation();
        }
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!IsPresented || _arrivalQueued || _scrollViewer is not { } scroll
            || e.NewItems is null || !e.NewItems.OfType<GenerationChatMessageViewModel>().Any(message => message.AnimateInsertion))
        {
            return;
        }

        _arrivalQueued = true;
        int arrival = ++_arrivalVersion;
        int version = _presentationVersion;
        Dispatcher.UIThread.Post(() =>
        {
            if (arrival != _arrivalVersion)
            {
                return;
            }

            _arrivalQueued = false;

            if (IsPresented && version == _presentationVersion
                && this.FindResource(GenerationChatMessageView.MessageArrivalDurationResourceKey) is TimeSpan duration)
            {
                SmoothScrollBehavior.ScrollToEnd(scroll, duration);
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnChatItemsTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        if (_scrollViewer is { } previous)
        {
            _animation?.Cancel(previous);
            previous.ScrollChanged -= OnChatScrolled;
        }

        _scrollViewer = e.NameScope.Find<ScrollViewer>("ChatScrollViewer");

        if (_scrollViewer is { } scroll)
        {
            scroll.ScrollChanged += OnChatScrolled;
        }

        UpdatePresentation();
    }

    private void OnChatScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (_followMessageResize && e.ExtentDelta.Y != 0d && sender is ScrollViewer scroll)
        {
            scroll.ScrollToEnd();
        }
    }

    private void OnPointerScrolled(object? sender, PointerWheelEventArgs e)
    {
        CancelArrivalScroll();
    }

    private sealed record ReadingPosition(GenerationChatMessageViewModel? Message, double Top, double Offset);
}
