using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

using CommunityToolkit.Mvvm.Input;

using AtomicArt.Desktop.Controls;
using AtomicArt.Desktop.Controls.Gallery;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.ViewModels.Gallery;

namespace AtomicArt.Desktop.Views.Gallery;

public partial class GenerationPreviewControl : UserControl
{
    public IRelayCommand? OpenViewerCommand
    {
        get => GetValue(OpenViewerCommandProperty);
        set => SetValue(OpenViewerCommandProperty, value);
    }
    public IRelayCommand? ShowFailureDetailsCommand
    {
        get => GetValue(ShowFailureDetailsCommandProperty);
        set => SetValue(ShowFailureDetailsCommandProperty, value);
    }
    public double PreviewSize
    {
        get => GetValue(PreviewSizeProperty);
        set => SetValue(PreviewSizeProperty, value);
    }
    public string? PreviewPath
    {
        get => GetValue(PreviewPathProperty);
        set => SetValue(PreviewPathProperty, value);
    }

    public static readonly StyledProperty<IRelayCommand?> OpenViewerCommandProperty =
        AvaloniaProperty.Register<GenerationPreviewControl, IRelayCommand?>(
            nameof(OpenViewerCommand));
    public static readonly StyledProperty<IRelayCommand?> ShowFailureDetailsCommandProperty =
        AvaloniaProperty.Register<GenerationPreviewControl, IRelayCommand?>(
            nameof(ShowFailureDetailsCommand));
    public static readonly StyledProperty<double> PreviewSizeProperty =
        AvaloniaProperty.Register<GenerationPreviewControl, double>(
            nameof(PreviewSize),
            DefaultPreviewSize);
    public static readonly StyledProperty<string?> PreviewPathProperty =
        AvaloniaProperty.Register<GenerationPreviewControl, string?>(
            nameof(PreviewPath));

    internal IGenerationPreviewExpansionHost? ExpansionHost
    {
        get => _expansionHost;
        set => SetExpansionHost(value);
    }
    internal Control? OverflowOwner { get; set; }
    internal bool IsImageDraggingEnabled { get; set; } = true;
    internal bool IsPreviewLoadPending => _previewLoadCancellation is not null;

    private const double DefaultPreviewSize = 220d;

    private readonly GenerationPreviewExpansionController _previewExpansionController;
    private IGenerationPreviewExpansionHost? _expansionHost;
    private IGalleryPreviewBitmapProvider? _previewBitmapProvider;
    private GalleryPreviewSourceScheduler? _previewSourceScheduler;
    private GalleryPreviewBitmapLease? _previewBitmapLease;
    private CancellationTokenSource? _previewLoadCancellation;
    private GalleryImageDragCandidate? _imageDragCandidate;
    private bool _isAttached;
    private bool _preservePreviewOnNextDetach;

    public GenerationPreviewControl()
    {
        InitializeComponent();
        PreviewImage.PropertyChanged += OnPreviewImagePropertyChanged;
        _previewExpansionController = new GenerationPreviewExpansionController(
            this,
            PreviewExpansionHost,
            PreviewShadow,
            PreviewImage,
            PreviewDragSource);
    }

    internal static string? GetImageDragPathOrDefault(GenerationItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        string? imagePath = item.ImagePath;

        if (!item.ShowsGeneratedImage
            || string.IsNullOrWhiteSpace(imagePath)
            || !File.Exists(imagePath))
        {
            return null;
        }

        return imagePath;
    }

    internal static string? GetImageDragPreviewPathOrDefault(GenerationItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        string? thumbnailPath = item.ThumbnailPath;

        if (!string.IsNullOrWhiteSpace(thumbnailPath) && File.Exists(thumbnailPath))
        {
            return thumbnailPath;
        }

        return GetImageDragPathOrDefault(item);
    }

    internal static DataTransfer CreateImageFileDataTransfer(IStorageFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return ImageFileDragSource.CreateDataTransfer(
            file,
            AtomicArtImageDragSourceKind.Gallery);
    }

