using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

/// <summary>
/// Kiste mit Schräge: sieben Platten, vorne oben ist die Ecke abgeschnitten. Die fünfeckigen Seitenwände nehmen rundum
/// die Zinken der anderen Platten auf. An den stumpfen Kanten der Schräge sind die Zinken je nach Einstellung so lang, dass außen
/// trotz des senkrechten Schnitts kein Spalt bleibt (Überstand abschleifen), oder sie enden bündig.
/// </summary>
public static class SlantedBox
{
    /// <summary>
    /// Verbindung an einer Kante: Nachbarplatte und deren Kante. Tip = Länge der Zinken, Cut = Rücknahme dazwischen,
    /// Flush = bündig mit der Außenkontur. Start/End: Strecke an den Kantenenden, die wegen der Rücknahme dort ohne Zinken bleibt.
    /// </summary>
    private sealed record Edge(string Other, int OtherEdge, bool Fingers, double Tip, double Cut, double Flush,
                               double Start = 0, double End = 0);

    /// <summary>Shape ist die Innenkante gegen den Uhrzeigersinn, von außen gesehen.</summary>
    private sealed record Plate(string Name, Pt[] Shape, Edge[] Edges, Vec3 Origin, Vec3 U, Vec3 V, Vec3 N)
    {
        public double W => Shape.Max(p => p.X);
        public double H => Shape.Max(p => p.Y);
        public double Length(int edge) => (Shape[(edge + 1) % Shape.Length] - Shape[edge]).Length;
        public bool IsSide => Shape.Length > 4;
    }

    private enum GapMode { Fill, Trim }

    /// <summary>Abschnitt einer Kante (in ihrer Laufrichtung), an dem die Nachbarplatte offen ist.</summary>
    private readonly record struct Gap(double From, double To, GapMode Mode);

    public static List<Part> Build(BoxSettings s)
    {
        Dictionary<string, Plate> plates = Plates(s).ToDictionary(p => p.Name);
        var own = new Dictionary<(string, int), List<(double From, double To)>>();
        var fromNeighbour = new Dictionary<(string, int), List<Gap>>();
        foreach (Cutout c in s.Cutouts.Where(c => c.Shape == CutoutShape.Rectangle))
        {
            if (!plates.TryGetValue(c.Part, out Plate? plate) || plate.IsSide || c.RemovesPlate(plate.W, plate.H)) continue;
            RectMm b = c.Bounds(plate.W, plate.H);
            bool[] touches = ClosedBox.Touches(b, plate.W, plate.H);
            for (int i = 0; i < 4; i++)
            {
                if (!touches[i]) continue;
                (double from, double to) = i switch
                {
                    0 => (b.X0, b.X1), 1 => (b.Y0, b.Y1), 2 => (plate.W - b.X1, plate.W - b.X0), _ => (plate.H - b.Y1, plate.H - b.Y0),
                };
                Edge e = plate.Edges[i];
                double length = plate.Length(i);
                Get(own, (plate.Name, i)).Add((from, to));
                // Beide Platten laufen die gemeinsame Kante in entgegengesetzter Richtung ab
                Get(fromNeighbour, (e.Other, e.OtherEdge)).Add(new Gap(length - to, length - from, c.TrimFingers ? GapMode.Trim : GapMode.Fill));
            }
        }

        var parts = new List<Part>();
        foreach (Plate plate in plates.Values)
        {
            List<Pt> outline = Outline(plate, own, fromNeighbour, s);
            Part part = ClosedBox.MakePart(plate.Name, outline, new List<RectMm>(), new List<RectMm>(), plate.W, plate.H,
                plate.Origin, plate.U, plate.V, plate.N, OpenSides(plate, s), s, freeShape: plate.IsSide);
            parts.Add(plate.IsSide ? part with
            {
                InnerShape = Contour(plate, s, outer: false),
                OuterShape = Contour(plate, s, outer: true),
                SlopeEdge = Array.FindIndex(plate.Edges, e => e.Other == "Schräge"),
            } : part);
        }
        return parts;
    }

    private static List<T> Get<T>(Dictionary<(string, int), List<T>> map, (string, int) key)
    {
        if (!map.TryGetValue(key, out List<T>? list)) map[key] = list = new List<T>();
        return list;
    }

