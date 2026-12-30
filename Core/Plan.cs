using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BullBox.Core;

public sealed record CutPath(List<Pt> Points, bool Closed);

/// <summary>Beschriftung, mittig um X/Y, höchstens MaxWidth breit.</summary>
public sealed record PlanLabel(string Text, double X, double Y, double Size, double MaxWidth);

/// <summary>Maß an einer Platte von A nach B; Side zeigt, auf welche Seite die Maßlinie gehört, Note ergänzt den Text.</summary>
public sealed record PlanDimension(Pt A, Pt B, Pt Side, bool Outer, string Note = "")
{
    public double Length => (B - A).Length;
}

/// <summary>Fertig angeordneter Schnittplan in Millimetern, Y zeigt nach unten.</summary>
public sealed class Plan
{
    private double Gap { get; init; }

    public string Title { get; private init; } = "";
    public double Width { get; private set; }
    public double Height { get; private set; }
    public List<CutPath> Cuts { get; } = new();
    public List<PlanLabel> Labels { get; } = new();

    // Nur für die Anzeige, nicht im SVG: Maße und Fangpunkte ohne Abbrandkorrektur
    public List<PlanDimension> Dimensions { get; } = new();
    public List<List<Pt>> Shapes { get; } = new();
    public List<Pt> Centers { get; } = new();

    public static Plan Create(IReadOnlyList<Part> parts, BoxSettings s, double gap = 8)
    {
        var plan = new Plan { Gap = gap, Title = s.Type.Title() };
        double y = gap;
        y = plan.AddRow(parts.Take(4), y, s);
        foreach (List<Part> row in Rows(parts.Skip(4), Math.Max(plan.Width, 300), gap)) y = plan.AddRow(row, y, s);

        if (s.Reference > 0)
        {
            const double height = 10;
            plan.Cuts.Add(new CutPath(new List<Pt>
            {
                new(gap, y), new(gap + s.Reference, y),
                new(gap + s.Reference, y + height), new(gap, y + height),
            }, true));
            plan.Shapes.Add(plan.Cuts[^1].Points);
            if (s.Labels)
            {
                var de = CultureInfo.GetCultureInfo("de-AT");
                string text = string.Format(de, "{0:0.##} mm, Abbrand {1:0.###} mm", s.Reference, s.Burn);
                plan.Labels.Add(new PlanLabel(text, gap + s.Reference / 2, y + height / 2, 4, s.Reference * 0.9));
            }
            plan.Width = Math.Max(plan.Width, s.Reference + 2 * gap);
            y += height + gap;
        }
        plan.Height = y;
        return plan;
    }

    /// <summary>Verteilt Platten der Reihe nach auf Zeilen, die nicht breiter als limit werden.</summary>
    private static IEnumerable<List<Part>> Rows(IEnumerable<Part> parts, double limit, double gap)
    {
        var row = new List<Part>();
        double x = gap;
        foreach (Part part in parts.Where(p => p.Loops.Count > 0))
        {
            List<double> xs = part.Loops.SelectMany(l => l).Select(p => p.X).ToList();
            double width = xs.Max() - xs.Min() + gap + 1; // 1 mm für den Abbrand
            if (row.Count > 0 && x + width > limit)
            {
                yield return row;
                (row, x) = (new List<Part>(), gap);
            }
            row.Add(part);
            x += width;
        }
        if (row.Count > 0) yield return row;
    }