    internal void SetPreviewBitmapServices(
        IGalleryPreviewBitmapProvider previewBitmapProvider,
        GalleryPreviewSourceScheduler previewSourceScheduler)
    {
        ArgumentNullException.ThrowIfNull(previewBitmapProvider);
        ArgumentNullException.ThrowIfNull(previewSourceScheduler);

        if (ReferenceEquals(_previewBitmapProvider, previewBitmapProvider)
            && ReferenceEquals(_previewSourceScheduler, previewSourceScheduler))
        {
            return;
        }

        _previewBitmapProvider = previewBitmapProvider;
        _previewSourceScheduler = previewSourceScheduler;
        RefreshPreviewBitmap();
    }

    internal void ClearPreviewBitmapServices()
    {
        _preservePreviewOnNextDetach = false;
        CancelPendingPreviewLoad();
        ClearPreviewBitmap();
        _previewBitmapProvider = null;
        _previewSourceScheduler = null;
    }

    internal void BeginRemovalAnimation(int durationMilliseconds)
    {
        PixelLoadingIndicator.FadeOut(durationMilliseconds);
    }

    internal void PrepareForRemovalTransfer()
    {
        _preservePreviewOnNextDetach = _isAttached;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _isAttached = true;
        if (_previewBitmapLease is null)
        {
            RefreshPreviewBitmap();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        CancelPendingPreviewLoad();

        if (_preservePreviewOnNextDetach)
        {
            _preservePreviewOnNextDetach = false;
        }
        else
        {
            ClearPreviewBitmap();
        }

        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PreviewPathProperty)
        {
            RefreshPreviewBitmap();
        }
    }

    private void SetExpansionHost(IGenerationPreviewExpansionHost? host)
    {
        if (!object.ReferenceEquals(_expansionHost, host))
        {
            _expansionHost = host;
            _previewExpansionController.RefreshHost();
        }
    }

    private void OnPreviewDragSourcePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _ = sender;

        if (DataContext is not GenerationItemViewModel item)
        {
            return;
        }

        PointerPoint pointerPoint = e.GetCurrentPoint(this);
        if (!pointerPoint.Properties.IsLeftButtonPressed)
        {
            return;
        }

        string? imagePath = GetImageDragPathOrDefault(item);
        if (imagePath is null)
        {
            return;
        }

        e.Pointer.Capture(PreviewDragSource);
        string previewPath = GetImageDragPreviewPathOrDefault(item) ?? imagePath;
        _imageDragCandidate = new GalleryImageDragCandidate(
            e,
            pointerPoint.Position,
            item,
            imagePath,
            previewPath);

