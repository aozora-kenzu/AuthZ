using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AuthZ.App.Controls;

// Cincin countdown TOTP melingkar bergaya GitHub Dark dengan transisi warna semantik
public sealed class CountdownRingControl : Control
{
    private static readonly IBrush TrackBrush = new SolidColorBrush(Color.Parse("#21262d"));
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse("#3fb950"));
    private static readonly IBrush YellowBrush = new SolidColorBrush(Color.Parse("#e3b341"));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse("#f85149"));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<CountdownRingControl, double>(nameof(Progress), defaultValue: 1.0);

    public static readonly StyledProperty<int> RemainingSecondsProperty =
        AvaloniaProperty.Register<CountdownRingControl, int>(nameof(RemainingSeconds), defaultValue: 30);

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<CountdownRingControl, double>(nameof(StrokeThickness), defaultValue: 3.0);

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public int RemainingSeconds
    {
        get => GetValue(RemainingSecondsProperty);
        set => SetValue(RemainingSecondsProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    static CountdownRingControl()
    {
        AffectsRender<CountdownRingControl>(ProgressProperty, RemainingSecondsProperty, StrokeThicknessProperty);
        WidthProperty.OverrideDefaultValue<CountdownRingControl>(34);
        HeightProperty.OverrideDefaultValue<CountdownRingControl>(34);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 4)
        {
            return;
        }

        var thickness = Math.Clamp(StrokeThickness, 1.5, size / 4.0);
        var radius = (size - thickness) / 2.0;
        var center = new Point(Bounds.Width / 2.0, Bounds.Height / 2.0);

        // Track dasar
        context.DrawEllipse(null, new Pen(TrackBrush, thickness), center, radius, radius);

        var fraction = Math.Clamp(Progress, 0.0, 1.0);
        if (fraction <= 0.002)
        {
            return;
        }

        var activeBrush = RemainingSeconds <= 5
            ? RedBrush
            : (RemainingSeconds <= 10 ? YellowBrush : GreenBrush);

        var pen = new Pen(activeBrush, thickness, lineCap: PenLineCap.Round);

        if (fraction >= 0.999)
        {
            context.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        var startAngleRad = -Math.PI / 2.0;
        var sweepRad = fraction * 2.0 * Math.PI;
        var endAngleRad = startAngleRad + sweepRad;

        var startPoint = new Point(
            center.X + (radius * Math.Cos(startAngleRad)),
            center.Y + (radius * Math.Sin(startAngleRad)));
        var endPoint = new Point(
            center.X + (radius * Math.Cos(endAngleRad)),
            center.Y + (radius * Math.Sin(endAngleRad)));

        var geo = new StreamGeometry();
        using (var gCtx = geo.Open())
        {
            gCtx.BeginFigure(startPoint, isFilled: false);
            gCtx.ArcTo(
                endPoint,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: fraction > 0.5,
                sweepDirection: SweepDirection.Clockwise);
        }

        context.DrawGeometry(null, pen, geo);
    }
}