    private double AddRow(IEnumerable<Part> parts, double top, BoxSettings s)
    {
        double x = Gap, bottom = top;
        foreach (Part part in parts)
        {
            if (part.Loops.Count == 0) continue; // Platte ist ganz offen
            var cuts = part.Loops.Select(l => (Points: Polygon.OffsetForBurn(l, s.Burn, s.InnerCorners),
                                               IsHole: Polygon.SignedArea(l) < 0)).ToList();
            cuts.AddRange(part.Circles.Select(c => (Polygon.CircleHole(c.Center, c.Radius - s.Burn), true)));
            List<Pt> all = cuts.SelectMany(c => c.Points).ToList();
            double minX = all.Min(p => p.X), maxX = all.Max(p => p.X);
            double minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);
            double left = x, rowTop = top;
            Pt Place(double u, double v) => new(left + u - minX, rowTop + maxY - v);

            // Löcher zuerst schneiden, solange die Platte noch fest liegt; Haltestege nur am Außenrand
            foreach (var (points, isHole) in cuts.OrderByDescending(c => c.IsHole))
                Cuts.AddRange(WithTabs(points.Select(p => Place(p.X, p.Y)).ToList(), isHole ? 0 : s.Tabs));
            Shapes.AddRange(part.AllLoops().Select(l => l.Select(p => Place(p.X, p.Y)).ToList()));
            Centers.AddRange(part.Circles.Select(c => Place(c.Center.X, c.Center.Y)));
            AddDimensions(part, Place, s);
            if (s.Labels)
            {
                PlanLabel label = LabelFor(part, 8);
                Pt c = Place(label.X, label.Y);
                Labels.Add(label with { X = c.X, Y = c.Y });
            }
            x += maxX - minX + Gap;
            bottom = Math.Max(bottom, top + maxY - minY);
        }
        Width = Math.Max(Width, x);
        return bottom + Gap;
    }

    /// <summary>Außen: die ganze Platte mit Zinken, ohne die Zugabe zum Abschleifen. Innen: der Teil, der den Innenraum begrenzt.</summary>
    private void AddDimensions(Part part, Func<double, double, Pt> place, BoxSettings s)
    {
        if (part.InnerShape is { } inner && part.OuterShape is { } outer)
        {
            // Fünfeck: jede Kante der Kontur einzeln, auch die Schräge mit ihrem Winkel
            foreach (var (shape, isOuter) in new[] { (outer, true), (inner, false) })
                for (int i = 0; i < shape.Count; i++)
                {
                    Pt a = shape[i], b = shape[(i + 1) % shape.Count], d = (b - a) * (1 / (b - a).Length);
                    Pt side = isOuter ? new Pt(d.Y, d.X) : new Pt(-d.Y, -d.X);
                    Dimensions.Add(new PlanDimension(place(a.X, a.Y), place(b.X, b.Y), side, isOuter, i == part.SlopeEdge ? SlopeNote(d) : ""));
                }
            return;
        }
        List<Pt> all = part.Loops.SelectMany(l => l).ToList();
        double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
        if (s.SandFingers)
        {
            // Fertiges Maß nach dem Abschleifen
            double t = s.Thickness;
            (x0, x1, y0, y1) = (Math.Max(x0, -t), Math.Min(x1, part.InnerWidth + t), Math.Max(y0, -t), Math.Min(y1, part.InnerHeight + t));
        }
        Dimensions.Add(new PlanDimension(place(x0, y0), place(x1, y0), new Pt(0, 1), true));
        Dimensions.Add(new PlanDimension(place(x0, y0), place(x0, y1), new Pt(-1, 0), true));

        bool[] open = part.OpenSides;
        double u0 = open[3] ? x0 : Math.Max(0, x0), u1 = open[1] ? x1 : Math.Min(part.InnerWidth, x1);
        double v0 = open[0] ? y0 : Math.Max(0, y0), v1 = open[2] ? y1 : Math.Min(part.InnerHeight, y1);
        Dimensions.Add(new PlanDimension(place(u0, v0), place(u1, v0), new Pt(0, -1), false));
        Dimensions.Add(new PlanDimension(place(u0, v0), place(u0, v1), new Pt(1, 0), false));
    }

    /// <summary>Neigung einer Kante gegen die Waagrechte, als Zusatz zum Maß.</summary>
    public static string SlopeNote(Pt direction) => string.Format(CultureInfo.GetCultureInfo("de-AT"), " / {0:0.#}°",
        Math.Atan2(Math.Abs(direction.Y), Math.Abs(direction.X)) * 180 / Math.PI);

    /// <summary>Beschriftung in Plattenkoordinaten: mittig, bei Öffnungen dort, wo am meisten Platz ist.</summary>
    public static PlanLabel LabelFor(Part part, double maxSize)
    {
        double w = part.InnerWidth, h = part.InnerHeight;
        double size = Math.Min(maxSize, h * 0.4), width = w * 0.8;
        var middle = new Pt(w / 2, h / 2);
        List<List<Pt>> loops = part.AllLoops();

        double needed = Math.Min(3 * size, Math.Min(w, h) / 2);
        if (loops.Count == 0 || Polygon.Clearance(middle, loops) >= needed * 0.99)
            return new PlanLabel(part.Name, middle.X, middle.Y, size, width);

        Pt best = middle;
        double room = 0, score = double.MinValue;
        for (int i = 1; i < 20; i++)
            for (int j = 1; j < 20; j++)
            {
                var q = new Pt(w * i / 20, h * j / 20);
                double free = Polygon.Clearance(q, loops);
                double value = Math.Min(free, needed) - 0.01 * (q - middle).Length;
                if (free <= 0 || value <= score) continue;
                (best, room, score) = (q, free, value);
            }
        return new PlanLabel(part.Name, best.X, best.Y, Math.Min(size, Math.Max(room, 1)), Math.Min(width, Math.Max(1.8 * room, 1)));
    }

    /// <summary>Lässt auf den zwei längsten Strecken eine Lücke, damit das Teil im Material hängen bleibt.</summary>
    private static IEnumerable<CutPath> WithTabs(List<Pt> p, double tab)
    {
        int n = p.Count;
        double Len(int i) => (p[(i + 1) % n] - p[i]).Length;
        var gaps = tab <= 0
            ? new List<int>()
            : Enumerable.Range(0, n).Where(i => Len(i) > 1.5 * tab)
                .OrderByDescending(Len).Take(2).OrderBy(i => i).ToList();
        if (gaps.Count == 0) return new[] { new CutPath(p, true) };

        // Punkt in der Mitte der Strecke i, um "shift" in Laufrichtung versetzt
        Pt Mid(int i, double shift)
        {
            Pt a = p[i], d = p[(i + 1) % n] - a;
            return a + d * (0.5 + shift / d.Length);
        }

        var result = new List<CutPath>();
        for (int g = 0; g < gaps.Count; g++)
        {
            int from = gaps[g], to = gaps[(g + 1) % gaps.Count];
            var path = new List<Pt> { Mid(from, tab / 2) };
            int k = from + 1;
            path.Add(p[k % n]);
            while (k % n != to)
            {
                k++;
                path.Add(p[k % n]);
            }
            path.Add(Mid(to, -tab / 2));
            result.Add(new CutPath(path, false));
        }
        return result;
    }
}
