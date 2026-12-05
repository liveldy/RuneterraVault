using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RuneterraVault.Modules.Tools.Controls;

public sealed record RollNoteEvent(
    double StartBeat,
    double DurationBeats,
    int PitchLane,       // 0..4 vertical lane inside row
    string Label,        // 宫 | 商 | 角 | 徵 | 羽 | D# | F | ◇ | ●
    bool IsOutlined,     // Non-pentatonic / passing pitch chip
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
/// Studio DAW Pentatonic &amp; Percussion Timeline Visualizer for TFT S19 Prismatic Tour.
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
        double playheadX = ActualWidth * 0.24;
        double clickX = e.GetPosition(this).X;
        double deltaBeats = (clickX - playheadX) / PixelsPerBeat;
        double secPerBeat = 60.0 / Math.Max(40, Bpm);
        double loop = Math.Max(8.0, LoopSeconds);
        double target = (PositionSeconds + deltaBeats * secPerBeat) % loop;
        if (target < 0) target += loop;
        SeekRequested?.Invoke(target);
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

        // Playhead fixed cleanly at 24% width so upcoming phrases scroll from right to left past the laser line
        double playheadX = Math.Round(width * 0.24);
        double beatsPerSecond = Math.Max(40, Bpm) / 60.0;
        double totalBeats = Math.Max(16.0, LoopSeconds * beatsPerSecond);
        double currentBeat = (PositionSeconds * beatsPerSecond) % totalBeats;

        var rowBg = new SolidColorBrush(dark ? Color.FromRgb(18, 30, 38) : Color.FromRgb(241, 246, 249));
        var rowInactiveBg = new SolidColorBrush(dark ? Color.FromRgb(13, 21, 27) : Color.FromRgb(233, 239, 244));
        var rowBorder = new Pen(new SolidColorBrush(dark ? Color.FromArgb(75, 45, 212, 191) : Color.FromArgb(70, 15, 118, 110)), 1);
        var beatGridPen = new Pen(new SolidColorBrush(dark ? Color.FromArgb(26, 148, 163, 184) : Color.FromArgb(32, 100, 116, 139)), 1);
        var barGridPen = new Pen(new SolidColorBrush(dark ? Color.FromArgb(72, 56, 189, 248) : Color.FromArgb(70, 14, 116, 144)), 1);
        var typeface = new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (int i = 0; i < laneCount; i++)
        {
            var lane = lanes![i];
            double yTop = i * (RowHeight + RowGap);
            var rowRect = new Rect(0, yTop, width, RowHeight);

            dc.PushClip(new RectangleGeometry(rowRect, 8, 8));
            dc.DrawRoundedRectangle(lane.IsActive && !lane.IsMuted ? rowBg : rowInactiveBg, rowBorder, rowRect, 8, 8);

            // Vertical bar / beat lines scrolling continuously with beat clock
            int firstBeatVis = (int)Math.Floor(currentBeat - playheadX / PixelsPerBeat) - 1;
            int lastBeatVis = (int)Math.Ceiling(currentBeat + (width - playheadX) / PixelsPerBeat) + 1;
            for (int b = firstBeatVis; b <= lastBeatVis; b++)
            {
                double x = playheadX + (b - currentBeat) * PixelsPerBeat;
                if (x < -2 || x > width + 2) continue;
                bool isBar = ((b % 4) + 4) % 4 == 0;
                dc.DrawLine(isBar ? barGridPen : beatGridPen, new Point(x, yTop + 4), new Point(x, yTop + RowHeight - 4));
            }

            var accent = ParseColor(lane.AccentHex, Color.FromRgb(45, 212, 191));
            if (!dark && (accent.R * 0.299 + accent.G * 0.587 + accent.B * 0.114) > 190)
                accent = Color.FromRgb(51, 65, 85); // Crisp slate on light canvas so percussion dots pop
            var textDark = Color.FromRgb(10, 18, 24);
            var textLight = dark ? Color.FromRgb(226, 232, 240) : Color.FromRgb(15, 23, 42);

            if (lane.Events is { Count: > 0 })
            {
                // Tile pattern smoothly across two loop boundaries so loop seam never pops
                double minBeat = currentBeat - playheadX / PixelsPerBeat - 4;
                double maxBeat = currentBeat + (width - playheadX) / PixelsPerBeat + 4;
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
                        double alphaFactor = !lane.IsActive || lane.IsMuted
                            ? 0.20
                            : isPast ? 0.34 : (isHitting ? 1.0 : 0.88);
                        byte aFill = (byte)(255 * alphaFactor);

                        if (ev.IsPercussion)
                        {
                            double cy = ev.PitchLane == 0 ? yTop + 23 : yTop + RowHeight - 21;
                            var cColor = Color.FromArgb(aFill, accent.R, accent.G, accent.B);
                            if (ev.PitchLane == 0)
                            {
                                // Hi-hat hollow diamond ◇
                                double r = isHitting ? 6.5 : 5.2;
                                var geo = new StreamGeometry();
                                using (var g = geo.Open())
                                {
                                    g.BeginFigure(new Point(x, cy - r), false, true);
                                    g.LineTo(new Point(x + r, cy), true, false);
                                    g.LineTo(new Point(x, cy + r), true, false);
                                    g.LineTo(new Point(x - r, cy), true, false);
                                }
                                geo.Freeze();
                                dc.DrawGeometry(null, new Pen(new SolidColorBrush(cColor), isHitting ? 2.0 : 1.5), geo);
                            }
                            else
                            {
                                // Kick / tom pulse dot ●
                                double r = isHitting ? 6.2 : 4.8;
                                dc.DrawEllipse(new SolidColorBrush(cColor), null, new Point(x, cy), r, r);
                            }
                            continue;
                        }

                        // Pentatonic melodic note chip + sustain tail bar
                        double laneBand = (RowHeight - 24) / 5.0;
                        double cyPitch = yTop + RowHeight - 13 - Math.Clamp(ev.PitchLane, 0, 4) * laneBand;
                        double pillW = 22;
                        double pillH = 18;
                        double pillY = cyPitch - pillH / 2.0;

                        if (durW > pillW + 4)
                        {
                            byte tailA = (byte)(alphaFactor * (dark ? 95 : 85));
                            var tailBrush = new SolidColorBrush(Color.FromArgb(tailA, accent.R, accent.G, accent.B));
                            dc.DrawRoundedRectangle(tailBrush, null, new Rect(x + pillW - 3, cyPitch - 2.2, durW - pillW + 3, 4.4), 2, 2);
                        }

                        var chipRect = new Rect(x, pillY, pillW, pillH);
                        if (ev.IsOutlined)
                        {
                            var outlineFill = new SolidColorBrush(dark ? Color.FromArgb(200, 14, 24, 32) : Color.FromArgb(230, 255, 255, 255));
                            var outlinePen = new Pen(new SolidColorBrush(Color.FromArgb(aFill, accent.R, accent.G, accent.B)), 1.3);
                            dc.DrawRoundedRectangle(outlineFill, outlinePen, chipRect, 4.5, 4.5);
                        }
                        else
                        {
                            var chipBrush = new SolidColorBrush(Color.FromArgb(aFill, accent.R, accent.G, accent.B));
                            dc.DrawRoundedRectangle(chipBrush, null, chipRect, 4.5, 4.5);
                        }

                        var labelBrush = new SolidColorBrush(ev.IsOutlined
                            ? Color.FromArgb(aFill, textLight.R, textLight.G, textLight.B)
                            : Color.FromArgb(aFill, textDark.R, textDark.G, textDark.B));
                        var ft = new FormattedText(ev.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10.5, labelBrush, dpi);
                        dc.DrawText(ft, new Point(x + (pillW - ft.Width) / 2.0, pillY + (pillH - ft.Height) / 2.0 - 0.5));
                    }
                }
            }

            // Subtle audio meter pulse along left bar edge when stem is active
            if (lane.IsActive && !lane.IsMuted && lane.LivePeak > 0.02)
            {
                byte pAlpha = (byte)Math.Clamp(lane.LivePeak * 200, 40, 210);
                var meterBrush = new SolidColorBrush(Color.FromArgb(pAlpha, accent.R, accent.G, accent.B));
                dc.DrawRoundedRectangle(meterBrush, null, new Rect(2, yTop + 6, 3.5, RowHeight - 12), 2, 2);
            }

            dc.Pop();
        }

        // Crisp continuous vertical glowing laser playhead across all rows
        double totalH = laneCount > 0 ? laneCount * RowHeight + Math.Max(0, laneCount - 1) * RowGap : height;
        var glowPenWide = new Pen(new SolidColorBrush(dark ? Color.FromArgb(46, 226, 232, 240) : Color.FromArgb(42, 14, 165, 233)), 9);
        var glowPenMid = new Pen(new SolidColorBrush(dark ? Color.FromArgb(95, 45, 212, 191) : Color.FromArgb(90, 2, 132, 199)), 4);
        var corePen = new Pen(new SolidColorBrush(dark ? Color.FromRgb(241, 245, 249) : Color.FromRgb(15, 23, 42)), 2.0);
        dc.DrawLine(glowPenWide, new Point(playheadX, 0), new Point(playheadX, totalH));
        dc.DrawLine(glowPenMid, new Point(playheadX, 0), new Point(playheadX, totalH));
        dc.DrawLine(corePen, new Point(playheadX, 0), new Point(playheadX, totalH));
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