    private static Plate[] Plates(BoxSettings s)
    {
        double x = s.InnerWidth, d = s.InnerDepth, h = s.InnerHeight, f = s.InnerFrontHeight, o = s.InnerTopDepth, t = s.Thickness;
        double angle = s.SlopeAngle, length = s.SlopeLength;
        Vec3 ex = new(1, 0, 0), ey = new(0, 1, 0), ez = new(0, 0, 1);
        Vec3 up = new(0, Math.Cos(angle), Math.Sin(angle)), outward = new(0, -Math.Sin(angle), Math.Cos(angle));

        // Zum Abschleifen reicht der Zinken, bis auch seine Innenseite die Außenfläche der Nachbarplatte erreicht, sonst nur bis zur
        // äußeren Knickkante. Bei 90° ist beides die Materialstärke.
        Edge Joint(string other, int edge, bool fingers, double bend = Math.PI / 2, double start = 0, double end = 0) =>
            new(other, edge, fingers, s.JointLength(bend), s.JointLength(bend) * Math.Cos(bend), t * Math.Tan(bend / 2), start, end);
        Edge Side(string other, int edge, double start = 0, double end = 0) => Joint(other, edge, true, start: start, end: end);
        double front = Math.PI / 2 - angle, top = angle, frontCut = s.FrontJointDepth, topCut = s.TopJointDepth;
        Pt[] Rect(double w, double v) => new Pt[] { new(0, 0), new(w, 0), new(w, v), new(0, v) };

        // Kanten der Rechtecke: unten, rechts, oben, links
        return new Plate[]
        {
            new("Vorne", Rect(x, f), new[] { Joint("Unten", 2, false), Side("Rechts", 4), Joint("Schräge", 0, false, front), Side("Links", 1) },
                new Vec3(0, 0, 0), ex, ez, ey * -1),
            new("Hinten", Rect(x, h), new[] { Joint("Unten", 0, false), Side("Links", 4), Joint("Oben", 2, false), Side("Rechts", 1) },
                new Vec3(x, d, 0), ex * -1, ez, ey),
            new("Links", new Pt[] { new(0, 0), new(d, 0), new(d, f), new(o, h), new(0, h) },
                new[] { Joint("Unten", 3, false), Joint("Vorne", 3, false), Joint("Schräge", 3, false, start: frontCut), Joint("Oben", 3, false, start: topCut), Joint("Hinten", 1, false) },
                new Vec3(0, d, 0), ey * -1, ez, ex * -1),
            new("Rechts", new Pt[] { new(0, 0), new(d, 0), new(d, h), new(d - o, h), new(0, f) },
                new[] { Joint("Unten", 1, false), Joint("Hinten", 3, false), Joint("Oben", 1, false, end: topCut), Joint("Schräge", 1, false, end: frontCut), Joint("Vorne", 1, false) },
                new Vec3(x, 0, 0), ey, ez, ex),
            new("Schräge", Rect(x, length), new[] { Joint("Vorne", 2, true, front), Side("Rechts", 3, start: frontCut), Joint("Oben", 0, false, top), Side("Links", 2, end: frontCut) },
                new Vec3(0, 0, f), ex, up, outward),
            new("Oben", Rect(x, o), new[] { Joint("Schräge", 2, true, top), Side("Rechts", 2, start: topCut), Joint("Hinten", 2, true), Side("Links", 3, end: topCut) },
                new Vec3(0, d - o, h), ex, ey, ez),
            new("Unten", Rect(x, d), new[] { Joint("Hinten", 0, true), Side("Rechts", 0), Joint("Vorne", 0, true), Side("Links", 0) },
                new Vec3(0, d, 0), ex, ey * -1, ez * -1),
        };
    }

    /// <summary>Offene Nachbarn je Seite (unten, rechts, oben, links); bei den Seitenwänden zählen die ganzen Seiten.</summary>
    private static bool[] OpenSides(Plate p, BoxSettings s) => p.Name switch
    {
        "Links" => new[] { s.IsOpen("Unten"), s.IsOpen("Vorne"), s.IsOpen("Oben"), s.IsOpen("Hinten") },
        "Rechts" => new[] { s.IsOpen("Unten"), s.IsOpen("Hinten"), s.IsOpen("Oben"), s.IsOpen("Vorne") },
        _ => p.Edges.Select(e => s.IsOpen(e.Other)).ToArray(),
    };

    private static List<Pt> Outline(Plate plate, Dictionary<(string, int), List<(double From, double To)>> own,
        Dictionary<(string, int), List<Gap>> fromNeighbour, BoxSettings s)
    {
        int n = plate.Shape.Length;
        var profiles = new List<(double From, double To, double Offset)>[n];
        for (int i = 0; i < n; i++)
            profiles[i] = Profile(plate.Edges[i], plate.Length(i), s,
                own.GetValueOrDefault((plate.Name, i)) ?? new(), fromNeighbour.GetValueOrDefault((plate.Name, i)) ?? new());

        var points = new List<Pt>();
        for (int i = 0; i < n; i++)
        {
            Pt start = plate.Shape[i], d = Direction(plate, i), outward = new(d.Y, -d.X);

            points.Add(Corner(plate, i, profiles[(i + n - 1) % n][^1].Offset, profiles[i][0].Offset));

            for (int k = 1; k < profiles[i].Count; k++)
            {
                double at = profiles[i][k].From;
                points.Add(start + d * at + outward * profiles[i][k - 1].Offset);
                points.Add(start + d * at + outward * profiles[i][k].Offset);
            }
        }
        return Polygon.Clean(points);
    }

