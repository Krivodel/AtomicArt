using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace AtomicArt.Desktop.Controls.Generation;

public sealed class MarkupColorWheel : Control
{
    public static readonly StyledProperty<string> SelectedColorProperty = AvaloniaProperty.Register<MarkupColorWheel, string>(
        nameof(SelectedColor), "#000000", defaultBindingMode: BindingMode.TwoWay);

    public string SelectedColor
    {
        get => GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    private const double MarkerRadius = 7d;
    private double Diameter => Math.Min(Bounds.Width, Bounds.Height);
    private double Thickness => Diameter * 0.085;
    private double Radius => (Diameter - Thickness) / 2 - MarkerRadius;
    private Point Center => new(Bounds.Width / 2, Bounds.Height / 2);
    private Rect Field
    {
        get
        {
            double halfSide = (Radius - Thickness / 2 - MarkerRadius - 2) / Math.Sqrt(2);
            return new Rect(Center.X - halfSide, Center.Y - halfSide, halfSide * 2, halfSide * 2);
        }
    }

    private readonly LinearGradientBrush _shade = new()
    {
        StartPoint = RelativePoint.TopLeft,
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 1)]
    };

    private readonly LinearGradientBrush _saturation = new()
    {
        StartPoint = RelativePoint.TopLeft,
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = [new GradientStop(Colors.White, 0), new GradientStop(Colors.Red, 1)]
    };

    public static readonly StyledProperty<IBrush?> SpectrumProperty = AvaloniaProperty.Register<MarkupColorWheel, IBrush?>(nameof(Spectrum));

    public IBrush? Spectrum
    {
        get => GetValue(SpectrumProperty);
        set => SetValue(SpectrumProperty, value);
    }
    private readonly Pen _markerOutline = new(new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)), 4);
    private readonly Pen _markerStroke = new(Brushes.White, 2);
    private HsvColor _selection = Colors.Black.ToHsv();
    private bool _changingHue;

    public override void Render(DrawingContext context)
    {
        if (Field.Width <= 0)
        {
            return;
        }

        Color hue = HsvColor.FromHsv(_selection.H, 1, 1).ToRgb();
        double angle = _selection.H * Math.PI / 180;
        Point marker = new(Center.X + Math.Cos(angle) * Radius, Center.Y + Math.Sin(angle) * Radius);
        context.DrawEllipse(null, new Pen(Spectrum, Thickness), Center, Radius, Radius);
        DrawMarker(context, marker, hue);
        _saturation.GradientStops[1].Color = hue;
        context.DrawRectangle(_saturation, null, Field, 3, 3);
        context.DrawRectangle(_shade, null, Field, 3, 3);
        DrawMarker(context, new Point(Field.X + _selection.S * Field.Width, Field.Y + (1 - _selection.V) * Field.Height), _selection.ToRgb());
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SelectedColorProperty && Color.TryParse(SelectedColor, out Color color) && color != _selection.ToRgb())
        {
            HsvColor hsv = color.ToHsv();
            _selection = hsv.S == 0 ? HsvColor.FromHsv(_selection.H, 0, hsv.V) : hsv;
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Field.Width <= 0)
        {
            return;
        }

        Point position = e.GetPosition(this);
        _changingHue = Math.Abs(((Vector)(position - Center)).Length - Radius) <= Thickness / 2 + 3;
        if (!_changingHue && !Field.Contains(position))
        {
            return;
        }

        e.Pointer.Capture(this);
        SelectAt(position);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (e.Pointer.Captured == this)
        {
            SelectAt(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (e.Pointer.Captured == this && e.InitialPressMouseButton == MouseButton.Left)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void SelectAt(Point position)
    {
        if (_changingHue)
        {
            double angle = Math.Atan2(position.Y - Center.Y, position.X - Center.X) * 180 / Math.PI;
            _selection = HsvColor.FromHsv((angle + 360) % 360, _selection.S, _selection.V);
        }
        else
        {
            double saturation = Math.Clamp((position.X - Field.X) / Field.Width, 0, 1);
            double brightness = Math.Clamp((Field.Bottom - position.Y) / Field.Height, 0, 1);
            _selection = HsvColor.FromHsv(_selection.H, saturation, brightness);
        }

        Color color = _selection.ToRgb();
        SetCurrentValue(SelectedColorProperty, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
        InvalidateVisual();
    }

    private void DrawMarker(DrawingContext context, Point point, Color color)
    {
        context.DrawEllipse(new SolidColorBrush(color), _markerOutline, point, MarkerRadius, MarkerRadius);
        context.DrawEllipse(null, _markerStroke, point, MarkerRadius, MarkerRadius);
    }
}
