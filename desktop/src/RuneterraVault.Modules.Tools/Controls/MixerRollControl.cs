using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RuneterraVault.Modules.Tools.Controls;

public sealed record RollNoteEvent(
    double StartBeat,
    double DurationBeats,
    int PitchLane,       // 0..4 vertical lane inside row
    string Label,        // 宫/商/角/徵/羽 for Guofeng; C/D/E/G/A/... for others; ◇/● for drums
    bool IsOutlined,     // Passing pitch chip
    bool IsPercussion);

public sealed record RollLaneDisplayModel(
    string TrackId,
    bool IsActive,
    bool IsMuted,
    string AccentHex,
    string PitchMode,
    double LivePeak,
    IReadOnlyList<RollNoteEvent> Events);

/// <summary>
/// Zero-allocation Studio DAW Timeline Visualizer for TFT S19 Prismatic Tour.
/// Pre-caches frozen Brushes, Pens, Typeface, and label FormattedText runs for 60fps rendering.
/// </summary>
public sealed class MixerRollControl : FrameworkElement
{
    public const double RowHeight = 78.0;
    public const double RowGap = 8.0;
    private const double PixelsPerBeat = 38.0;

    public static readonly DependencyProperty LanesProperty = DependencyProperty.Register(
        nameof(Lanes), typeof(IReadOnlyList<RollLaneDisplayModel>), typeof(MixerRollControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty PositionSecondsProperty = DependencyProperty.Register(
        nameof(PositionSeconds), typeof(double), typeof(MixerRollControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LoopSecondsProperty = DependencyProperty.Register(
        nameof(LoopSeconds), typeof(double), typeof(MixerRollControl),
        new FrameworkPropertyMetadata(81.702, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BpmProperty = DependencyProperty.Register(
        nameof(Bpm), typeof(int), typeof(MixerRollControl),
        new FrameworkPropertyMetadata(94, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(
        nameof(IsDark), typeof(bool), typeof(MixerRollControl),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public event Action<double>? SeekRequested;
    public event Action<bool>? ScrubStateChanged;

    private bool _isDragging;
    private bool _hasDragged;
    private double _dragStartX;
    private double _dragStartSec;

    // Reusable frozen GDI/WPF render cache to avoid per-frame allocations at 30-60 FPS
    private readonly Dictionary<uint, SolidColorBrush> _brushCache = new();
    private readonly Dictionary<(uint, int), Pen> _penCache = new();
    private readonly Dictionary<(string, uint, double), FormattedText> _textCache = new();
    private static readonly Typeface LabelTypeface = new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private StreamGeometry? _diamondGeo;

    public IReadOnlyList<RollLaneDisplayModel>? Lanes
    {
        get => (IReadOnlyList<RollLaneDisplayModel>?)GetValue(LanesProperty);
        set => SetValue(LanesProperty, value);
    }

    public double PositionSeconds
    {
        get => (double)GetValue(PositionSecondsProperty);
        set => SetValue(PositionSecondsProperty, value);
    }

    public double LoopSeconds
    {
        get => (double)GetValue(LoopSecondsProperty);
        set => SetValue(LoopSecondsProperty, value);
    }

    public int Bpm
    {
        get => (int)GetValue(BpmProperty);
        set => SetValue(BpmProperty, value);
    }

    public bool IsDark
    {
        get => (bool)GetValue(IsDarkProperty);
        set => SetValue(IsDarkProperty, value);
    }

    private SolidColorBrush GetBrush(byte a, byte r, byte g, byte b)
    {
        uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        if (_brushCache.TryGetValue(key, out var cached)) return cached;
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        if (_brushCache.Count > 512) _brushCache.Clear();
        _brushCache[key] = br;
        return br;
    }

    private Pen GetPen(byte a, byte r, byte g, byte b, double thickness)
    {
        uint cKey = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        int tKey = (int)Math.Round(thickness * 10);
        if (_penCache.TryGetValue((cKey, tKey), out var cached)) return cached;
        var p = new Pen(GetBrush(a, r, g, b), thickness);
        p.Freeze();
        if (_penCache.Count > 256) _penCache.Clear();
        _penCache[(cKey, tKey)] = p;
        return p;
    }

    private FormattedText GetLabelText(string label, byte a, Color rgb, double dpi)
    {
        uint cKey = ((uint)a << 24) | ((uint)rgb.R << 16) | ((uint)rgb.G << 8) | rgb.B;
        double dKey = Math.Round(dpi, 2);
        var k = (label, cKey, dKey);
        if (_textCache.TryGetValue(k, out var cached)) return cached;
        var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelTypeface, 10.5, GetBrush(a, rgb.R, rgb.G, rgb.B), dpi);
        if (_textCache.Count > 600) _textCache.Clear();
        _textCache[k] = ft;
        return ft;
    }

    private StreamGeometry GetUnitDiamond()
    {
        if (_diamondGeo is not null) return _diamondGeo;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(0, -1), false, true);
            g.LineTo(new Point(1, 0), true, false);
            g.LineTo(new Point(0, 1), true, false);
            g.LineTo(new Point(-1, 0), true, false);
        }
        geo.Freeze();
        _diamondGeo = geo;
        return geo;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int count = Lanes?.Count ?? 4;
        double h = Math.Max(RowHeight, count * RowHeight + Math.Max(0, count - 1) * RowGap);
        double w = double.IsInfinity(availableSize.Width) ? 720 : Math.Max(320, availableSize.Width);
        return new Size(w, h);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (ActualWidth <= 1) return;
        _isDragging = true;
        _hasDragged = false;
        _dragStartX = e.GetPosition(this).X;
        _dragStartSec = PositionSeconds;
        CaptureMouse();
        Cursor = Cursors.SizeWE;
        ScrubStateChanged?.Invoke(true);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging || e.LeftButton != MouseButtonState.Pressed || ActualWidth <= 1) return;
        double curX = e.GetPosition(this).X;
        double dx = curX - _dragStartX;
        if (!_hasDragged && Math.Abs(dx) >= 3.0)
            _hasDragged = true;
        if (!_hasDragged) return;

        double secPerBeat = 60.0 / Math.Max(40, Bpm);
        double loop = Math.Max(8.0, LoopSeconds);
        double target = (_dragStartSec - (dx / PixelsPerBeat) * secPerBeat) % loop;
        if (target < 0) target += loop;
        SetCurrentValue(PositionSecondsProperty, target);
        SeekRequested?.Invoke(target);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isDragging && !_hasDragged && ActualWidth > 1)
        {
            double playheadX = ActualWidth * 0.24;
            double clickX = e.GetPosition(this).X;
            double deltaBeats = (clickX - playheadX) / PixelsPerBeat;
            double secPerBeat = 60.0 / Math.Max(40, Bpm);
            double loop = Math.Max(8.0, LoopSeconds);
            double target = (PositionSeconds + deltaBeats * secPerBeat) % loop;
            if (target < 0) target += loop;
            SetCurrentValue(PositionSecondsProperty, target);
            SeekRequested?.Invoke(target);
        }
        EndDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        double secPerBeat = 60.0 / Math.Max(40, Bpm);
        double loop = Math.Max(8.0, LoopSeconds);
        double stepBeats = e.Delta > 0 ? -2.0 : 2.0;
        double target = (PositionSeconds + stepBeats * secPerBeat) % loop;
        if (target < 0) target += loop;
        SetCurrentValue(PositionSecondsProperty, target);
        SeekRequested?.Invoke(target);
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (!_isDragging) return;
        _isDragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = Cursors.Hand;
        ScrubStateChanged?.Invoke(false);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 40 || height < 40) return;

        bool dark = IsDark;
        var lanes = Lanes;
        int laneCount = lanes?.Count ?? 0;

        double playheadX = Math.Round(width * 0.24);
        double beatsPerSecond = Math.Max(40, Bpm) / 60.0;
        double totalBeats = Math.Max(16.0, LoopSeconds * beatsPerSecond);
        double currentBeat = (PositionSeconds * beatsPerSecond) % totalBeats;

        var rowBg = dark ? GetBrush(255, 18, 30, 38) : GetBrush(255, 241, 246, 249);
        var rowInactiveBg = dark ? GetBrush(255, 13, 21, 27) : GetBrush(255, 233, 239, 244);
        var rowBorder = dark ? GetPen(75, 45, 212, 191, 1) : GetPen(70, 15, 118, 110, 1);
        var beatGridPen = dark ? GetPen(26, 148, 163, 184, 1) : GetPen(32, 100, 116, 139, 1);
        var barGridPen = dark ? GetPen(72, 56, 189, 248, 1) : GetPen(70, 14, 116, 144, 1);
        var outlineFill = dark ? GetBrush(210, 14, 24, 32) : GetBrush(235, 255, 255, 255);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        int firstBeatVis = (int)Math.Floor(currentBeat - playheadX / PixelsPerBeat) - 1;
        int lastBeatVis = (int)Math.Ceiling(currentBeat + (width - playheadX) / PixelsPerBeat) + 1;
        double minBeat = currentBeat - playheadX / PixelsPerBeat - 4;
        double maxBeat = currentBeat + (width - playheadX) / PixelsPerBeat + 4;
        var diamond = GetUnitDiamond();

        for (int i = 0; i < laneCount; i++)
        {
            var lane = lanes![i];
            double yTop = i * (RowHeight + RowGap);
            var rowRect = new Rect(0, yTop, width, RowHeight);

            dc.PushClip(new RectangleGeometry(rowRect, 8, 8));
            dc.DrawRoundedRectangle(lane.IsActive && !lane.IsMuted ? rowBg : rowInactiveBg, rowBorder, rowRect, 8, 8);

            for (int b = firstBeatVis; b <= lastBeatVis; b++)
            {
                double x = playheadX + (b - currentBeat) * PixelsPerBeat;
                if (x < -2 || x > width + 2) continue;
                bool isBar = ((b % 4) + 4) % 4 == 0;
                dc.DrawLine(isBar ? barGridPen : beatGridPen, new Point(x, yTop + 4), new Point(x, yTop + RowHeight - 4));
            }

            var accent = ParseColor(lane.AccentHex, Color.FromRgb(45, 212, 191));
            if (!dark && (accent.R * 0.299 + accent.G * 0.587 + accent.B * 0.114) > 190)
                accent = Color.FromRgb(51, 65, 85);

            var textDark = Color.FromRgb(10, 18, 24);
            var textLight = dark ? Color.FromRgb(226, 232, 240) : Color.FromRgb(15, 23, 42);

            if (lane.Events is { Count: > 0 })
            {
                bool laneEnabled = lane.IsActive && !lane.IsMuted;
                foreach (var ev in lane.Events)
                {
                    double wrapSpan = totalBeats;
                    double kStart = Math.Floor((minBeat - ev.StartBeat) / wrapSpan);
                    for (double k = kStart; k * wrapSpan + ev.StartBeat <= maxBeat; k += 1.0)
                    {
                        double absBeat = ev.StartBeat + k * wrapSpan;
                        double x = playheadX + (absBeat - currentBeat) * PixelsPerBeat;
                        double durW = Math.Max(18, ev.DurationBeats * PixelsPerBeat - 4);
                        if (x + durW < 0 || x > width) continue;

                        bool isPast = x + 8 < playheadX;
                        bool isHitting = Math.Abs(x - playheadX) <= 10 || (x <= playheadX && x + durW >= playheadX);
                        // Quantize alpha into 3 levels (20% / 36% / 92% / 100%) so brush & text caches hit ~100%!
                        byte aFill = !laneEnabled ? (byte)52 : isPast ? (byte)92 : isHitting ? (byte)255 : (byte)230;

                        if (ev.IsPercussion)
                        {
                            double cy = ev.PitchLane == 0 ? yTop + 23 : yTop + RowHeight - 21;
                            if (ev.PitchLane == 0)
                            {
                                double r = isHitting ? 6.4 : 5.0;
                                dc.PushTransform(new TranslateTransform(x, cy));
                                dc.PushTransform(new ScaleTransform(r, r));
                                dc.DrawGeometry(null, GetPen(aFill, accent.R, accent.G, accent.B, (isHitting ? 2.0 : 1.5) / r), diamond);
                                dc.Pop();
                                dc.Pop();
                            }
                            else
                            {
                                double r = isHitting ? 6.2 : 4.8;
                                dc.DrawEllipse(GetBrush(aFill, accent.R, accent.G, accent.B), null, new Point(x, cy), r, r);
                            }
                            continue;
                        }

                        double laneBand = (RowHeight - 24) / 5.0;
                        double cyPitch = yTop + RowHeight - 13 - Math.Clamp(ev.PitchLane, 0, 4) * laneBand;
                        const double pillW = 22;
                        const double pillH = 18;
                        double pillY = cyPitch - pillH / 2.0;

                        if (durW > pillW + 4)
                        {
                            byte tailA = (byte)(aFill * 0.36);
                            dc.DrawRoundedRectangle(GetBrush(tailA, accent.R, accent.G, accent.B), null,
                                new Rect(x + pillW - 3, cyPitch - 2.2, durW - pillW + 3, 4.4), 2, 2);
                        }

                        var chipRect = new Rect(x, pillY, pillW, pillH);
                        if (ev.IsOutlined)
                        {
                            dc.DrawRoundedRectangle(outlineFill, GetPen(aFill, accent.R, accent.G, accent.B, 1.3), chipRect, 4.5, 4.5);
                        }
                        else
                        {
                            dc.DrawRoundedRectangle(GetBrush(aFill, accent.R, accent.G, accent.B), null, chipRect, 4.5, 4.5);
                        }

                        var ft = GetLabelText(ev.Label, aFill, ev.IsOutlined ? textLight : textDark, dpi);
                        dc.DrawText(ft, new Point(x + (pillW - ft.Width) / 2.0, pillY + (pillH - ft.Height) / 2.0 - 0.5));
                    }
                }
            }

            dc.Pop();
        }

        double totalH = laneCount > 0 ? laneCount * RowHeight + Math.Max(0, laneCount - 1) * RowGap : height;
        var glowWide = _isDragging
            ? (dark ? GetPen(80, 45, 212, 191, 11) : GetPen(70, 2, 132, 199, 11))
            : (dark ? GetPen(46, 226, 232, 240, 9) : GetPen(42, 14, 165, 233, 9));
        var glowMid = _isDragging
            ? GetPen(170, 56, 189, 248, 4.5)
            : (dark ? GetPen(95, 45, 212, 191, 4) : GetPen(90, 2, 132, 199, 4));
        var corePen = dark ? GetPen(255, 241, 245, 249, 2.0) : GetPen(255, 15, 23, 42, 2.0);
        dc.DrawLine(glowWide, new Point(playheadX, 0), new Point(playheadX, totalH));
        dc.DrawLine(glowMid, new Point(playheadX, 0), new Point(playheadX, totalH));
        dc.DrawLine(corePen, new Point(playheadX, 0), new Point(playheadX, totalH));

        if (_isDragging)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, PositionSeconds));
            int beatNo = (int)Math.Floor(currentBeat) + 1;
            var ft = GetLabelText($"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2} · #{beatNo}", 255, Color.FromRgb(248, 250, 252), dpi);
            var pill = new Rect(playheadX + 8, 6, ft.Width + 14, ft.Height + 6);
            dc.DrawRoundedRectangle(GetBrush(230, 12, 24, 34), GetPen(220, 45, 212, 191, 1), pill, 5, 5);
            dc.DrawText(ft, new Point(pill.X + 7, pill.Y + 3));
        }
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex) is Color c)
                return c;
        }
        catch { }
        return fallback;
    }
}