    /// <summary>Ecke am Anfang der Kante, wenn die Kante davor um before und diese um offset nach außen verschoben ist.</summary>
    private static Pt Corner(Plate p, int edge, double before, double offset)
    {
        Pt c = Direction(p, (edge + p.Shape.Length - 1) % p.Shape.Length), d = Direction(p, edge);
        double sin = c.X * d.Y - c.Y * d.X, cos = c.X * d.X + c.Y * d.Y;
        return p.Shape[edge] + d * ((offset * cos - before) / sin) + new Pt(d.Y, -d.X) * offset;
    }

    /// <summary>Innen- oder Außenkontur einer Seitenwand; offene Seiten zählen wie bei BoxSettings.RealBox.</summary>
    private static List<Pt> Contour(Plate p, BoxSettings s, bool outer)
    {
        double Offset(int edge) => s.IsOpen(p.Edges[edge].Other) ? (s.Outside ? s.Thickness : 0) : outer ? s.Thickness : 0;
        int n = p.Shape.Length;
        return Enumerable.Range(0, n).Select(i => Corner(p, i, Offset((i + n - 1) % n), Offset(i))).ToList();
    }

    private static Pt Direction(Plate p, int edge)
    {
        Pt d = p.Shape[(edge + 1) % p.Shape.Length] - p.Shape[edge];
        return d * (1 / d.Length);
    }

    /// <summary>Wie weit die Platte entlang einer Kante über die Innenkante hinausreicht, als Folge von Abschnitten.</summary>
    private static List<(double From, double To, double Offset)> Profile(Edge e, double length, BoxSettings s,
        List<(double From, double To)> own, List<Gap> gaps)
    {
        // Ganz offene Nachbarseite: bei Außenmaßen auffüllen, bei Innenmaßen endet die Platte am Innenmaß
        if (s.IsOpen(e.Other)) return new() { (0, length, s.Outside ? e.Flush : 0) };

        // Zinken knapp neben einer Öffnung ergäben Splitter und entfallen auf beiden Platten
        double near = Math.Max(1, s.Thickness / 2), play = e.Fingers ? 0 : s.Play * s.Thickness / 2;
        var teeth = ClosedBox.FingerPositions(length - e.Start - e.End, s).Select(f => (Start: f.Start + e.Start, End: f.End + e.Start))
            .Where(f => !own.Any(g => f.End > g.From - near && f.Start < g.To + near) &&
                        !gaps.Any(g => f.End > g.From - near && f.Start < g.To + near))
            .Select(f => (From: f.Start - play, To: f.End + play)).ToList();
        // Bündige Zinken an der Schräge stießen mit Zusatzlänge an die Nachbarplatte
        double extra = s.SandFingers || e.Cut < 1e-9 ? s.ExtraLength * s.Thickness : 0;
        double tip = e.Fingers ? e.Tip + extra + s.SandLength : -e.Cut, between = e.Fingers ? -e.Cut : e.Tip + s.SandLength;

        double[] cuts = teeth.SelectMany(f => new[] { f.From, f.To }).Concat(gaps.SelectMany(g => new[] { g.From, g.To }))
            .Append(0).Append(length).Where(v => v >= 0 && v <= length).OrderBy(v => v).ToArray();
        var result = new List<(double From, double To, double Offset)>();
        for (int i = 0; i + 1 < cuts.Length; i++)
        {
            if (cuts[i + 1] - cuts[i] < 1e-6) continue;
            double middle = (cuts[i] + cuts[i + 1]) / 2;
            List<Gap> here = gaps.Where(g => middle > g.From && middle < g.To).ToList();
            double offset = here.Any(g => g.Mode == GapMode.Trim) ? 0 : here.Count > 0 ? e.Flush
                : teeth.Any(f => middle > f.From && middle < f.To) ? tip : between;
            if (result.Count > 0 && Math.Abs(result[^1].Offset - offset) < 1e-9) result[^1] = (result[^1].From, cuts[i + 1], offset);
            else result.Add((cuts[i], cuts[i + 1], offset));
        }
        return result;
    }
}
