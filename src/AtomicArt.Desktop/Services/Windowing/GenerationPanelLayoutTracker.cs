using Avalonia;
using Avalonia.Controls;

using Microsoft.Extensions.Logging;

using AtomicArt.Desktop.Services.State;

namespace AtomicArt.Desktop.Services.Windowing;

public sealed class GenerationPanelLayoutTracker : IDisposable
{
    private readonly IAppStateStore _stateStore;
    private readonly IStateWriteScheduler _writeScheduler;
    private readonly GenerationPanelLayoutStateSection _stateSection;
    private readonly ILogger<GenerationPanelLayoutTracker> _logger;
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly HashSet<AvaloniaObject> _changedDuringRestore = [];
    private Control? _panel;
    private Control? _chat;
    private RowDefinition? _row;
    private bool _isTracking;
    private bool _isDisposed;

    public GenerationPanelLayoutTracker(
        IAppStateStore stateStore,
        IStateWriteScheduler writeScheduler,
        GenerationPanelLayoutStateSection stateSection,
        ILogger<GenerationPanelLayoutTracker> logger)
    {
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _writeScheduler = writeScheduler ?? throw new ArgumentNullException(nameof(writeScheduler));
        _stateSection = stateSection ?? throw new ArgumentNullException(nameof(stateSection));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task AttachAsync(Control panel, RowDefinition row, Control chat)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(chat);
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (_panel is not null)
        {
            return;
        }

        _panel = panel;
        _chat = chat;
        _row = row;
        double minimumPanelWidth = panel.MaxWidth;
        double minimumChatWidth = chat.MaxWidth;
        panel.PropertyChanged += OnDimensionChanged;
        chat.PropertyChanged += OnDimensionChanged;
        row.PropertyChanged += OnDimensionChanged;
        CancellationToken ct = _lifetimeCancellation.Token;
        GenerationPanelLayoutState state;

        try
        {
            state = await _stateStore.LoadAsync<GenerationPanelLayoutState>(_stateSection, ct);
            state = state.CreateNormalized();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to restore the generation panel dimensions.");
            state = new GenerationPanelLayoutState();
        }

        if (_isDisposed)
        {
            return;
        }

        bool resizedDuringRestore = _changedDuringRestore.Count > 0;
        double panelWidth = Math.Max(minimumPanelWidth, state.Width ?? minimumPanelWidth);

        if (!_changedDuringRestore.Contains(panel))
        {
            panel.SetCurrentValue(Control.MaxWidthProperty, panelWidth);
        }

        if (!_changedDuringRestore.Contains(chat))
        {
            chat.SetCurrentValue(Control.MaxWidthProperty, Math.Max(minimumChatWidth, state.ChatWidth ?? panelWidth));
        }

        if (!_changedDuringRestore.Contains(row) && state.Height is double height)
        {
            row.SetCurrentValue(RowDefinition.HeightProperty, new GridLength(Math.Max(row.MinHeight, height)));
        }

        _changedDuringRestore.Clear();
        _isTracking = true;

        if (resizedDuringRestore)
        {
            ScheduleStateWrite();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _lifetimeCancellation.Cancel();
        _lifetimeCancellation.Dispose();

        if (_panel is not null)
        {
            _panel.PropertyChanged -= OnDimensionChanged;
            _panel = null;
        }

        if (_chat is not null)
        {
            _chat.PropertyChanged -= OnDimensionChanged;
            _chat = null;
        }

        if (_row is not null)
        {
            _row.PropertyChanged -= OnDimensionChanged;
            _row = null;
        }

        _changedDuringRestore.Clear();
    }

    private void ScheduleStateWrite()
    {
        if (!_isTracking || _panel is null || _row is null || _chat is null)
        {
            return;
        }

        GenerationPanelLayoutState state = new GenerationPanelLayoutState
        {
            Width = _panel.MaxWidth,
            ChatWidth = _chat.MaxWidth,
            Height = _row.Height.IsAbsolute ? _row.Height.Value : null
        }.CreateNormalized();

        _writeScheduler.ScheduleWrite(_stateSection, state);
    }

    private void OnDimensionChanged(object? sender, AvaloniaPropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.Property != Control.MaxWidthProperty && eventArgs.Property != RowDefinition.HeightProperty)
        {
            return;
        }

        if (!_isTracking)
        {
            _changedDuringRestore.Add(eventArgs.Sender);
            return;
        }

        ScheduleStateWrite();
    }
}
