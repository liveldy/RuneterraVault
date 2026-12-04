using System.Windows;
using System.Windows.Media;

namespace RuneterraVault.Modules.Esports.ViewModels;

public sealed record BracketRoundHeaderVm(string Title, double Left, double Width);

public sealed record BracketNodeVm(
    MatchRowVm Match,
    double Left,
    double Top,
    double Width,
    double Height);

public sealed record BracketConnectorVm(Geometry PathData, bool IsHighlighted);

public sealed class BracketTreeSectionVm
{
    public string Title { get; init; } = "";
    public double CanvasWidth { get; init; }
    public double CanvasHeight { get; init; }
    public List<BracketRoundHeaderVm> Headers { get; init; } = new();
    public List<BracketNodeVm> Nodes { get; init; } = new();
    public List<BracketConnectorVm> Connectors { get; init; } = new();
}

public sealed class MatchStageGroupVm
{
    public string StageTitle { get; init; } = "";
    public List<MatchRowVm> Matches { get; init; } = new();
}

/// <summary>
/// Organizes tournament series into visual Knockout Bracket Trees (Quarterfinals -> Semifinals -> Finals,
/// plus Upper/Lower Bracket trees for double-elimination MSI) and grouped Swiss/Group/Play-In round cards.
/// </summary>
public static class EsportsBracketBuilder
{
    private const double CardWidth = 236;
    private const double CardHeight = 82;
    private const double ColGap = 52;
    private const double HeaderHeight = 32;
    private const double RowUnit = 104;

    public static (List<BracketTreeSectionVm> Trees, List<MatchStageGroupVm> Stages) Build(IReadOnlyList<MatchRowVm> matches)
    {
        var trees = new List<BracketTreeSectionVm>();
        var stages = new List<MatchStageGroupVm>();
        if (matches.Count == 0)
            return (trees, stages);

        var upperOrMainKnockout = new List<(int Rank, string Label, MatchRowVm Match)>();
        var lowerBracket = new List<(int Rank, string Label, MatchRowVm Match)>();
        var otherByTab = new Dictionary<string, List<MatchRowVm>>(StringComparer.OrdinalIgnoreCase);
        var tabOrder = new List<string>();

        foreach (var m in matches)
        {
            var tab = string.IsNullOrWhiteSpace(m.Model.Tab) ? "常规赛程" : m.Model.Tab.Trim();
            var round = (m.Model.Round ?? "").Trim();
            var combined = $"{tab} {round}".ToLowerInvariant();

            if (TryClassifyKnockout(combined, out bool isLower, out int rank, out string zhTitle))
            {
                if (isLower)
                    lowerBracket.Add((rank, zhTitle, m));
                else
                    upperOrMainKnockout.Add((rank, zhTitle, m));
            }
            else
            {
                if (!otherByTab.TryGetValue(tab, out var list))
                {
                    list = new List<MatchRowVm>();
                    otherByTab[tab] = list;
                    tabOrder.Add(tab);
                }
                list.Add(m);
            }
        }

        if (upperOrMainKnockout.Count > 0)
        {
            var title = lowerBracket.Count > 0 ? "淘汰赛 · 胜者组 / 总决赛对阵树" : "淘汰赛 · 晋级树状对阵图";
            trees.Add(BuildSingleTree(title, upperOrMainKnockout));
        }

        if (lowerBracket.Count > 0)
        {
            trees.Add(BuildSingleTree("淘汰赛 · 败者组晋级树", lowerBracket));
        }

        foreach (var tab in tabOrder)
        {
            stages.Add(new MatchStageGroupVm
            {
                StageTitle = LocalizeStageTitle(tab),
                Matches = otherByTab[tab],
            });
        }

        return (trees, stages);
    }

