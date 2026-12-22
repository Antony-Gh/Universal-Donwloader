using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;
using System;

namespace UniversalDownloader.Avalonia;

/// <summary>
/// Dual Counter-Rotating Rings spinner control:
/// outer cyan arc rotating clockwise + inner indigo arc rotating counter-clockwise.
/// Animates strictly while attached and effectively visible so off-screen badges consume zero CPU.
/// </summary>
public sealed class DualRingSpinner : Grid
{
    public static readonly StyledProperty<IBrush> OuterBrushProperty =
        AvaloniaProperty.Register<DualRingSpinner, IBrush>(nameof(OuterBrush), Brush.Parse("#22D3EE"));

    public static readonly StyledProperty<IBrush> InnerBrushProperty =
        AvaloniaProperty.Register<DualRingSpinner, IBrush>(nameof(InnerBrush), Brush.Parse("#818CF8"));

    public static readonly StyledProperty<IBrush> TrackBrushProperty =
        AvaloniaProperty.Register<DualRingSpinner, IBrush>(nameof(TrackBrush), Brush.Parse("#2A38BDF8"));

    public IBrush OuterBrush
    {
        get => GetValue(OuterBrushProperty);
        set => SetValue(OuterBrushProperty, value);
    }

    public IBrush InnerBrush
    {
        get => GetValue(InnerBrushProperty);
        set => SetValue(InnerBrushProperty, value);
    }

    public IBrush TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    private readonly Ellipse _trackRing;
    private readonly Arc _outerArc;
    private readonly Arc _innerArc;
    private readonly Ellipse _coreDot;
    private readonly RotateTransform _outerRotate = new(0);
    private readonly RotateTransform _innerRotate = new(0);
    private readonly DispatcherTimer _timer;
    private bool _isAttached;
    private bool _metricsPending;

    public DualRingSpinner()
    {
        ClipToBounds = false;
        IsHitTestVisible = false;

        _trackRing = new Ellipse
        {
            Stretch = Stretch.Fill,
            Stroke = TrackBrush,
            StrokeThickness = 2.0,
        };

        _outerArc = new Arc
        {
            StartAngle = 0,
            SweepAngle = 245,
            Stretch = Stretch.None,
            Stroke = OuterBrush,
            StrokeThickness = 2.2,
            StrokeLineCap = PenLineCap.Round,
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = _outerRotate,
        };

        _innerArc = new Arc
        {
            StartAngle = 35,
            SweepAngle = 210,
            Stretch = Stretch.None,
            Stroke = InnerBrush,
            StrokeThickness = 2.0,
            StrokeLineCap = PenLineCap.Round,
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = _innerRotate,
        };

        _coreDot = new Ellipse
        {
            Width = 4,
            Height = 4,
            Fill = OuterBrush,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
            IsVisible = false,
            Opacity = 0.85,
        };

        Children.Add(_trackRing);
        Children.Add(_outerArc);
        Children.Add(_innerArc);
        Children.Add(_coreDot);

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnTick);

        PropertyChanged += (_, e) =>
        {
            if (e.Property == OuterBrushProperty)
            {
                _outerArc.Stroke = OuterBrush;
                _coreDot.Fill = OuterBrush;
            }
            else if (e.Property == InnerBrushProperty)
            {
                _innerArc.Stroke = InnerBrush;
            }
            else if (e.Property == TrackBrushProperty)
            {
                _trackRing.Stroke = TrackBrush;
            }
            else if (e.Property == WidthProperty || e.Property == HeightProperty)
            {
                UpdateGeometryMetrics();
            }
            else if (e.Property == BoundsProperty)
            {
                ScheduleGeometryMetricsUpdate();
            }
            else if (e.Property == IsVisibleProperty)
            {
                SyncAnimationState();
            }
        };

        EffectiveViewportChanged += (_, _) => SyncAnimationState();
        UpdateGeometryMetrics();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        UpdateGeometryMetrics();
        SyncAnimationState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void ScheduleGeometryMetricsUpdate()
    {
        if (_metricsPending) return;
        _metricsPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _metricsPending = false;
            UpdateGeometryMetrics();
        }, DispatcherPriority.Render);
    }

    private void UpdateGeometryMetrics()
    {
        double rawW = double.IsFinite(Width) ? Width : Bounds.Width;
        double rawH = double.IsFinite(Height) ? Height : Bounds.Height;
        double w = double.IsFinite(rawW) && rawW > 0 ? rawW : 16.0;
        double h = double.IsFinite(rawH) && rawH > 0 ? rawH : 16.0;
        double size = Math.Max(10.0, Math.Min(w, h));

        double outerStroke = Math.Clamp(size * 0.125, 1.8, 3.6);
        double innerStroke = Math.Clamp(size * 0.105, 1.5, 3.0);
        double inset = Math.Min(size * 0.35, Math.Max(2.0, Math.Round(size * 0.23)));

        _trackRing.StrokeThickness = Math.Max(1.2, outerStroke * 0.75);
        _outerArc.StrokeThickness = outerStroke;
        _innerArc.StrokeThickness = innerStroke;
        _innerArc.Margin = new Thickness(inset);

        bool showCore = size >= 24.0;
        _coreDot.IsVisible = showCore;
        if (showCore)
        {
            double dotSize = Math.Clamp(size * 0.16, 4.0, 7.0);
            _coreDot.Width = dotSize;
            _coreDot.Height = dotSize;
        }
    }

    private void SyncAnimationState()
    {
        bool shouldSpin = _isAttached && IsVisible && IsEffectivelyVisible;
        if (shouldSpin && !_timer.IsEnabled)
        {
            _timer.Start();
        }
        else if (!shouldSpin && _timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_isAttached || !IsVisible || !IsEffectivelyVisible)
        {
            _timer.Stop();
            return;
        }

        _outerRotate.Angle = (_outerRotate.Angle + 6.8) % 360.0;
        _innerRotate.Angle = (_innerRotate.Angle - 5.2 + 360.0) % 360.0;
    }
}
