using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace UniversalDownloader.Avalonia;

/// <summary>
/// Interactive dual-handle clip range slider with a live player playhead scrubber.
/// Lets users visually drag Start / End handles and scrub playback across the video timeline.
/// </summary>
public sealed class ClipRangeSlider : Control
{
    private enum DragTarget
    {
        None,
        Start,
        End,
        Playhead
    }

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<ClipRangeSlider, double>(nameof(Minimum), 0.0);

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<ClipRangeSlider, double>(nameof(Maximum), 100.0);

    public static readonly StyledProperty<double> StartValueProperty =
        AvaloniaProperty.Register<ClipRangeSlider, double>(nameof(StartValue), 0.0);

    public static readonly StyledProperty<double> EndValueProperty =
        AvaloniaProperty.Register<ClipRangeSlider, double>(nameof(EndValue), 100.0);

    public static readonly StyledProperty<double?> PlaybackPositionProperty =
        AvaloniaProperty.Register<ClipRangeSlider, double?>(nameof(PlaybackPosition), null);

    private const double HorizontalPad = 12.0;
    private const double ThumbRadius = 7.0;
    private const double TrackHeight = 7.0;

    private static readonly IBrush UnselectedTrackBrush = new SolidColorBrush(Color.Parse("#27272A"));
    private static readonly IBrush SelectedTrackBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#6366F1"), 0),
            new GradientStop(Color.Parse("#38BDF8"), 1),
        }
    };
    private static readonly IBrush StartThumbFill = new SolidColorBrush(Color.Parse("#6366F1"));
    private static readonly IBrush EndThumbFill = new SolidColorBrush(Color.Parse("#38BDF8"));
    private static readonly IBrush PlayheadBrush = new SolidColorBrush(Color.Parse("#FACC15"));
    private static readonly IPen ThumbStrokePen = new Pen(new SolidColorBrush(Color.Parse("#F8FAFC")), 2.0);
    private static readonly IPen TickPen = new Pen(new SolidColorBrush(Color.Parse("#3F3F46")), 1.0);

    private DragTarget _activeDrag = DragTarget.None;

    static ClipRangeSlider()
    {
        AffectsRender<ClipRangeSlider>(
            MinimumProperty,
            MaximumProperty,
            StartValueProperty,
            EndValueProperty,
            PlaybackPositionProperty);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double StartValue
    {
        get => GetValue(StartValueProperty);
        set => SetValue(StartValueProperty, value);
    }

    public double EndValue
    {
        get => GetValue(EndValueProperty);
        set => SetValue(EndValueProperty, value);
    }

    public double? PlaybackPosition
    {
        get => GetValue(PlaybackPositionProperty);
        set => SetValue(PlaybackPositionProperty, value);
    }

    public event EventHandler? RangeChanged;
    public event EventHandler<double>? ScrubRequested;
    public event EventHandler<double>? ActivePositionScrubbed;

    public ClipRangeSlider()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = false;
    }

    public void SetBoundsAndRange(double maximumSeconds, double startSeconds, double endSeconds)
    {
        double safeMax = double.IsFinite(maximumSeconds) ? Math.Max(1.0, maximumSeconds) : 100.0;
        double rawStart = double.IsFinite(startSeconds) ? startSeconds : 0.0;
        double rawEnd = double.IsFinite(endSeconds) ? endSeconds : safeMax;
        double safeStart = Math.Clamp(rawStart, 0.0, safeMax);
        double safeEnd = Math.Clamp(rawEnd, safeStart, safeMax);
        Minimum = 0.0;
        Maximum = safeMax;
        StartValue = safeStart;
        EndValue = safeEnd;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsFinite(availableSize.Width) ? Math.Max(0.0, availableSize.Width) : 320.0;
        return new Size(w, 38);
    }

    private double ValueToX(double value)
    {
        double usable = Math.Max(1.0, Bounds.Width - HorizontalPad * 2);
        double span = Math.Max(0.001, Maximum - Minimum);
        double ratio = Math.Clamp((value - Minimum) / span, 0.0, 1.0);
        return HorizontalPad + ratio * usable;
    }

    private double XToValue(double x)
    {
        double usable = Math.Max(1.0, Bounds.Width - HorizontalPad * 2);
        double ratio = Math.Clamp((x - HorizontalPad) / usable, 0.0, 1.0);
        return Minimum + ratio * Math.Max(0.001, Maximum - Minimum);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double w = Bounds.Width;
        double h = Bounds.Height;
        if (!double.IsFinite(w) || !double.IsFinite(h) || w <= HorizontalPad * 2 || h <= 0) return;

        double cy = h * 0.5;
        double trackLeft = HorizontalPad;
        double trackWidth = w - HorizontalPad * 2;
        double trackTop = cy - TrackHeight * 0.5;

        // Subtle timeline quartile ticks
        for (int i = 0; i <= 4; i++)
        {
            double tx = trackLeft + trackWidth * (i / 4.0);
            context.DrawLine(TickPen, new Point(tx, cy - 11), new Point(tx, cy + 11));
        }

        // Full base track
        context.DrawRectangle(
            UnselectedTrackBrush,
            null,
            new RoundedRect(new Rect(trackLeft, trackTop, trackWidth, TrackHeight), TrackHeight * 0.5));

        double startX = ValueToX(StartValue);
        double endX = Math.Max(startX, ValueToX(EndValue));

        // Active selected clip highlight
        context.DrawRectangle(
            SelectedTrackBrush,
            null,
            new RoundedRect(new Rect(startX, trackTop, Math.Max(2.0, endX - startX), TrackHeight), TrackHeight * 0.5));

        // Playhead indicator needle
        if (PlaybackPosition is double playPos)
        {
            double playX = ValueToX(playPos);
            context.DrawLine(
                new Pen(PlayheadBrush, 2.5),
                new Point(playX, cy - 14),
                new Point(playX, cy + 14));
            context.DrawEllipse(PlayheadBrush, null, new Point(playX, cy - 14), 3.5, 3.5);
        }

        // Start handle thumb
        DrawThumb(context, startX, cy, StartThumbFill, isStart: true);

        // End handle thumb
        DrawThumb(context, endX, cy, EndThumbFill, isStart: false);
    }

    private static void DrawThumb(DrawingContext context, double x, double cy, IBrush fill, bool isStart)
    {
        double rectW = 14;
        double rectH = 22;
        var rect = new RoundedRect(new Rect(x - rectW * 0.5, cy - rectH * 0.5, rectW, rectH), 5.0);
        context.DrawRectangle(fill, ThumbStrokePen, rect);

        // Subtle bracket cue inside thumb
        var cuePen = new Pen(Brushes.White, 1.5);
        double dx = isStart ? -1.5 : 1.5;
        context.DrawLine(cuePen, new Point(x + dx, cy - 5), new Point(x + dx, cy + 5));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        var pos = e.GetPosition(this);
        double startX = ValueToX(StartValue);
        double endX = ValueToX(EndValue);

        double distStart = Math.Abs(pos.X - startX);
        double distEnd = Math.Abs(pos.X - endX);

        const double hitTolerance = 14.0;
        if (distStart <= hitTolerance && distEnd <= hitTolerance)
        {
            _activeDrag = pos.X <= (startX + endX) * 0.5 ? DragTarget.Start : DragTarget.End;
        }
        else if (distStart <= hitTolerance)
        {
            _activeDrag = DragTarget.Start;
        }
        else if (distEnd <= hitTolerance)
        {
            _activeDrag = DragTarget.End;
        }
        else if (pos.X > startX + hitTolerance * 0.5 && pos.X < endX - hitTolerance * 0.5)
        {
            _activeDrag = DragTarget.Playhead;
            double seekVal = XToValue(pos.X);
            PlaybackPosition = seekVal;
            ScrubRequested?.Invoke(this, seekVal);
        }
        else
        {
            // Click outside active range jumps nearest boundary handle
            _activeDrag = distStart <= distEnd ? DragTarget.Start : DragTarget.End;
            UpdateDragValue(pos.X);
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_activeDrag == DragTarget.None) return;
        UpdateDragValue(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_activeDrag != DragTarget.None)
        {
            _activeDrag = DragTarget.None;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void UpdateDragValue(double pointerX)
    {
        double raw = XToValue(pointerX);
        double totalSpan = Math.Max(1.0, Maximum - Minimum);
        double minGap = Math.Min(totalSpan * 0.5, totalSpan >= 10.0 ? 1.0 : 0.25);

        switch (_activeDrag)
        {
            case DragTarget.Start:
            {
                double clamped = Math.Clamp(raw, Minimum, Math.Max(Minimum, EndValue - minGap));
                if (Math.Abs(StartValue - clamped) > 0.01)
                {
                    StartValue = clamped;
                    PlaybackPosition = clamped;
                    RangeChanged?.Invoke(this, EventArgs.Empty);
                    ActivePositionScrubbed?.Invoke(this, clamped);
                }
                break;
            }
            case DragTarget.End:
            {
                double clamped = Math.Clamp(raw, Math.Min(Maximum, StartValue + minGap), Maximum);
                if (Math.Abs(EndValue - clamped) > 0.01)
                {
                    EndValue = clamped;
                    PlaybackPosition = clamped;
                    RangeChanged?.Invoke(this, EventArgs.Empty);
                    ActivePositionScrubbed?.Invoke(this, clamped);
                }
                break;
            }
            case DragTarget.Playhead:
            {
                double clamped = Math.Clamp(raw, Minimum, Maximum);
                PlaybackPosition = clamped;
                ScrubRequested?.Invoke(this, clamped);
                break;
            }
        }
    }
}
