using System.Windows;
using System.Windows.Media;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Meta.ViewModels;

public sealed record MetaChartDotVm(double Left, double Top, string Label, string ValueText, string Tooltip);

public sealed class MetaChartVm
{
    public string Title { get; init; } = "";
    public double Width { get; init; } = 480;
    public double Height { get; init; } = 165;
    public Geometry? CurveGeometry { get; init; }
    public Geometry? AreaGeometry { get; init; }
    public List<MetaChartDotVm> Dots { get; init; } = new();
    public bool HasData => Dots.Count > 0;
}

/// <summary>
/// Builds smooth WPF coordinate geometries for Patch Win-Rate Trends and Game-Length Win-Rate Curves.
/// </summary>
public static class MetaChartBuilder
{
    public static MetaChartVm BuildGameLengthChart(IReadOnlyList<MetaGameLengthPoint>? points)
    {
        var data = (points ?? []).Select(p => (p.BucketLabel, p.WinRate, $"时长 {p.BucketLabel}: 胜率 {p.WinRate:F1}% · 位居第 {p.Rank} 名")).ToList();
        return BuildLineChart("对局时长胜率分布", data);
    }

    public static MetaChartVm BuildPatchTrendChart(IReadOnlyList<MetaTrendPoint>? points)
    {
        var data = (points ?? []).Select(p => (p.Version, p.WinRate, $"版本 {p.Version}: 胜率 {p.WinRate:F1}% · 登场 {p.PickRate:F1}% · 禁用 {p.BanRate:F1}%")).ToList();
        return BuildLineChart("近版本胜率趋势", data);
    }

    private static MetaChartVm BuildLineChart(string title, List<(string Label, double Value, string Tooltip)> pts)
    {
        if (pts.Count == 0)
            return new MetaChartVm { Title = title };

        const double width = 460;
        const double height = 160;
        const double padLeft = 28;
        const double padRight = 24;
        const double padTop = 22;
        const double padBottom = 34;

        double minVal = Math.Floor(pts.Min(p => p.Value) - 1.5);
        double maxVal = Math.Ceiling(pts.Max(p => p.Value) + 1.5);
        if (maxVal - minVal < 4.0)
        {
            minVal -= 2.0;
            maxVal += 2.0;
        }

        double usableW = width - padLeft - padRight;
        double usableH = height - padTop - padBottom;
        double baseBottom = padTop + usableH;

        var dots = new List<MetaChartDotVm>(pts.Count);
        var lineFig = new PathFigure { IsClosed = false, IsFilled = false };
        var areaFig = new PathFigure { IsClosed = true, IsFilled = true };

        for (int i = 0; i < pts.Count; i++)
        {
            double x = pts.Count == 1 ? padLeft + usableW / 2.0 : padLeft + usableW * i / (pts.Count - 1);
            double normY = (pts[i].Value - minVal) / (maxVal - minVal);
            double y = baseBottom - Math.Clamp(normY, 0.0, 1.0) * usableH;

            dots.Add(new MetaChartDotVm(x, y, pts[i].Label, $"{pts[i].Value:F1}%", pts[i].Tooltip));
            var pt = new Point(x, y);
            if (i == 0)
            {
                lineFig.StartPoint = pt;
                areaFig.StartPoint = new Point(x, baseBottom);
                areaFig.Segments.Add(new LineSegment(pt, true));
            }
            else
            {
                lineFig.Segments.Add(new LineSegment(pt, true));
                areaFig.Segments.Add(new LineSegment(pt, true));
            }
        }
        if (pts.Count > 0)
        {
            double lastX = pts.Count == 1 ? padLeft + usableW / 2.0 : padLeft + usableW;
            areaFig.Segments.Add(new LineSegment(new Point(lastX, baseBottom), true));
        }

        var curveGeo = new PathGeometry(new[] { lineFig });
        var areaGeo = new PathGeometry(new[] { areaFig });
        curveGeo.Freeze();
        areaGeo.Freeze();

        return new MetaChartVm
        {
            Title = title,
            Width = width,
            Height = height,
            CurveGeometry = curveGeo,
            AreaGeometry = areaGeo,
            Dots = dots
        };
    }
}
