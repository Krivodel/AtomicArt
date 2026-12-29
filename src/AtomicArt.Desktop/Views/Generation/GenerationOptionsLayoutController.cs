using System.ComponentModel;

using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;

using AtomicArt.Desktop.Services.UiAnimation;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Views.Generation;

internal sealed class GenerationOptionsLayoutController
{
    private const string InlineClass = "inline";
    private const int TransitionDurationMilliseconds = 180;

    private bool RequiresOffscreenMeasurement => _inlineHost.Content is null && !_popup.IsOpen;

    private static readonly CubicEaseInOut TransitionEasing = new();
    private static readonly Size UnconstrainedSize = new(double.PositiveInfinity, double.PositiveInfinity);

    private readonly Grid _parameterRow;
    private readonly ComboBox _modelSelector;
    private readonly Border _imageSourceHost;
    private readonly ComboBox _imageSourceSelector;
    private readonly Grid _optionsSlot;
    private readonly ContentControl _inlineHost;
    private readonly Border _settingsButtonHost;
    private readonly Button _settingsButton;
    private readonly Popup _popup;
    private readonly Border _flyoutPanel;
    private readonly StackPanel _optionsPanel;
    private readonly Action _closePopup;
    private readonly IUiFrameScheduler? _frameSchedulerOverride;
    private AvaloniaUiFrameScheduler? _ownedFrameScheduler;
    private UiAnimationScheduler? _animationScheduler;
    private TopLevel? _topLevel;
    private DispatcherOperation? _layoutCommitOperation;
    private INotifyPropertyChanged? _viewModel;
    private bool _isAttached;
    private bool _isUpdateScheduled;
    private bool _hasLayout;
    private bool _showInline;
    private bool _isPresented = true;
    private double _progress;
    private double _inlineWidth;
    private double _availableWidth;

    internal GenerationOptionsLayoutController(
        Grid parameterRow,
        ComboBox modelSelector,
        Border imageSourceHost,
        ComboBox imageSourceSelector,
        Grid optionsSlot,
        ContentControl inlineHost,
        Border settingsButtonHost,
        Button settingsButton,
        Popup popup,
        Border flyoutPanel,
        StackPanel optionsPanel,
        Action closePopup,
        IUiFrameScheduler? frameScheduler = null)
    {
        _parameterRow = parameterRow ?? throw new ArgumentNullException(nameof(parameterRow));
        _modelSelector = modelSelector ?? throw new ArgumentNullException(nameof(modelSelector));
        _imageSourceHost = imageSourceHost ?? throw new ArgumentNullException(nameof(imageSourceHost));
        _imageSourceSelector = imageSourceSelector ?? throw new ArgumentNullException(nameof(imageSourceSelector));
        _optionsSlot = optionsSlot ?? throw new ArgumentNullException(nameof(optionsSlot));
        _inlineHost = inlineHost ?? throw new ArgumentNullException(nameof(inlineHost));
        _settingsButtonHost = settingsButtonHost ?? throw new ArgumentNullException(nameof(settingsButtonHost));
        _settingsButton = settingsButton ?? throw new ArgumentNullException(nameof(settingsButton));
        _popup = popup ?? throw new ArgumentNullException(nameof(popup));
        _flyoutPanel = flyoutPanel ?? throw new ArgumentNullException(nameof(flyoutPanel));
        _optionsPanel = optionsPanel ?? throw new ArgumentNullException(nameof(optionsPanel));
        _closePopup = closePopup ?? throw new ArgumentNullException(nameof(closePopup));
        _frameSchedulerOverride = frameScheduler;
    }

    internal void Attach(TopLevel topLevel)
    {
        ArgumentNullException.ThrowIfNull(topLevel);

        if (_isAttached)
        {
            return;
        }

        _isAttached = true;
        _topLevel = topLevel;

        if (_frameSchedulerOverride is not null)
        {
            _animationScheduler = new UiAnimationScheduler(_frameSchedulerOverride);
        }
        else
        {
            _ownedFrameScheduler = new AvaloniaUiFrameScheduler(topLevel);
            _animationScheduler = new UiAnimationScheduler(_ownedFrameScheduler);
        }

        _parameterRow.SizeChanged += OnParameterRowSizeChanged;
        _parameterRow.DataContextChanged += OnDataContextChanged;
        _parameterRow.Loaded += OnParameterRowLoaded;
        topLevel.LayoutUpdated += OnLayoutUpdated;
        UpdateDataContext();
    }

