using System.Collections.Immutable;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;

using AtomicArt.Desktop.Services.Generation.Editing;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Controls.Generation;

public sealed class ReferenceEditorCanvas : Control
{
    private const byte MaskOverlayAlpha = 125;

    private readonly List<SKPoint> _points = [];
    private ReferenceEditorViewModel? _editor;
    private IPointer? _pointer;
    private SKPoint? _cursor;
    private SKPicture? _committedLayer;

    public override void Render(DrawingContext context)
    {
        if (_editor is not { Source: { } source } editor)
        {
            return;
        }

        SKRect bounds = SKRect.Create(source.Width, source.Height);
        using SKPictureRecorder recorder = new();
        SKCanvas canvas = recorder.BeginRecording(bounds);
        canvas.ClipRect(bounds);
        source.Draw(canvas);
        using SKPaint overlay = new()
        {
            Color = SKColors.White.WithAlpha(editor.IsMarkup ? byte.MaxValue : MaskOverlayAlpha)
        };
        canvas.SaveLayer(bounds, overlay);
        _committedLayer ??= RecordLayer(editor, bounds);
        canvas.DrawPicture(_committedLayer);

        if (_points.Count > 0)
        {
            ReferenceLayerRenderer.Draw(canvas, editor.Kind, [CreateStroke(editor)]);
        }

        canvas.Restore();

        if (_cursor is SKPoint position && editor.Tool is ReferenceEditTool.Brush or ReferenceEditTool.Eraser)
        {
            DrawBrushCursor(canvas, position, (float)editor.BrushSize / 2);
        }

        context.Custom(new ReferenceEditorDrawOperation(new Rect(Bounds.Size), recorder.EndRecording()));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return _editor?.Source is { } image ? new Size(image.Width, image.Height) : default;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SetEditor(DataContext as ReferenceEditorViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SetEditor(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (this.IsAttachedToVisualTree())
        {
            SetEditor(DataContext as ReferenceEditorViewModel);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (_editor is not { CanEdit: true }
            || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        Focus();
        _pointer = e.Pointer;
        _pointer.Capture(this);
        Track(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_editor?.CanEdit == true && (_pointer is null || _pointer == e.Pointer))
        {
            Track(e.GetPosition(this));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        Track(e.GetPosition(this));

        if (_editor is { CanEdit: true } editor && _points.Count > 0)
        {
            editor.AddStrokeCommand.Execute(CreateStroke(editor));
        }

        CancelStroke();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _pointer = null;
        _points.Clear();
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        _cursor = null;
        InvalidateVisual();
        base.OnPointerExited(e);
    }

    private void Track(Point position)
    {
        SKPoint point = new((float)position.X, (float)position.Y);
        _cursor = point;

        if (_pointer is not null && (_points.Count == 0 || _points[^1] != point))
        {
            if (_points.Count > 1 && _editor?.Tool is not (ReferenceEditTool.Brush or ReferenceEditTool.Eraser))
            {
                _points[^1] = point;
            }
            else
            {
                _points.Add(point);
            }
        }

        InvalidateVisual();
    }

    private ReferenceEditStroke CreateStroke(ReferenceEditorViewModel editor)
    {
        return new ReferenceEditStroke(
            editor.Tool, (float)editor.BrushSize, SKColor.Parse(editor.SelectedColor), _points.ToImmutableArray());
    }

    private static SKPicture RecordLayer(ReferenceEditorViewModel editor, SKRect bounds)
    {
        using SKPictureRecorder recorder = new();
        SKCanvas canvas = recorder.BeginRecording(bounds);
        ReferenceLayerRenderer.Draw(canvas, editor.Kind, editor.Strokes);

        return recorder.EndRecording();
    }

    private static void DrawBrushCursor(SKCanvas canvas, SKPoint center, float radius)
    {
        using SKPaint outline = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            Color = SKColors.Black,
            StrokeWidth = 2
        };
        canvas.DrawCircle(center, radius, outline);
        outline.Color = SKColors.White;
        outline.StrokeWidth = 1;
        canvas.DrawCircle(center, radius, outline);
    }

    private void SetEditor(ReferenceEditorViewModel? editor)
    {
        if (_editor is not null)
        {
            _editor.PropertyChanged -= OnEditorChanged;
        }

        _editor = editor;

        if (editor is not null)
        {
            editor.PropertyChanged += OnEditorChanged;
        }

        ResetCanvas();
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReferenceEditorViewModel.Source))
        {
            ResetCanvas();
            return;
        }

        if (e.PropertyName == nameof(ReferenceEditorViewModel.Strokes))
        {
            _committedLayer?.Dispose();
            _committedLayer = null;
        }

        if (e.PropertyName is nameof(ReferenceEditorViewModel.Tool) or nameof(ReferenceEditorViewModel.Kind))
        {
            CancelStroke();
        }

        InvalidateVisual();
    }

    private void ResetCanvas()
    {
        _committedLayer?.Dispose();
        _committedLayer = null;
        _cursor = null;
        CancelStroke();
        InvalidateMeasure();
    }

    private void CancelStroke()
    {
        _points.Clear();
        _pointer?.Capture(null);
        _pointer = null;
        InvalidateVisual();
    }
}
