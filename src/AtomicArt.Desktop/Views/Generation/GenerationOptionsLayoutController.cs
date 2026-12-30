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
    private const string CompactClass = "compact";
    private const string InlineClass = "inline";
    private const int TransitionDurationMilliseconds = 180;

    private bool RequiresOffscreenMeasurement => _inlineHost.Content is null && !_popup.IsOpen;

    private static readonly CubicEaseInOut TransitionEasing = new();
    private static readonly Size UnconstrainedSize = new(double.PositiveInfinity, double.PositiveInfinity);

    private readonly GenerationParameterWidths _fieldWidths = new();
    private readonly Grid _parameterRow;
    private readonly ComboBox _modelSelector;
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
    private double _regularWidth;
    private double _compactWidth;
    private double _inlineWidth;
    private double _availableWidth;

    internal GenerationOptionsLayoutController(
        Grid parameterRow,
        ComboBox modelSelector,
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
        _optionsPanel.AddHandler(SelectingItemsControl.SelectionChangedEvent, OnOptionSelectionChanged);
        topLevel.LayoutUpdated += OnLayoutUpdated;
        UpdateDataContext();
    }

    internal void Detach()
    {
        _isAttached = false;
        _parameterRow.SizeChanged -= OnParameterRowSizeChanged;
        _parameterRow.DataContextChanged -= OnDataContextChanged;
        _parameterRow.Loaded -= OnParameterRowLoaded;
        _optionsPanel.RemoveHandler(SelectingItemsControl.SelectionChangedEvent, OnOptionSelectionChanged);

        if (_topLevel is not null)
        {
            _topLevel.LayoutUpdated -= OnLayoutUpdated;
            _topLevel = null;
        }

        _isUpdateScheduled = false;
        _layoutCommitOperation?.Abort();
        _layoutCommitOperation = null;
        UnsubscribeViewModel();
        _fieldWidths.Reset();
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
        _regularWidth = 0d;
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
            bool wasCompact = _optionsPanel.Classes.Contains(CompactClass);
            _optionsPanel.Classes.Set(InlineClass, true);
            _optionsPanel.Width = double.NaN;

            showInline = FitParameters();

            if (showInline)
            {
                _inlineWidth = _optionsPanel.DesiredSize.Width;
            }
            else if (_inlineHost.Content is not null)
            {
                _optionsPanel.Classes.Set(CompactClass, wasCompact);
            }
        }
        else
        {
            _fieldWidths.Reset();
            _parameterRow.Classes.Remove(CompactClass);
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
                _inlineHost.Content = _optionsPanel;
                if (!_fieldWidths.IsEmpty)
                {
                    _regularWidth = 0d;
                    ScheduleUpdate();
                }
            }

            _inlineHost.IsVisible = true;
        }
        else if (targetChanged)
        {
            foreach (ComboBox comboBox in _optionsPanel.GetLogicalDescendants().OfType<ComboBox>())
            {
                comboBox.IsDropDownOpen = false;
            }

            _inlineHost.IsHitTestVisible = false;
            _settingsButton.IsHitTestVisible = true;
            _settingsButton.Focusable = true;

            if (_optionsPanel.IsKeyboardFocusWithin)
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
            KeyboardNavigation.SetTabNavigation(_inlineHost, KeyboardNavigationMode.None);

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

    private bool FitParameters()
    {
        double width = _parameterRow.Bounds.Width;
        if (_regularWidth > 0d && width < _compactWidth)
        {
            _fieldWidths.Reset();
            MeasureParameters(true);
            return false;
        }

        if (_fieldWidths.IsEmpty || width >= _regularWidth)
        {
            _fieldWidths.Reset();
            _regularWidth = MeasureParameters(false);
            if (width >= _regularWidth)
            {
                _compactWidth = 0d;
                return true;
            }

            _fieldWidths.Capture(_parameterRow, _optionsSlot, _optionsPanel);
            _compactWidth = MeasureParameters(true);
            if (width < _compactWidth)
            {
                _fieldWidths.Reset();
                return false;
            }

            _fieldWidths.MeasureCompactWidths();
        }

        _fieldWidths.Distribute(width - _compactWidth);
        MeasureParameters(true);
        return true;
    }

    private double MeasureParameters(bool compact)
    {
        bool rowChanged = _parameterRow.Classes.Contains(CompactClass) != compact;
        bool optionsChanged = _optionsPanel.Classes.Contains(CompactClass) != compact;
        _parameterRow.Classes.Set(CompactClass, compact);
        _optionsPanel.Classes.Set(CompactClass, compact);

        double optionsWidth = MeasureWidth(_optionsPanel, RequiresOffscreenMeasurement || optionsChanged);
        double fixedWidth = _optionsSlot.Margin.Left + _optionsSlot.Margin.Right;
        double flexibleWidth = 0d;

        foreach (Control child in _parameterRow.Children)
        {
            if (!child.IsVisible
                || ReferenceEquals(child, _modelSelector)
                || ReferenceEquals(child, _optionsSlot)
                || child is Popup)
            {
                continue;
            }

            fixedWidth += MeasureWidth(child, rowChanged);
            if (_parameterRow.ColumnDefinitions[Grid.GetColumn(child)].Width.IsStar)
            {
                flexibleWidth += Math.Max(0d, child.DesiredSize.Width - child.MinWidth - child.Margin.Left - child.Margin.Right);
            }
        }

        double remainingWidth = _parameterRow.Bounds.Width - fixedWidth;
        _modelSelector.MaxWidth = Math.Max(_modelSelector.MinWidth,
            remainingWidth + flexibleWidth - _settingsButton.Width - _modelSelector.Margin.Left - _modelSelector.Margin.Right);
        double modelWidth = MeasureWidth(_modelSelector, rowChanged);
        _availableWidth = Math.Max(_settingsButton.Width, remainingWidth - modelWidth);
        return fixedWidth + modelWidth + optionsWidth;
    }

    private static double MeasureWidth(Control control, bool invalidate)
    {
        if (invalidate)
        {
            LayoutHelper.InvalidateSelfAndChildrenMeasure(control);
        }

        control.Measure(UnconstrainedSize);
        return control.DesiredSize.Width;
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
        _settingsButtonHost.Opacity = 1d - progress;
    }

    private void CompleteTransition()
    {
        _animationScheduler?.Cancel(_inlineHost);
        ApplyProgress(_showInline ? 1d : 0d);

        if (!_showInline)
        {
            _inlineHost.Content = null;
            _flyoutPanel.Child = _optionsPanel;
            UpdateOptionsPresentation();
        }

        _inlineHost.IsVisible = _showInline;
        _inlineHost.IsHitTestVisible = _showInline;
        _settingsButton.IsHitTestVisible = !_showInline;
        _settingsButton.Focusable = !_showInline;
        KeyboardNavigation.SetTabNavigation(_inlineHost, _showInline ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
    }

    private void OnOptionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source is ComboBox { DataContext: GenerationModelParameterViewModel })
        {
            _regularWidth = 0d;
            ScheduleUpdate();
        }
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
        _regularWidth = 0d;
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
        _regularWidth = 0d;

        if (string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName == nameof(UniversalNanoBananaPanelViewModel.SelectedModel))
        {
            _hasLayout = false;
        }

        ScheduleUpdate();
    }
}