        if (!IsImageDraggingEnabled)
        {
            e.Handled = true;
        }
    }

    private async void OnPreviewDragSourcePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!IsImageDraggingEnabled)
        {
            return;
        }

        _ = sender;

        GalleryImageDragCandidate? dragCandidate = _imageDragCandidate;
        if (dragCandidate is null)
        {
            return;
        }

        PointerPoint pointerPoint = e.GetCurrentPoint(this);
        if (!pointerPoint.Properties.IsLeftButtonPressed)
        {
            _imageDragCandidate = null;
            return;
        }

        if (!PointerDragThreshold.IsReached(dragCandidate.Origin, pointerPoint.Position))
        {
            return;
        }

        _imageDragCandidate = null;
        e.Handled = true;

        try
        {
            await StartImageFileDragAsync(
                dragCandidate.PointerPressedEventArgs,
                dragCandidate.ImagePath,
                dragCandidate.PreviewPath);
        }
        finally
        {
            e.Pointer.Capture(null);
        }
    }

    private void OnPreviewDragSourcePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _ = sender;

        GalleryImageDragCandidate? dragCandidate = _imageDragCandidate;

        _imageDragCandidate = null;
        e.Pointer.Capture(null);

        if (dragCandidate is not null)
        {
            ExecuteOpenViewer(dragCandidate.Item);
            e.Handled = true;
        }
    }

    private void OnPreviewDragSourcePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _ = sender;
        _ = e;

        _imageDragCandidate = null;
    }

    private void OnFailurePreviewPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _ = sender;

        if (DataContext is not GenerationItemViewModel item)
        {
            return;
        }

        ExecuteShowFailureDetails(item);
        e.Handled = true;
    }

    private async Task StartImageFileDragAsync(
        PointerPressedEventArgs e,
        string imagePath,
        string previewPath)
    {
        await ImageFileDragSource.StartAsync(
            this,
            e,
            imagePath,
            previewPath,
            AtomicArtImageDragSourceKind.Gallery);
    }

    private void RefreshPreviewBitmap()
    {
        CancelPendingPreviewLoad();
        ClearPreviewBitmap();

        IGalleryPreviewBitmapProvider? provider = _previewBitmapProvider;
        GalleryPreviewSourceScheduler? sourceScheduler = _previewSourceScheduler;
        string? previewPath = PreviewPath;

        if (!_isAttached
            || provider is null
            || sourceScheduler is null
            || string.IsNullOrWhiteSpace(previewPath))
        {
            return;
        }

        CancellationTokenSource cancellation = new();
        _previewLoadCancellation = cancellation;
        _ = LoadPreviewBitmapAsync(
            provider,
            sourceScheduler,
            previewPath,
            cancellation);
    }

    private async Task LoadPreviewBitmapAsync(
        IGalleryPreviewBitmapProvider provider,
        GalleryPreviewSourceScheduler sourceScheduler,
        string previewPath,
        CancellationTokenSource cancellation)
    {
        GalleryPreviewBitmapLease? lease = null;

        try
        {
            lease = await provider.AcquireAsync(previewPath, cancellation.Token);

            if (lease is null
                || cancellation.IsCancellationRequested
                || !ReferenceEquals(_previewLoadCancellation, cancellation)
                || !_isAttached
                || !string.Equals(PreviewPath, previewPath, StringComparison.OrdinalIgnoreCase))
            {
                lease?.Dispose();
                return;
            }

            await sourceScheduler.PresentAsync(
                () => PresentPreviewBitmap(lease),
                cancellation.Token);
            lease = null;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            lease?.Dispose();
        }
        finally
        {
            if (ReferenceEquals(_previewLoadCancellation, cancellation))
            {
                _previewLoadCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void CancelPendingPreviewLoad()
    {
        CancellationTokenSource? cancellation = _previewLoadCancellation;
        _previewLoadCancellation = null;
        cancellation?.Cancel();
    }

    private void ClearPreviewBitmap()
    {
        PreviewImage.Source = null;
        _previewBitmapLease?.Dispose();
        _previewBitmapLease = null;
    }

    private void OnPreviewImagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == Image.SourceProperty)
        {
            bool hasTransparency = PreviewImage.Source is Bitmap bitmap && bitmap.AlphaFormat != AlphaFormat.Opaque;
            PreviewSurface.Classes.Set("has-transparency", hasTransparency);
            RenderOptions.SetBitmapInterpolationMode(PreviewSurface,
                hasTransparency ? BitmapInterpolationMode.None : BitmapInterpolationMode.Unspecified);
            RenderOptions.SetEdgeMode(PreviewSurface, hasTransparency ? EdgeMode.Aliased : EdgeMode.Unspecified);
        }
    }

    private void PresentPreviewBitmap(GalleryPreviewBitmapLease lease)
    {
        _previewBitmapLease = lease;
        PreviewImage.Source = lease.Bitmap;
    }

    private void ExecuteOpenViewer(GenerationItemViewModel item)
    {
        IRelayCommand? openViewerCommand = OpenViewerCommand;

        if (openViewerCommand?.CanExecute(item) == true)
        {
            openViewerCommand.Execute(item);
        }
    }

    private void ExecuteShowFailureDetails(GenerationItemViewModel item)
    {
        IRelayCommand? showFailureDetailsCommand = ShowFailureDetailsCommand;

        if (showFailureDetailsCommand?.CanExecute(item) == true)
        {
            showFailureDetailsCommand.Execute(item);
        }
    }

    private sealed record GalleryImageDragCandidate(
        PointerPressedEventArgs PointerPressedEventArgs,
        Point Origin,
        GenerationItemViewModel Item,
        string ImagePath,
        string PreviewPath);
}
