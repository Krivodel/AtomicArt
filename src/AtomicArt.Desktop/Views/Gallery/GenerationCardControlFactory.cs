using Microsoft.Extensions.Options;

using Avalonia.Controls;

using AtomicArt.Desktop.Controls.Gallery;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.UiAnimation;

namespace AtomicArt.Desktop.Views.Gallery;

internal sealed class GenerationCardControlFactory : IGalleryCardControlFactory
{
    private readonly IGalleryPreviewBitmapProvider _previewBitmapProvider;
    private readonly GalleryPreviewSourceScheduler _previewSourceScheduler;
    private readonly UiAnimationScheduler _animationScheduler;
    private readonly Stack<GenerationCardControl> _pooledControls = [];
    private readonly int _maximumPooledControlCount;

    public GenerationCardControlFactory(
        IGalleryPreviewBitmapProvider previewBitmapProvider,
        GalleryPreviewSourceScheduler previewSourceScheduler,
        UiAnimationScheduler animationScheduler,
        IOptions<GalleryOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _previewBitmapProvider = previewBitmapProvider
            ?? throw new ArgumentNullException(nameof(previewBitmapProvider));
        _previewSourceScheduler = previewSourceScheduler
            ?? throw new ArgumentNullException(nameof(previewSourceScheduler));
        _animationScheduler = animationScheduler
            ?? throw new ArgumentNullException(nameof(animationScheduler));
        _maximumPooledControlCount =
            options.Value.MaximumPooledCardControlCount;
    }

    public Control Create(
        object item,
        GalleryCardCommands commands,
        IGenerationPreviewExpansionHost previewExpansionHost)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(previewExpansionHost);

        GenerationCardControl control = _pooledControls.Count > 0
            ? _pooledControls.Pop()
            : new GenerationCardControl { FavoriteAnimationScheduler = _animationScheduler };
        PrepareControl(control, commands, previewExpansionHost);

        return control;
    }

    public Control CreateTransient(
        object item,
        GalleryCardCommands commands,
        IGenerationPreviewExpansionHost previewExpansionHost)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(previewExpansionHost);

        GenerationCardControl control = new();
        PrepareControl(control, commands, previewExpansionHost);

        return control;
    }

    public void ApplyCommands(Control control, GalleryCardCommands commands)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(commands);

        GenerationCardControl generationCard = GenerationCardControlFactory.RequireGenerationCard(control);

        generationCard.CopyImageCommand = commands.CopyImage;
        generationCard.SaveAsCommand = commands.SaveAs;
        generationCard.LoadOpenWithApplicationsCommand = commands.LoadOpenWithApplications;
        generationCard.OpenWithApplicationCommand = commands.OpenWithApplication;
        generationCard.ChooseApplicationCommand = commands.ChooseApplication;
        generationCard.OpenViewerCommand = commands.OpenViewer;
        generationCard.ShowFailureDetailsCommand = commands.ShowFailureDetails;
        generationCard.RevealInFolderCommand = commands.RevealInFolder;
        generationCard.RevealInNewFolderWindowCommand =
            commands.RevealInNewFolderWindow;
        generationCard.OpenMetadataCommand = commands.OpenMetadata;
        generationCard.OpenChatCommand = commands.OpenChat;
        generationCard.DeleteOrCancelCommand = commands.DeleteOrCancel;
        generationCard.ToggleFavoriteCommand = commands.ToggleFavorite;
        generationCard.OpenDlss5Command = commands.OpenDlss5;
        generationCard.ToggleSelectionCommand = commands.ToggleSelection;
        generationCard.SelectRangeCommand = commands.SelectRange;
    }

    public void ApplySelectionMode(Control control, bool isSelectionMode)
    {
        ArgumentNullException.ThrowIfNull(control);

        GenerationCardControl generationCard = GenerationCardControlFactory.RequireGenerationCard(control);
        generationCard.IsSelectionMode = isSelectionMode;
    }

    public void ApplySelectionDimming(Control control, bool isDimmed)
    {
        ArgumentNullException.ThrowIfNull(control);

        GenerationCardControl generationCard = GenerationCardControlFactory.RequireGenerationCard(control);
        generationCard.IsSelectionDimmed = isDimmed;
    }

    public bool CanRetainRecycledControl(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        GenerationCardControlFactory.RequireGenerationCard(control);

        return _pooledControls.Count < _maximumPooledControlCount;
    }

    public void Recycle(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        GenerationCardControl generationCard = GenerationCardControlFactory.RequireGenerationCard(control);

        _animationScheduler.Cancel(generationCard);

        if (generationCard.RenderTransform is not null)
        {
            MotionFrameApplier.Apply(generationCard, MotionFrame.Identity);
        }
        else
        {
            generationCard.Opacity = 1d;
        }

        generationCard.ZIndex = 0;
        generationCard.IsSelectionMode = false;
        generationCard.IsSelectionDimmed = false;
        generationCard.DataContext = null;
        generationCard.IsVisible = false;

        if (_pooledControls.Count < _maximumPooledControlCount)
        {
            _pooledControls.Push(generationCard);
        }
    }

    private static GenerationCardControl RequireGenerationCard(Control control)
    {
        if (control is GenerationCardControl generationCard)
        {
            return generationCard;
        }

        throw new ArgumentException(
            $"Expected {nameof(GenerationCardControl)} control.",
            nameof(control));
    }

    private void PrepareControl(
        GenerationCardControl control,
        GalleryCardCommands commands,
        IGenerationPreviewExpansionHost previewExpansionHost)
    {
        control.IsVisible = true;
        control.IsHitTestVisible = true;
        control.PreviewExpansionHost = previewExpansionHost;
        control.SetPreviewBitmapServices(
            _previewBitmapProvider,
            _previewSourceScheduler);
        ApplyCommands(control, commands);
    }
}