    internal void Detach()
    {
        _isAttached = false;
        _parameterRow.SizeChanged -= OnParameterRowSizeChanged;
        _parameterRow.DataContextChanged -= OnDataContextChanged;
        _parameterRow.Loaded -= OnParameterRowLoaded;

        if (_topLevel is not null)
        {
            _topLevel.LayoutUpdated -= OnLayoutUpdated;
            _topLevel = null;
        }

        _isUpdateScheduled = false;
        _layoutCommitOperation?.Abort();
        _layoutCommitOperation = null;
        UnsubscribeViewModel();
        CompleteTransition();
        _ownedFrameScheduler?.Dispose();
        _ownedFrameScheduler = null;
        _animationScheduler = null;
        _hasLayout = false;
    }

    internal void SetPresented(bool isPresented)
    {
        _isPresented = isPresented;

        if (!isPresented)
        {
            CompleteTransition();
        }
    }

    internal void PreparePopup()
    {
        if (!_showInline)
        {
            CompleteTransition();
        }
    }

    private void UpdateDataContext()
    {
        UnsubscribeViewModel();
        _hasLayout = false;
        _optionsPanel.DataContext = _parameterRow.DataContext;
        _viewModel = _parameterRow.DataContext as INotifyPropertyChanged;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        ScheduleUpdate();
    }

