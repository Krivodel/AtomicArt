using System.Collections.Immutable;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation.Editing;
using AtomicArt.Desktop.Services.Localization;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class ReferenceEditorViewModel : ObservableObject, IDisposable
{
    public static ImmutableArray<string> Colors { get; } =
        ["#FF4444", "#FFCA28", "#3BD58A", "#3399FF", "#BA75FF", "#FFFFFF", "#111111"];

    public bool IsAvailable => _reference is not null;
    public bool HasLayer => AppliedLayer is not null;
    public bool IsMarkup => Kind == GenerationEditLayerKind.Markup;
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanEdit => Source is not null && !IsLoading;
    public string ButtonText => _textProvider.Get(AppliedLayer?.Kind switch
    {
        GenerationEditLayerKind.Mask => GenerationUiLocalizationKeys.Editor.Mask,
        GenerationEditLayerKind.Markup => GenerationUiLocalizationKeys.Editor.Markup,
        _ => GenerationUiLocalizationKeys.Editor.Title
    });
    public GenerationEditLayerKind Kind => (GenerationEditLayerKind)ModeIndex;
    public ReferenceEditTool Tool => (ReferenceEditTool)ToolIndex;
    public IReadOnlyList<ReferenceEditStroke> Strokes => History.Strokes;
    public GenerationEditLayerDto? AppliedLayer { get; private set; }
    public string SelectedColor
    {
        get => _selectedColor;
        set
        {
            if (SetProperty(ref _selectedColor, value))
            {
                ColorHex = value;
                OnPropertyChanged(nameof(SelectedSwatch));
            }
        }
    }
    public int SelectedSwatch
    {
        get => Colors.IndexOf(SelectedColor);
        set
        {
            if (value >= 0 && value < Colors.Length)
            {
                SelectedColor = Colors[value];
                ColorHex = SelectedColor;
            }
        }
    }

    private ReferenceEditHistory History => IsMarkup ? _markup : _mask;
    private bool CanOpen => IsAvailable && !IsOpen && !IsLoading;
    private bool CanUndo => CanEdit && History.CanUndo;
    private bool CanRedo => CanEdit && History.CanRedo;
    private bool CanClear => CanEdit && Strokes.Count > 0;
    private bool CanApply => CanEdit && (Strokes.Count > 0 || AppliedLayer?.Kind == Kind);

    private readonly IViewModelErrorHandler _errorHandler;
    private readonly ILocalizationTextProvider _textProvider;
    private AttachedImageViewModel? _reference;
    private ImmutableList<ReferenceEditStroke> _appliedStrokes = [];
    private ReferenceEditHistory _mask = new([]);
    private ReferenceEditHistory _markup = new([]);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private ReferenceEditSource? _source;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Kind), nameof(IsMarkup))]
    private int _modeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tool))]
    private int _toolIndex;

    [ObservableProperty]
    private double _brushSize = 24;

    private string _selectedColor = Colors[0];

    [ObservableProperty]
    private string _colorHex = Colors[0];

    [ObservableProperty]
    private bool _hasColorError;

    internal ReferenceEditorViewModel(IViewModelErrorHandler errorHandler, ILocalizationTextProvider textProvider)
    {
        _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
        _textProvider = textProvider ?? throw new ArgumentNullException(nameof(textProvider));
    }

    public void Dispose()
    {
        SetReference(null);
    }

    internal void SetReference(AttachedImageViewModel? reference)
    {
        if (ReferenceEquals(_reference, reference))
        {
            return;
        }

        Close();
        _reference = reference;
        SetAppliedLayer(null, []);
        OnPropertyChanged(nameof(IsAvailable));
        OpenCommand.NotifyCanExecuteChanged();
    }

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ButtonText));
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync(CancellationToken ct)
    {
        if (_reference is not { IsReady: true } reference || !CanOpen)
        {
            return;
        }

        ErrorMessage = null;
        IsLoading = true;
        ModeIndex = (int)(AppliedLayer?.Kind ?? GenerationEditLayerKind.Mask);
        ToolIndex = (int)ReferenceEditTool.Brush;
        ColorHex = SelectedColor;
        _mask = new ReferenceEditHistory(IsMarkup ? [] : _appliedStrokes);
        _markup = new ReferenceEditHistory(IsMarkup ? _appliedStrokes : []);
        IsOpen = true;

        try
        {
            ReferenceEditSource source = await Task.Run(() => ReferenceEditSource.Decode(reference.Content, ct), ct);

            if (ct.IsCancellationRequested)
            {
                source.Dispose();
                return;
            }

            Source = source;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _errorHandler.Log(exception, nameof(OpenAsync));
            ErrorMessage = _textProvider.Get(GenerationUiLocalizationKeys.Attachments.Failed);
        }
        finally
        {
            IsLoading = false;
            RefreshHistory();
        }
    }

    [RelayCommand]
    private void Close()
    {
        OpenCommand.Cancel();
        ApplyCommand.Cancel();
        Dismiss();
    }

    private void Dismiss()
    {
        IsOpen = false;
        ReferenceEditSource? source = Source;
        Source = null;
        source?.Dispose();
        _mask = new ReferenceEditHistory([]);
        _markup = new ReferenceEditHistory([]);
        ErrorMessage = null;
        RefreshHistory();
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync(CancellationToken ct)
    {
        if (!CanApply || Source is not { } source)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        RefreshHistory();
        GenerationEditLayerKind kind = Kind;
        ImmutableList<ReferenceEditStroke> strokes = History.Strokes;

        try
        {
            (GenerationEditLayerDto? layer, string? errorKey) = await Task.Run(
                () => ReferenceLayerRenderer.Encode(source.Width, source.Height, kind, strokes, ct), ct);
            ct.ThrowIfCancellationRequested();

            if (errorKey is not null)
            {
                ErrorMessage = _textProvider.Get(errorKey);
                return;
            }

            SetAppliedLayer(layer, strokes);
            Dismiss();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _errorHandler.Log(exception, nameof(ApplyAsync));
            ErrorMessage = _errorHandler.GetUserMessage(exception);
        }
        finally
        {
            IsLoading = false;
            RefreshHistory();
        }
    }

    [RelayCommand]
    private void AddStroke(ReferenceEditStroke stroke)
    {
        if (!CanEdit || stroke.Points.IsDefaultOrEmpty
            || (stroke.Tool == ReferenceEditTool.Eraser && Strokes.Count == 0))
        {
            return;
        }

        History.Add(stroke);
        OnEdited();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        History.Undo();
        OnEdited();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        History.Redo();
        OnEdited();
    }

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        History.Clear();
        OnEdited();
    }

    private void SetAppliedLayer(GenerationEditLayerDto? layer, ImmutableList<ReferenceEditStroke> strokes)
    {
        AppliedLayer = layer;
        _appliedStrokes = strokes;
        OnPropertyChanged(nameof(AppliedLayer));
        OnPropertyChanged(nameof(HasLayer));
        OnPropertyChanged(nameof(ButtonText));
    }

    private void RefreshHistory()
    {
        OnPropertyChanged(nameof(Strokes));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void OnEdited()
    {
        ErrorMessage = null;
        RefreshHistory();
    }

    partial void OnModeIndexChanged(int value)
    {
        OnEdited();
    }

    partial void OnColorHexChanged(string value)
    {
        ReadOnlySpan<char> digits = value.AsSpan().Trim();

        if (digits.StartsWith("#", StringComparison.Ordinal))
        {
            digits = digits[1..];
        }

        if (digits.Length == 6 && int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int color))
        {
            HasColorError = false;
            SelectedColor = $"#{color:X6}";
        }
        else
        {
            HasColorError = true;
        }
    }
}