    private static bool TryClassifyKnockout(string s, out bool isLower, out int rank, out string zhTitle)
    {
        isLower = false;
        rank = 0;
        zhTitle = "";

        if (s.Contains("group", StringComparison.Ordinal) ||
            s.Contains("swiss", StringComparison.Ordinal) ||
            s.Contains("tiebreaker", StringComparison.Ordinal) ||
            s.Contains("round ", StringComparison.Ordinal) && !s.Contains("bracket", StringComparison.Ordinal))
        {
            // "Round 1..5" in Swiss/Group unless explicitly Bracket Round
            if (!s.Contains("upper", StringComparison.Ordinal) && !s.Contains("lower", StringComparison.Ordinal) &&
                !s.Contains("quarter", StringComparison.Ordinal) && !s.Contains("semi", StringComparison.Ordinal) &&
                !s.Contains("final", StringComparison.Ordinal) && !s.Contains("bracket", StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (s.Contains("lower", StringComparison.Ordinal) || s.Contains("losers", StringComparison.Ordinal))
        {
            isLower = true;
            if (s.Contains("round 1", StringComparison.Ordinal) || s.Contains("r1", StringComparison.Ordinal)) { rank = 10; zhTitle = "败者组 R1"; return true; }
            if (s.Contains("round 2", StringComparison.Ordinal) || s.Contains("r2", StringComparison.Ordinal)) { rank = 20; zhTitle = "败者组 R2"; return true; }
            if (s.Contains("round 3", StringComparison.Ordinal) || s.Contains("r3", StringComparison.Ordinal) || s.Contains("semi", StringComparison.Ordinal)) { rank = 30; zhTitle = "败者组 R3 / 半决赛"; return true; }
            if (s.Contains("final", StringComparison.Ordinal)) { rank = 40; zhTitle = "败者组决赛"; return true; }
            rank = 25;
            zhTitle = "败者组";
            return true;
        }

        if (s.Contains("grand final", StringComparison.Ordinal)) { rank = 90; zhTitle = "总决赛 Grand Final"; return true; }
        if (s.Contains("third", StringComparison.Ordinal) || s.Contains("3rd", StringComparison.Ordinal)) { rank = 85; zhTitle = "季军赛"; return true; }
        if (s.Contains("upper", StringComparison.Ordinal) || s.Contains("winners", StringComparison.Ordinal))
        {
            if (s.Contains("round 1", StringComparison.Ordinal) || s.Contains("r1", StringComparison.Ordinal)) { rank = 20; zhTitle = "胜者组 R1"; return true; }
            if (s.Contains("round 2", StringComparison.Ordinal) || s.Contains("r2", StringComparison.Ordinal) || s.Contains("semi", StringComparison.Ordinal)) { rank = 40; zhTitle = "胜者组半决赛"; return true; }
            if (s.Contains("final", StringComparison.Ordinal)) { rank = 60; zhTitle = "胜者组决赛"; return true; }
        }
        if (s.Contains("round of 16", StringComparison.Ordinal) || s.Contains("eighth", StringComparison.Ordinal)) { rank = 15; zhTitle = "十六强淘汰赛"; return true; }
        if (s.Contains("quarter", StringComparison.Ordinal)) { rank = 30; zhTitle = "八强赛 (QF)"; return true; }
        if (s.Contains("semi", StringComparison.Ordinal)) { rank = 50; zhTitle = "半决赛 (SF)"; return true; }
        if (s.Contains("final", StringComparison.Ordinal) && !s.Contains("play-in", StringComparison.Ordinal)) { rank = 80; zhTitle = "总决赛 (Finals)"; return true; }
        if (s.Contains("bracket", StringComparison.Ordinal)) { rank = 35; zhTitle = "淘汰赛对阵"; return true; }
        return false;
    }

    private static BracketTreeSectionVm BuildSingleTree(string title, List<(int Rank, string Label, MatchRowVm Match)> rawItems)
    {
        var columns = rawItems
            .GroupBy(x => x.Rank)
            .OrderBy(g => g.Key)
            .Select(g => (
                Title: g.First().Label,
                Items: g.Select(x => x.Match)
                    .OrderBy(m => m.Model.NMatchInTab > 0 ? m.Model.NMatchInTab : int.MaxValue)
                    .ThenBy(m => m.DateDisplay, StringComparer.Ordinal)
                    .ToList()))
            .ToList();

        // Reorder each preceding column so feeding matches align cleanly beside the next round's Match Teams!
        for (int col = columns.Count - 2; col >= 0; col--)
        {
            var nextCol = columns[col + 1].Items;
            var prev = columns[col].Items;
            if (nextCol.Count > 0 && prev.Count == nextCol.Count * 2)
            {
                var ordered = new List<MatchRowVm>(prev.Count);
                var used = new HashSet<MatchRowVm>();
                foreach (var nm in nextCol)
                {
                    MatchRowVm? f1 = FindFeeder(prev, used, nm.Model.Team1, nm.Team1Zh);
                    if (f1 is not null) { ordered.Add(f1); used.Add(f1); }
                    MatchRowVm? f2 = FindFeeder(prev, used, nm.Model.Team2, nm.Team2Zh);
                    if (f2 is not null) { ordered.Add(f2); used.Add(f2); }
                }
                foreach (var rem in prev)
                    if (used.Add(rem)) ordered.Add(rem);
                if (ordered.Count == prev.Count)
                    columns[col] = (columns[col].Title, ordered);
            }
        }

        int maxRows = Math.Max(1, columns.Max(c => c.Items.Count));
        double totalH = HeaderHeight + maxRows * RowUnit + 18;
        double totalW = columns.Count * CardWidth + Math.Max(0, columns.Count - 1) * ColGap + 24;

        var headers = new List<BracketRoundHeaderVm>();
        var nodes = new List<BracketNodeVm>();
        var connectors = new List<BracketConnectorVm>();
        var colCoords = new List<List<BracketNodeVm>>();

        for (int c = 0; c < columns.Count; c++)
        {
            double x = 12 + c * (CardWidth + ColGap);
            headers.Add(new BracketRoundHeaderVm(columns[c].Title, x, CardWidth));

            var colItems = columns[c].Items;
            var placed = new List<BracketNodeVm>(colItems.Count);
            for (int r = 0; r < colItems.Count; r++)
            {
                double cy;
                if (c > 0 && colCoords[c - 1].Count == colItems.Count * 2)
                {
                    var topFeed = colCoords[c - 1][r * 2];
                    var botFeed = colCoords[c - 1][r * 2 + 1];
                    cy = (topFeed.Top + CardHeight * 0.5 + botFeed.Top + CardHeight * 0.5) * 0.5;
                }
                else if (c > 0 && colCoords[c - 1].Count == colItems.Count)
                {
                    cy = colCoords[c - 1][r].Top + CardHeight * 0.5;
                }
                else
                {
                    double band = (totalH - HeaderHeight - 16) / Math.Max(1, colItems.Count);
                    cy = HeaderHeight + band * (r + 0.5);
                }

                var node = new BracketNodeVm(colItems[r], x, cy - CardHeight * 0.5, CardWidth, CardHeight);
                placed.Add(node);
                nodes.Add(node);
            }
            colCoords.Add(placed);
        }

        // Draw crisp orthogonal bracket elbows between consecutive columns
        for (int c = 0; c < colCoords.Count - 1; c++)
        {
            var prev = colCoords[c];
            var next = colCoords[c + 1];
            for (int i = 0; i < prev.Count; i++)
            {
                int targetIdx = prev.Count == next.Count * 2 ? i / 2 : (i < next.Count ? i : -1);
                if (targetIdx < 0 || targetIdx >= next.Count) continue;

                var src = prev[i];
                var dst = next[targetIdx];
                double x1 = src.Left + src.Width;
                double y1 = src.Top + src.Height * 0.5;
                double x2 = dst.Left;
                double y2 = dst.Top + dst.Height * 0.5;
                double midX = (x1 + x2) * 0.5;

                var fig = new PathFigure { StartPoint = new Point(x1, y1), IsClosed = false };
                fig.Segments.Add(new LineSegment(new Point(midX, y1), true));
                fig.Segments.Add(new LineSegment(new Point(midX, y2), true));
                fig.Segments.Add(new LineSegment(new Point(x2, y2), true));
                var geo = new PathGeometry();
                geo.Figures.Add(fig);
                geo.Freeze();

                bool highlighted = !string.IsNullOrEmpty(src.Match.Model.Winner);
                connectors.Add(new BracketConnectorVm(geo, highlighted));
            }
        }

        return new BracketTreeSectionVm
        {
            Title = title,
            CanvasWidth = totalW,
            CanvasHeight = totalH,
            Headers = headers,
            Nodes = nodes,
            Connectors = connectors,
        };
    }

    private static MatchRowVm? FindFeeder(List<MatchRowVm> pool, HashSet<MatchRowVm> used, string teamRaw, string teamShort)
    {
        foreach (var cand in pool)
        {
            if (used.Contains(cand)) continue;
            if (MatchesTeam(cand.Model.Team1, cand.Team1Zh, teamRaw, teamShort) ||
                MatchesTeam(cand.Model.Team2, cand.Team2Zh, teamRaw, teamShort))
            {
                return cand;
            }
        }
        return null;
    }

    private static bool MatchesTeam(string aRaw, string aShort, string bRaw, string bShort)
    {
        if (!string.IsNullOrWhiteSpace(bRaw) && (string.Equals(aRaw, bRaw, StringComparison.OrdinalIgnoreCase) || string.Equals(aShort, bRaw, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (!string.IsNullOrWhiteSpace(bShort) && (string.Equals(aRaw, bShort, StringComparison.OrdinalIgnoreCase) || string.Equals(aShort, bShort, StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static string LocalizeStageTitle(string tab)
    {
        var l = tab.ToLowerInvariant();
        if (l.StartsWith("round ")) return $"瑞士轮 / 小组轮次 · {tab}";
        if (l.Contains("swiss")) return $"瑞士轮阶段 · {tab}";
        if (l.Contains("group")) return $"小组赛阶段 · {tab}";
        if (l.Contains("play-in")) return $"入围赛阶段 · {tab}";
        if (l.Contains("tiebreak")) return $"加赛 · {tab}";
        return tab;
    }
}