    private void UnsubscribeViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }
    }

    private void ScheduleUpdate()
    {
        if (!_isAttached || _isUpdateScheduled)
        {
            return;
        }

        _isUpdateScheduled = true;
        _parameterRow.InvalidateMeasure();
    }

    private void UpdateLayout()
    {
        _isUpdateScheduled = false;

        if (!_isAttached || _parameterRow.Bounds.Width <= 0d)
        {
            return;
        }

        bool hasOptions = _popup.IsVisible;
        bool showInline = false;

        if (hasOptions)
        {
            _optionsPanel.Classes.Set(InlineClass, true);
            _optionsPanel.Width = double.NaN;
            if (RequiresOffscreenMeasurement)
            {
                LayoutHelper.InvalidateSelfAndChildrenMeasure(_optionsPanel);
            }

            _optionsPanel.Measure(UnconstrainedSize);
            _inlineWidth = _optionsPanel.DesiredSize.Width;
            double fixedWidth = _optionsSlot.Margin.Left + _optionsSlot.Margin.Right;
            double flexibleWidth = 0d;

            if (_imageSourceHost.Child is null && _imageSourceSelector.IsVisible)
            {
                double sourceWidth = _imageSourceSelector.DesiredSize.Width;
                _inlineWidth -= sourceWidth + _optionsPanel.Spacing;
                fixedWidth += sourceWidth;
            }

            foreach (Control child in _parameterRow.Children)
            {
                if (!child.IsVisible
                    || ReferenceEquals(child, _modelSelector)
                    || ReferenceEquals(child, _optionsSlot)
                    || child is Popup)
                {
                    continue;
                }

                child.Measure(UnconstrainedSize);
                fixedWidth += child.DesiredSize.Width;
                if (_parameterRow.ColumnDefinitions[Grid.GetColumn(child)].Width.IsStar)
                {
                    flexibleWidth += Math.Max(0d, child.DesiredSize.Width - child.MinWidth - child.Margin.Left - child.Margin.Right);
                }
            }

            double remainingWidth = _parameterRow.Bounds.Width - fixedWidth;
            _modelSelector.MaxWidth = Math.Max(_modelSelector.MinWidth,
                remainingWidth + flexibleWidth - _settingsButton.Width - _modelSelector.Margin.Left - _modelSelector.Margin.Right);
            _modelSelector.Measure(UnconstrainedSize);
            _availableWidth = Math.Max(_settingsButton.Width, remainingWidth - _modelSelector.DesiredSize.Width);
            showInline = _inlineWidth <= _availableWidth;
        }
        else
        {
            _modelSelector.MaxWidth = double.PositiveInfinity;
        }

        bool targetChanged = _showInline != showInline;
        _showInline = showInline;

        if (showInline)
        {
            if (!ReferenceEquals(_inlineHost.Content, _optionsPanel))
            {
                _closePopup();
                _flyoutPanel.Child = null;
                _optionsPanel.Children.Remove(_imageSourceSelector);
                _imageSourceHost.Child = _imageSourceSelector;
                _inlineHost.Content = _optionsPanel;
            }

            _inlineHost.IsVisible = true;
        }
        else if (targetChanged)
        {
            foreach (ComboBox comboBox in _optionsPanel.GetLogicalDescendants().OfType<ComboBox>().Append(_imageSourceSelector))
            {
                comboBox.IsDropDownOpen = false;
            }

            _inlineHost.IsHitTestVisible = false;
            _settingsButton.IsHitTestVisible = true;
            _settingsButton.Focusable = true;

            if (_optionsPanel.IsKeyboardFocusWithin || _imageSourceHost.IsKeyboardFocusWithin)
            {
                _settingsButton.Focus();
            }
        }

        UpdateOptionsPresentation();
        _optionsSlot.MaxWidth = _availableWidth;
        _inlineHost.MaxWidth = _availableWidth;

        if (!_hasLayout || !hasOptions || !_isPresented || _animationScheduler is null)
        {
            CompleteTransition();
        }
        else if (targetChanged)
        {
            _animationScheduler.Cancel(_inlineHost);
            _settingsButton.IsHitTestVisible = !showInline;
            _settingsButton.Focusable = !showInline;
            _inlineHost.IsHitTestVisible = false;
            SetInlineTabNavigation(KeyboardNavigationMode.None);

            if (showInline && _settingsButton.IsKeyboardFocusWithin)
            {
                TopLevel.GetTopLevel(_parameterRow)?.FocusManager?.Focus(null);
            }

            double targetProgress = showInline ? 1d : 0d;
            int durationMilliseconds = Math.Max(1, (int)Math.Round(
                TransitionDurationMilliseconds * Math.Abs(targetProgress - _progress)));
            _ = _animationScheduler.AnimateValueAsync(
                _inlineHost,
                _progress,
                targetProgress,
                durationMilliseconds,
                0,
                TransitionEasing.Ease,
                ApplyProgress,
                CompleteTransition);
        }
        else
        {
            ApplyProgress(_progress);
        }

        if (!_hasLayout && _layoutCommitOperation is null)
        {
            _layoutCommitOperation = _parameterRow.Dispatcher.InvokeAsync(CommitLayout, DispatcherPriority.Loaded);
        }
    }

    private void UpdateOptionsPresentation()
    {
        bool inline = ReferenceEquals(_inlineHost.Content, _optionsPanel);
        _optionsPanel.Classes.Set(InlineClass, inline);
        _optionsPanel.Width = inline ? _inlineWidth : double.NaN;
    }

    private void CommitLayout()
    {
        _layoutCommitOperation = null;
        _hasLayout = _isAttached;
    }

    private void ApplyProgress(double progress)
    {
        _progress = progress;
        _inlineHost.Opacity = progress;
        _imageSourceHost.Opacity = progress;
        _settingsButtonHost.Opacity = 1d - progress;
    }

    private void CompleteTransition()
    {
        _animationScheduler?.Cancel(_inlineHost);
        ApplyProgress(_showInline ? 1d : 0d);

        if (!_showInline)
        {
            _inlineHost.Content = null;
            if (_imageSourceHost.Child is not null)
            {
                _imageSourceHost.Child = null;
                _optionsPanel.Children.Insert(0, _imageSourceSelector);
            }

            _flyoutPanel.Child = _optionsPanel;
            UpdateOptionsPresentation();
        }

        _inlineHost.IsVisible = _showInline;
        _inlineHost.IsHitTestVisible = _showInline;
        _settingsButton.IsHitTestVisible = !_showInline;
        _settingsButton.Focusable = !_showInline;
        SetInlineTabNavigation(_showInline ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
    }

    private void SetInlineTabNavigation(KeyboardNavigationMode mode)
    {
        KeyboardNavigation.SetTabNavigation(_inlineHost, mode);
        KeyboardNavigation.SetTabNavigation(_imageSourceHost, mode);
    }

    private void OnParameterRowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ScheduleUpdate();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        UpdateDataContext();
    }

    private void OnParameterRowLoaded(object? sender, RoutedEventArgs e)
    {
        ScheduleUpdate();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (_isUpdateScheduled)
        {
            UpdateLayout();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName == nameof(UniversalNanoBananaPanelViewModel.SelectedModel))
        {
            _hasLayout = false;
        }

        ScheduleUpdate();
    }
}
