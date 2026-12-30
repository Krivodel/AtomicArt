using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Pica.Viewer.Services;

using AtomicArt.Desktop.Controls;
using AtomicArt.Desktop.Controls.Gallery;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.UiAnimation;
using AtomicArt.Desktop.ViewModels.Gallery;

namespace AtomicArt.Desktop.Views.Gallery;

public partial class GenerationCardControl :
    UserControl,
    IGalleryCardSurfaceProvider,
    IGalleryRemovalAnimationParticipant
{
    public IRelayCommand? CopyImageCommand
    {
        get => GetValue(GenerationCardControl.CopyImageCommandProperty);
        set => SetValue(GenerationCardControl.CopyImageCommandProperty, value);
    }
    public IRelayCommand? SaveAsCommand
    {
        get => GetValue(GenerationCardControl.SaveAsCommandProperty);
        set => SetValue(GenerationCardControl.SaveAsCommandProperty, value);
    }
    public IRelayCommand? LoadOpenWithApplicationsCommand
    {
        get => GetValue(GenerationCardControl.LoadOpenWithApplicationsCommandProperty);
        set => SetValue(GenerationCardControl.LoadOpenWithApplicationsCommandProperty, value);
    }
    public IRelayCommand? OpenWithApplicationCommand
    {
        get => GetValue(GenerationCardControl.OpenWithApplicationCommandProperty);
        set => SetValue(GenerationCardControl.OpenWithApplicationCommandProperty, value);
    }
    public IRelayCommand? ChooseApplicationCommand
    {
        get => GetValue(GenerationCardControl.ChooseApplicationCommandProperty);
        set => SetValue(GenerationCardControl.ChooseApplicationCommandProperty, value);
    }
    public IRelayCommand? RevealInFolderCommand
    {
        get => GetValue(GenerationCardControl.RevealInFolderCommandProperty);
        set => SetValue(GenerationCardControl.RevealInFolderCommandProperty, value);
    }
    public IRelayCommand? RevealInNewFolderWindowCommand
    {
        get => GetValue(GenerationCardControl.RevealInNewFolderWindowCommandProperty);
        set => SetValue(GenerationCardControl.RevealInNewFolderWindowCommandProperty, value);
    }
    public IRelayCommand? OpenViewerCommand
    {
        get => GetValue(GenerationCardControl.OpenViewerCommandProperty);
        set => SetValue(GenerationCardControl.OpenViewerCommandProperty, value);
    }
    public IRelayCommand? ShowFailureDetailsCommand
    {
        get => GetValue(GenerationCardControl.ShowFailureDetailsCommandProperty);
        set => SetValue(GenerationCardControl.ShowFailureDetailsCommandProperty, value);
    }
    public IRelayCommand? OpenMetadataCommand
    {
        get => GetValue(GenerationCardControl.OpenMetadataCommandProperty);
        set => SetValue(GenerationCardControl.OpenMetadataCommandProperty, value);
    }
    public IRelayCommand? OpenChatCommand
    {
        get => GetValue(OpenChatCommandProperty);
        set => SetValue(OpenChatCommandProperty, value);
    }
    public IRelayCommand? DeleteOrCancelCommand
    {
        get => GetValue(GenerationCardControl.DeleteOrCancelCommandProperty);
        set => SetValue(GenerationCardControl.DeleteOrCancelCommandProperty, value);
    }
    public IRelayCommand? ToggleFavoriteCommand
    {
        get => GetValue(GenerationCardControl.ToggleFavoriteCommandProperty);
        set => SetValue(GenerationCardControl.ToggleFavoriteCommandProperty, value);
    }
    public IRelayCommand? OpenDlss5Command
    {
        get => GetValue(GenerationCardControl.OpenDlss5CommandProperty);
        set => SetValue(GenerationCardControl.OpenDlss5CommandProperty, value);
    }
    public IRelayCommand? ToggleSelectionCommand
    {
        get => GetValue(GenerationCardControl.ToggleSelectionCommandProperty);
        set => SetValue(GenerationCardControl.ToggleSelectionCommandProperty, value);
    }
    public IRelayCommand? SelectRangeCommand
    {
        get => GetValue(GenerationCardControl.SelectRangeCommandProperty);
        set => SetValue(GenerationCardControl.SelectRangeCommandProperty, value);
    }
    public bool IsSelectionMode
    {
        get => GetValue(GenerationCardControl.IsSelectionModeProperty);
        set => SetValue(GenerationCardControl.IsSelectionModeProperty, value);
    }
    public bool IsSelectionDimmed
    {
        get => GetValue(GenerationCardControl.IsSelectionDimmedProperty);
        set => SetValue(GenerationCardControl.IsSelectionDimmedProperty, value);
    }

    public static readonly StyledProperty<IRelayCommand?> CopyImageCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(CopyImageCommand));
    public static readonly StyledProperty<IRelayCommand?> SaveAsCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(SaveAsCommand));
    public static readonly StyledProperty<IRelayCommand?> LoadOpenWithApplicationsCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(LoadOpenWithApplicationsCommand));
    public static readonly StyledProperty<IRelayCommand?> OpenWithApplicationCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(OpenWithApplicationCommand));
    public static readonly StyledProperty<IRelayCommand?> ChooseApplicationCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(ChooseApplicationCommand));
    public static readonly StyledProperty<IRelayCommand?> RevealInFolderCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(RevealInFolderCommand));
    public static readonly StyledProperty<IRelayCommand?> RevealInNewFolderWindowCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(RevealInNewFolderWindowCommand));
    public static readonly StyledProperty<IRelayCommand?> OpenViewerCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(OpenViewerCommand));
    public static readonly StyledProperty<IRelayCommand?> ShowFailureDetailsCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(ShowFailureDetailsCommand));
    public static readonly StyledProperty<IRelayCommand?> OpenMetadataCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(OpenMetadataCommand));
    public static readonly StyledProperty<IRelayCommand?> OpenChatCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(nameof(OpenChatCommand));
    public static readonly StyledProperty<IRelayCommand?> DeleteOrCancelCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(DeleteOrCancelCommand));
    public static readonly StyledProperty<IRelayCommand?> ToggleFavoriteCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(ToggleFavoriteCommand));
    public static readonly StyledProperty<IRelayCommand?> OpenDlss5CommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(OpenDlss5Command));
    public static readonly StyledProperty<IRelayCommand?> ToggleSelectionCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(ToggleSelectionCommand));
    public static readonly StyledProperty<IRelayCommand?> SelectRangeCommandProperty =
        AvaloniaProperty.Register<GenerationCardControl, IRelayCommand?>(
            nameof(SelectRangeCommand));
    public static readonly StyledProperty<bool> IsSelectionModeProperty =
        AvaloniaProperty.Register<GenerationCardControl, bool>(
            nameof(IsSelectionMode));
    public static readonly StyledProperty<bool> IsSelectionDimmedProperty =
        AvaloniaProperty.Register<GenerationCardControl, bool>(
            nameof(IsSelectionDimmed));

    internal IGenerationPreviewExpansionHost? PreviewExpansionHost
    {
        get => GenerationPreview.ExpansionHost;
        set => GenerationPreview.ExpansionHost = value;
    }

    internal UiAnimationScheduler? FavoriteAnimationScheduler { get; init; }

    private GenerationItemViewModel? _favoriteSource;
    private FavoritePixelWave? _favoriteWave;
    private readonly OpenWithApplicationIconStore _openWithIcons = new();
    private PromptDragCandidate? _promptDragCandidate;
    private bool _isPromptDragActive;
    private long _openWithLoadVersion;

    public GenerationCardControl()
    {
        InitializeComponent();
        GenerationPreview.OverflowOwner = this;
        AttachPromptDragHandlers();
        OpenWithMenuItem.PropertyChanged += OnOpenWithMenuItemPropertyChanged;

        if (GenerationCardContainer.ContextFlyout is AnimatedContextMenuFlyout contextFlyout)
        {
            contextFlyout.Opening += OnContextFlyoutOpening;
        }

        GenerationCardContainer.AddHandler(
            PointerPressedEvent,
            OnContextMenuPointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    Control IGalleryCardSurfaceProvider.CardSurface => GenerationCardRoot;

    void IGalleryRemovalAnimationParticipant.PrepareForRemovalTransfer()
    {
        FinishFavoriteWave();
        GenerationPreview.PrepareForRemovalTransfer();
    }

    void IGalleryRemovalAnimationParticipant.BeginRemovalAnimation(
        int durationMilliseconds)
    {
        GenerationPreview.BeginRemovalAnimation(durationMilliseconds);
    }

    internal static string? GetImageDragPathOrDefault(GenerationItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return GenerationPreviewControl.GetImageDragPathOrDefault(item);
    }

    internal static string? GetImageDragPreviewPathOrDefault(GenerationItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return GenerationPreviewControl.GetImageDragPreviewPathOrDefault(item);
    }

    internal static DataTransfer CreateImageFileDataTransfer(IStorageFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return GenerationPreviewControl.CreateImageFileDataTransfer(file);
    }

    internal static IRelayCommand? ResolveFileRevealCommand(
        KeyModifiers modifiers,
        IRelayCommand? defaultCommand,
        IRelayCommand? openNewWindowCommand)
    {
        return AlternateActionModifierPolicy.IsActive(modifiers)
            ? openNewWindowCommand
            : defaultCommand;
    }

    internal static IRelayCommand? ResolveSelectionCommand(
        KeyModifiers modifiers,
        IRelayCommand? toggleCommand,
        IRelayCommand? rangeCommand)
    {
        return modifiers.HasFlag(KeyModifiers.Shift)
            ? rangeCommand
            : toggleCommand;
    }

    internal bool IsSelectionGestureBlockedHit(Visual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);

        return (GenerationCardControl.IsVisualOrDescendantOf(visual, RevealInFolderButton))
            || (GenerationCardControl.IsVisualOrDescendantOf(visual, DeleteButton));
    }

    internal void SetPreviewBitmapServices(
        IGalleryPreviewBitmapProvider previewBitmapProvider,
        GalleryPreviewSourceScheduler previewSourceScheduler)
    {
        GenerationPreview.SetPreviewBitmapServices(
            previewBitmapProvider,
            previewSourceScheduler);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs eventArgs)
    {
        base.OnAttachedToVisualTree(eventArgs);
        SetFavoriteSource(DataContext as GenerationItemViewModel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
        {
            SetFavoriteSource(DataContext as GenerationItemViewModel);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs eventArgs)
    {
        SetFavoriteSource(null);
        _openWithLoadVersion++;
        ClearOpenWithApplicationItems(OpenWithMenuItem);
        base.OnDetachedFromVisualTree(eventArgs);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty && !IsVisible && _favoriteWave is not null)
        {
            FinishFavoriteWave();
        }

        if (change.Property == GenerationCardControl.IsSelectionDimmedProperty)
        {
            PseudoClasses.Set(
                ":selection-dimmed",
                change.GetNewValue<bool>());
        }
    }

    private void SetFavoriteSource(GenerationItemViewModel? item)
    {
        if (ReferenceEquals(_favoriteSource, item))
        {
            return;
        }

        if (_favoriteSource is not null)
        {
            _favoriteSource.PropertyChanged -= OnFavoriteChanged;
        }

        _favoriteSource = item;
        if (item is not null)
        {
            item.PropertyChanged += OnFavoriteChanged;
        }

        FinishFavoriteWave();
    }

    private void OnFavoriteChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GenerationItemViewModel.IsFavorite) || _favoriteSource is null)
        {
            return;
        }

        if (FavoriteAnimationScheduler is not { } scheduler
            || !IsEffectivelyVisible
            || Opacity <= 0d
            || GenerationCardInfo.Bounds.Width <= 0d
            || !WindowPresentationState.IsPresented(TopLevel.GetTopLevel(this)))
        {
            FinishFavoriteWave();
            return;
        }

        if (_favoriteWave is null)
        {
            _favoriteWave = new FavoritePixelWave(GenerationCardRoot, CardInfoHover, FavoriteAccent);
            CardInfoLayers.Children.Insert(1, _favoriteWave);
            GenerationCardInfo.Classes.Remove("favorite");
            FavoriteAccent.IsVisible = true;
        }

        _favoriteWave.Play(scheduler, _favoriteSource.IsFavorite, FinishFavoriteWave);
    }

    private void FinishFavoriteWave()
    {
        if (_favoriteWave is not null)
        {
            FavoriteAnimationScheduler?.Cancel(_favoriteWave);
            _favoriteWave.Reset();
            CardInfoLayers.Children.Remove(_favoriteWave);
            _favoriteWave = null;
        }

        bool favorite = _favoriteSource?.IsFavorite == true;
        GenerationCardInfo.Classes.Set("favorite", favorite);
        FavoriteAccent.IsVisible = favorite;
    }

    private static bool IsVisualOrDescendantOf(Visual visual, Visual ancestor)
    {
        return (ReferenceEquals(visual, ancestor))
            || (visual.GetVisualAncestors().Contains(ancestor));
    }

    private void ExecuteCardInfoAction(GenerationItemViewModel item)
    {
        IRelayCommand? command = item.SupportsChat ? OpenChatCommand : OpenMetadataCommand;

        if (command?.CanExecute(item) == true)
        {
            command.Execute(item);
        }
    }

    private void AttachPromptDragHandlers()
    {
        PromptDragSource.AddHandler(
            PointerPressedEvent,
            OnPromptDragSourcePointerPressed,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        PromptDragSource.AddHandler(
            PointerMovedEvent,
            OnPromptDragSourcePointerMoved,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        PromptDragSource.AddHandler(
            PointerReleasedEvent,
            OnPromptDragSourcePointerReleased,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        PromptDragSource.PointerCaptureLost +=
            OnPromptDragSourcePointerCaptureLost;
    }

    private void ClearOpenWithApplicationItems(MenuItem menuItem)
    {
        while (menuItem.Items.Count > 1)
        {
            menuItem.Items.RemoveAt(0);
        }

        _openWithIcons.Clear();
    }

    private void OnContextMenuPointerPressed(
        object? sender,
        PointerPressedEventArgs eventArgs)
    {
        _ = sender;

        if ((eventArgs.GetCurrentPoint(GenerationCardContainer)
                        .Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
            && (GenerationCardContainer.ContextFlyout
                        is AnimatedContextMenuFlyout contextFlyout))
        {
            eventArgs.Handled = true;
            contextFlyout.ShowAt(GenerationCardContainer, true);
        }
    }

    private void OnContextFlyoutOpening(object? sender, EventArgs eventArgs)
    {
        _ = sender;
        _ = eventArgs;
        OpenWithMenuItem.IsEnabled =
            LoadOpenWithApplicationsCommand?.CanExecute(DataContext) == true;
    }

    private async void OnOpenWithSubmenuOpened(
        object? sender,
        RoutedEventArgs eventArgs)
    {
        _ = eventArgs;

        if ((sender is not MenuItem menuItem)
            || (DataContext is not GenerationItemViewModel item)
            || (item.ImagePath is not string imagePath)
            || (LoadOpenWithApplicationsCommand is not IAsyncRelayCommand command)
            || (!command.CanExecute(item)))
        {
            return;
        }

        long loadVersion = ++_openWithLoadVersion;

        ClearOpenWithApplicationItems(menuItem);

        await command.ExecuteAsync(item);

        if ((loadVersion != _openWithLoadVersion)
            || (!ReferenceEquals(DataContext, item))
            || (!string.Equals(item.ImagePath, imagePath, StringComparison.Ordinal))
            || (!menuItem.IsSubMenuOpen))
        {
            return;
        }

        int index = 0;

        foreach (OpenWithApplication application in item.OpenWithApplications)
        {
            TextBlock header = new() { Text = application.DisplayName };
            header.Classes.Add("context-menu-item-header");
            Image? icon = _openWithIcons.CreateIcon(application);
            icon?.Classes.Add("gallery-open-with-application-icon");
            MenuItem applicationMenuItem = new()
            {
                Header = header,
                Icon = icon,
                Command = OpenWithApplicationCommand,
                CommandParameter = new GalleryOpenWithApplicationRequest(
                    item,
                    imagePath,
                    application)
            };
            menuItem.Items.Insert(index++, applicationMenuItem);
        }
    }

    private void OnOpenWithMenuItemPropertyChanged(
        object? sender,
        AvaloniaPropertyChangedEventArgs eventArgs)
    {
        _ = sender;

        if ((eventArgs.Property == MenuItem.IsSubMenuOpenProperty)
            && !OpenWithMenuItem.IsSubMenuOpen)
        {
            _openWithLoadVersion++;
            ClearOpenWithApplicationItems(OpenWithMenuItem);
        }
    }

    private void OnRevealInFolderClick(object? sender, RoutedEventArgs eventArgs)
    {
        _ = sender;

        if (DataContext is not GenerationItemViewModel item)
        {
            return;
        }

        KeyModifiers modifiers = PreviewExpansionHost?.CurrentKeyModifiers
                    ?? KeyModifiers.None;
        IRelayCommand? command = GenerationCardControl.ResolveFileRevealCommand(
            modifiers,
            RevealInFolderCommand,
            RevealInNewFolderWindowCommand);

        if (command?.CanExecute(item) == true)
        {
            command.Execute(item);
            eventArgs.Handled = true;
        }
    }

    private void OnSelectionClick(object? sender, RoutedEventArgs eventArgs)
    {
        _ = sender;

        if (DataContext is not GenerationItemViewModel item)
        {
            return;
        }

        KeyModifiers modifiers = PreviewExpansionHost?.CurrentKeyModifiers
                    ?? KeyModifiers.None;
        IRelayCommand? command = GenerationCardControl.ResolveSelectionCommand(
            modifiers,
            ToggleSelectionCommand,
            SelectRangeCommand);

        if (command?.CanExecute(item) == true)
        {
            command.Execute(item);
            eventArgs.Handled = true;
        }
    }

    private void OnPromptDragSourcePointerPressed(
        object? sender,
        PointerPressedEventArgs eventArgs)
    {
        _ = sender;

        if (DataContext is not GenerationItemViewModel item)
        {
            return;
        }

        PointerPoint pointerPoint = eventArgs.GetCurrentPoint(this);

        if (!pointerPoint.Properties.IsLeftButtonPressed)
        {
            return;
        }

        eventArgs.Pointer.Capture(PromptDragSource);
        _promptDragCandidate = new PromptDragCandidate(
            eventArgs,
            pointerPoint.Position,
            item.Prompt);
    }

    private async void OnPromptDragSourcePointerMoved(
        object? sender,
        PointerEventArgs eventArgs)
    {
        _ = sender;

        PromptDragCandidate? dragCandidate = _promptDragCandidate;

        if (dragCandidate is null)
        {
            return;
        }

        PointerPoint pointerPoint = eventArgs.GetCurrentPoint(this);

        if (!pointerPoint.Properties.IsLeftButtonPressed)
        {
            _promptDragCandidate = null;

            return;
        }

        if ((!PointerDragThreshold.IsReached(
            dragCandidate.Origin,
            pointerPoint.Position))
            || (string.IsNullOrWhiteSpace(dragCandidate.Prompt)))
        {
            return;
        }

        _promptDragCandidate = null;
        _isPromptDragActive = true;
        eventArgs.Handled = true;

        try
        {
            DataTransfer dataTransfer = AtomicArtPromptDragData.Create(
                dragCandidate.Prompt);
            DragPreviewWindow? previewWindow = OperatingSystem.IsWindows()
                ? DragPreviewWindow.CreatePrompt(dragCandidate.Prompt)
                : null;
            await DragPreviewWindow.DoDragDropAsync(
                dragCandidate.PointerPressedEventArgs,
                dataTransfer,
                previewWindow,
                TopLevel.GetTopLevel(this) as Window);
        }
        finally
        {
            _isPromptDragActive = false;
            eventArgs.Pointer.Capture(null);
        }
    }

    private void OnPromptDragSourcePointerReleased(
        object? sender,
        PointerReleasedEventArgs eventArgs)
    {
        _ = sender;

        _promptDragCandidate = null;
        eventArgs.Pointer.Capture(null);
    }

    private void OnPromptDragSourcePointerCaptureLost(
        object? sender,
        PointerCaptureLostEventArgs eventArgs)
    {
        _ = sender;
        _ = eventArgs;

        _promptDragCandidate = null;
    }

    private void OnPromptDragSourceClick(object? sender, RoutedEventArgs eventArgs)
    {
        _ = sender;

        if ((_isPromptDragActive)
            || (DataContext is not GenerationItemViewModel item))
        {
            return;
        }

        ExecuteCardInfoAction(item);
        eventArgs.Handled = true;
    }

    private sealed record PromptDragCandidate(
        PointerPressedEventArgs PointerPressedEventArgs,
        Point Origin,
        string Prompt);
}
