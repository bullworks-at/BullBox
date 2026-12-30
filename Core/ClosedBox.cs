using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

public sealed record CircleHole(Pt Center, double Radius);

/// <summary>
/// Eine Platte. Die Ebene U/V liegt auf der Innenseite der Box, N zeigt nach außen,
/// das Material reicht von 0 bis zur Materialstärke in Richtung N.
/// Loops enthält die Außenränder und eckigen Löcher (auch mit Radius), Circles die runden Löcher,
/// Rounds Mittelpunkt und Radius der abgerundeten Ecken.
/// OpenSides sagt je Kante (unten, rechts, oben, links), ob die Nachbarplatte ganz fehlt.
/// </summary>
public sealed record Part(string Name, List<List<Pt>> Loops, List<CircleHole> Circles, List<CircleHole> Rounds,
                          double InnerWidth, double InnerHeight, Vec3 Origin, Vec3 U, Vec3 V, Vec3 N, bool[] OpenSides)
{
    /// <summary>Kontur des Innenraums und der Außenseite, wenn die Platte kein Rechteck ist (für die Bemaßung).</summary>
    public IReadOnlyList<Pt>? InnerShape { get; init; }
    public IReadOnlyList<Pt>? OuterShape { get; init; }

    /// <summary>Nummer der schrägen Kante in diesen Konturen, sonst -1.</summary>
    public int SlopeEdge { get; init; } = -1;

    /// <summary>Ecken, an denen Ausschnitte auf den Plattenrand treffen.</summary>
    public IReadOnlyList<EdgeCorner> EdgeCorners { get; init; } = Array.Empty<EdgeCorner>();

    /// <summary>Richtung beim Auseinanderziehen in der 3D-Ansicht, sonst nach außen.</summary>
    public Vec3 Away { get; init; } = N;

    /// <summary>Schlitze für die Zinken der Zwischenwände.</summary>
    public IReadOnlyList<RectMm> JointHoles { get; init; } = Array.Empty<RectMm>();

    /// <summary>Gesetzt, wenn die Platte eine Zwischenwand ist.</summary>
    public Divider? Divider { get; init; }

    /// <summary>Alle Ränder als Vielecke, Kreise angenähert.</summary>
    public List<List<Pt>> AllLoops() =>
        Loops.Concat(Circles.Select(c => Polygon.CircleHole(c.Center, c.Radius))).ToList();
}

/// <summary>Außenecke eines Ausschnitts am Plattenrand: Nummer des Ausschnitts in der Liste, Ecke wie Cutout.CornerNames, Lage der
/// (ungerundeten) Ecke und tatsächliche Rundung; Radius 0 ist eine scharfe Ecke.</summary>
public sealed record EdgeCorner(int Cutout, int Corner, Pt At, CircleHole Round);

/// <summary>Geschlossene Kiste: sechs Platten, an allen Kanten mit Fingerzinken verbunden.</summary>
public static class ClosedBox
{
    private enum Edge { Fingers, Notches }

    private sealed record Plate(string Name, double W, double H, Edge[] Edges, Vec3 Origin, Vec3 U, Vec3 V, Vec3 N);

    // Kanten einer Platte in der Reihenfolge unten, rechts, oben, links
    private static readonly Pt[] Directions = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };

    private enum GapMode { WholePlate, Fill, Trim }

    /// <summary>Abschnitt einer Verbindung, an dem eine der beiden Platten offen ist (in Raumkoordinaten).</summary>
    private readonly record struct Gap(double From, double To, GapMode Mode);

    /// <param name="slots">Zusätzliche rechteckige Löcher je Platte.</param>
    public static List<Part> Build(BoxSettings s, IReadOnlyDictionary<string, List<RectMm>>? slots = null)
    {
        Plate[] plates = Plates(s);

        // Wo eine Öffnung bis an den Rand reicht, entfallen die Zinken – auf beiden Platten der Verbindung.
        var open = new Dictionary<(int, int), List<Gap>>();
        foreach (Cutout cutout in s.Cutouts.Where(c => c.Shape == CutoutShape.Rectangle))
        {
            int p = Array.FindIndex(plates, x => x.Name == cutout.Part);
            if (p < 0) continue;
            Plate plate = plates[p];
            RectMm b = cutout.Bounds(plate.W, plate.H);
            bool[] touches = Touches(b, plate.W, plate.H);
            GapMode mode = cutout.RemovesPlate(plate.W, plate.H) ? GapMode.WholePlate : cutout.TrimFingers ? GapMode.Trim : GapMode.Fill;
            for (int i = 0; i < 4; i++)
            {
                if (!touches[i]) continue;
                var range = i % 2 == 0
                    ? World(plate, new Pt(b.X0, 0), new Pt(b.X1, 0), i)
                    : World(plate, new Pt(0, b.Y0), new Pt(0, b.Y1), i);
                var key = Joint(plates, p, i);
                if (!open.TryGetValue(key, out var list)) open[key] = list = new();
                list.Add(new Gap(range.From, range.To, mode));
            }
        }

        var parts = new List<Part>();
        for (int p = 0; p < plates.Length; p++)
        {
            Plate plate = plates[p];
            List<Pt> outline = Outline(plates, p, open, s);
            var added = new List<RectMm>();
            var holes = new List<RectMm>();
            AdaptEdges(plates, p, open, s, added, holes);
            if (slots != null && slots.TryGetValue(plate.Name, out var extra)) holes.AddRange(extra);
            parts.Add(MakePart(plate.Name, outline, added, holes, plate.W, plate.H,
                plate.Origin, plate.U, plate.V, plate.N, OpenSides(plates, p, s), s, freeShape: false));
        }
        return parts;
    }

    /// <summary>
    /// Setzt die Ausschnitte dieser Platte in den Umriss ein. freeShape: Der Umriss hat schräge Kanten, eckige Ausschnitte
    /// liegen dann immer ganz im Inneren (siehe BoxSettings.Validate). corners und cornerRounds: weitere abgerundete
    /// Innenecken samt Mittelpunkten, outerRadius: Rundung der vier Plattenecken.
    /// </summary>
    internal static Part MakePart(string name, List<Pt> outline, List<RectMm> added, List<RectMm> holes, double w, double h,
        Vec3 origin, Vec3 u, Vec3 v, Vec3 n, bool[] openSides, BoxSettings s, bool freeShape,
        IReadOnlyList<(Pt Corner, double Radius)>? corners = null,
        IReadOnlyList<CircleHole>? cornerRounds = null, double outerRadius = 0)
    {
        int neighbourCuts = holes.Count;
        var circles = new List<CircleHole>();
        var rounded = new List<(Pt, double)>();
        var rounds = new List<CircleHole>(cornerRounds ?? Array.Empty<CircleHole>());
        foreach (Cutout cutout in s.Cutouts.Where(c => c.Part == name))
        {
            RectMm b = cutout.Bounds(w, h);
            if (cutout.Shape == CutoutShape.Circle)
            {
                circles.Add(new CircleHole(new Pt(cutout.X, cutout.Y), (b.X1 - b.X0) / 2));
                continue;
            }
            // Am Rand auch den schmalen Streifen außerhalb der Innenkante entfernen
            bool[] touches = Touches(b, w, h);
            double far = 10 * s.Thickness;
            if (cutout.Radius > 2 * Math.Abs(s.Burn))
            {
                double r = cutout.Radius;
                foreach (double cx in new[] { b.X0 + r, b.X1 - r })
                    foreach (double cy in new[] { b.Y0 + r, b.Y1 - r })
                        rounds.Add(new CircleHole(new Pt(cx, cy), r));
                if (!touches[0] && !touches[3]) rounded.Add((new Pt(b.X0, b.Y0), cutout.Radius));
                if (!touches[0] && !touches[1]) rounded.Add((new Pt(b.X1, b.Y0), cutout.Radius));
                if (!touches[2] && !touches[1]) rounded.Add((new Pt(b.X1, b.Y1), cutout.Radius));
                if (!touches[2] && !touches[3]) rounded.Add((new Pt(b.X0, b.Y1), cutout.Radius));
            }
            holes.Add(new RectMm(touches[3] ? -far : b.X0, touches[0] ? -far : b.Y0,
                                 touches[1] ? w + far : b.X1, touches[2] ? h + far : b.Y1));
        }
        // Runde Löcher, die ganz in einer Öffnung liegen, gibt es nicht mehr
        circles.RemoveAll(c => holes.Skip(neighbourCuts).Any(q => c.Center.X > q.X0 && c.Center.X < q.X1 && c.Center.Y > q.Y0 && c.Center.Y < q.Y1));

        List<List<Pt>> loops;
        if (!freeShape) loops = Polygon.Combine(outline, added, holes);
        else if (s.IsOpen(name)) loops = new List<List<Pt>>();
        else
        {
            // Die Löcher in einem großen Rechteck zusammenfassen und dessen Rand durch den schrägen Umriss ersetzen
            var sheet = new List<Pt> { new(-w, -h), new(2 * w, -h), new(2 * w, 2 * h), new(-w, 2 * h) };
            loops = Polygon.Combine(sheet, added, holes).Where(l => l.Min(q => q.X) > -w + 1e-6).Prepend(outline).ToList();
        }
        if (corners != null) rounded.AddRange(corners);
        loops = loops.Select(l => Polygon.RoundCorners(l, rounded)).ToList();
        if (outerRadius > 0)
        {
            var outer = new List<(Pt, double)>();
            foreach (double x in new[] { 0, w })
                foreach (double y in new[] { 0, h })
                {
                    outer.Add((new Pt(x, y), outerRadius));
                    rounds.Add(new CircleHole(new Pt(Math.Abs(x - outerRadius), Math.Abs(y - outerRadius)), outerRadius));
                }
            loops = loops.Select(l => Polygon.RoundCorners(l, outer, outer: true)).ToList();
        }
        List<EdgeCorner> edgeCorners = FindEdgeCorners(loops, name, w, h, s);
        for (int i = 0; i < edgeCorners.Count; i++)
        {
            EdgeCorner corner = edgeCorners[i];
            double radius = s.Cutouts[corner.Cutout].EdgeRadius(corner.Corner);
            if (radius <= 2 * Math.Abs(s.Burn)) continue;
            loops = loops.Select(l => Polygon.RoundCorners(l, new[] { (corner.At, radius) }, outer: true, (_, round) =>
            {
                rounds.Add(round);
                edgeCorners[i] = corner with { Round = round };
            })).ToList();
        }
        return new Part(name, loops, circles, rounds, w, h, origin, u, v, n, openSides) { EdgeCorners = edgeCorners };
    }

    /// <summary>
    /// Sucht im fertigen Umriss die Ecken, an denen Ausschnitte auf den Plattenrand treffen. Wie weit der Rand über die Innenkante
    /// hinausreicht, hängt von den Zinken und Nachbaröffnungen ab, deshalb zählt der äußerste Punkt in der Flucht des Ausschnitts.
    /// </summary>
    private static List<EdgeCorner> FindEdgeCorners(List<List<Pt>> loops, string name, double w, double h, BoxSettings s)
    {
        var result = new List<EdgeCorner>();
        for (int k = 0; k < s.Cutouts.Count; k++)
        {
            Cutout cutout = s.Cutouts[k];
            if (cutout.Part != name || cutout.Shape != CutoutShape.Rectangle) continue;
            RectMm b = cutout.Bounds(w, h);
            bool[] touches = Touches(b, w, h);
            for (int corner = 0; corner < 4; corner++)
            {
                if (!cutout.IsEdgeCorner(corner, w, h)) continue;
                double x = corner is 0 or 3 ? b.X0 : b.X1, y = corner is 0 or 1 ? b.Y0 : b.Y1;
                bool vertical = touches[corner is 0 or 1 ? 0 : 2]; // Ausschnitt läuft unten oder oben hinaus
                // Abstand von der Innenkante nach außen, negativ im Inneren der Platte
                double Out(Pt p) => vertical ? (corner is 0 or 1 ? -p.Y : p.Y - h) : (corner is 0 or 3 ? -p.X : p.X - w);
                var ends = loops.SelectMany(l => l)
                    .Where(p => Math.Abs(vertical ? p.X - x : p.Y - y) < 1e-6 && Out(p) > -1e-6).ToList();
                if (ends.Count > 0) result.Add(new EdgeCorner(k, corner, ends.MaxBy(Out), new CircleHole(ends.MaxBy(Out), 0)));
            }
        }
        return result;
    }

    private static Plate[] Plates(BoxSettings s)
    {
        double x = s.InnerWidth, y = s.InnerDepth, h = s.InnerHeight;
        Vec3 ex = new(1, 0, 0), ey = new(0, 1, 0), ez = new(0, 0, 1);
        Edge[] wide = { Edge.Notches, Edge.Notches, Edge.Notches, Edge.Notches };
        Edge[] side = { Edge.Notches, Edge.Fingers, Edge.Notches, Edge.Fingers };
        Edge[] lid = { Edge.Fingers, Edge.Fingers, Edge.Fingers, Edge.Fingers };
        return new Plate[]
        {
            new("Vorne",  x, h, wide, new Vec3(0, 0, 0), ex, ez, ey * -1),
            new("Hinten", x, h, wide, new Vec3(x, y, 0), ex * -1, ez, ey),
            new("Links",  y, h, side, new Vec3(0, y, 0), ey * -1, ez, ex * -1),
            new("Rechts", y, h, side, new Vec3(x, 0, 0), ey, ez, ex),
            new("Oben",   x, y, lid, new Vec3(0, 0, h), ex, ey, ez),
            new("Unten",  x, y, lid, new Vec3(0, y, 0), ex, ey * -1, ez * -1),
        };
    }

    /// <summary>Welche Kanten (unten, rechts, oben, links) die Öffnung erreicht.</summary>
    internal static bool[] Touches(RectMm b, double w, double h) => new[]
    {
        b.Y0 < 1e-6, b.X1 > w - 1e-6, b.Y1 > h - 1e-6, b.X0 < 1e-6,
    };

    /// <summary>Schlüssel der Verbindung: die Nummern der beiden Platten, die sich an der Kante treffen.</summary>
    private static (int, int) Joint(Plate[] plates, int p, int edge)
    {
        Vec3 outward = Space(plates[p], new Pt(Directions[edge].Y, -Directions[edge].X));
        int other = Array.FindIndex(plates, q => Vec3.Dot(q.N, outward) > 0.5);
        return (Math.Min(p, other), Math.Max(p, other));
    }

    /// <summary>Abschnitt einer Kante in Raumkoordinaten, damit ihn beide Platten gleich beschreiben.</summary>
    private static (double From, double To) World(Plate p, Pt a, Pt b, int edge)
    {
        Vec3 d = Space(p, Directions[edge]);
        var axis = new Vec3(Math.Abs(d.X), Math.Abs(d.Y), Math.Abs(d.Z));
        double u = Vec3.Dot(p.Origin + Space(p, a), axis), v = Vec3.Dot(p.Origin + Space(p, b), axis);
        return (Math.Min(u, v), Math.Max(u, v));
    }

    private static Plate Neighbour(Plate[] plates, int p, int edge)
    {
        var (first, second) = Joint(plates, p, edge);
        return plates[first == p ? second : first];
    }

    private static bool[] OpenSides(Plate[] plates, int p, BoxSettings s) =>
        Enumerable.Range(0, 4).Select(i => s.IsOpen(Neighbour(plates, p, i).Name)).ToArray();

    private static Vec3 Space(Plate p, Pt q) => p.U * q.X + p.V * q.Y;

    /// <summary>
    /// Wie weit die Platte an jeder Kante über die Innenkante hinausreicht. Fehlt die Nachbarplatte ganz, gilt:
    /// Außenmaße – Zinken auffüllen, das Außenmaß bleibt. Innenmaße – Zinken weg, die Wand endet am Innenmaß.
    /// </summary>
    private static double[] Reach(Plate[] plates, int p, BoxSettings s)
    {
        bool[] openSides = OpenSides(plates, p, s);
        return Enumerable.Range(0, 4)
            .Select(i => openSides[i] ? (s.IsOutside(Neighbour(plates, p, i).Name) ? s.Thickness : 0) : plates[p].Edges[i] == Edge.Notches ? s.Thickness + s.SandLength : 0)
            .ToArray();
    }

    /// <summary>
    /// Neben einer Öffnung der Nachbarplatte die Kante auffüllen (bündig mit außen) oder abschneiden (bündig mit innen).
    /// Reicht die Öffnung bis in eine Ecke, gehört das Eckstück dazu.
    /// </summary>
    private static void AdaptEdges(Plate[] plates, int p, Dictionary<(int, int), List<Gap>> open, BoxSettings s,
        List<RectMm> added, List<RectMm> removed)
    {
        Plate plate = plates[p];
        double t = s.Thickness;
        double[] reach = Reach(plates, p, s), length = { plate.W, plate.H, plate.W, plate.H };
        Pt[] start = { new(0, 0), new(plate.W, 0), new(plate.W, plate.H), new(0, plate.H) };

        // Lücken je Kante in Laufrichtung der Kante
        var gaps = new List<Gap>[4];
        for (int i = 0; i < 4; i++)
        {
            gaps[i] = new List<Gap>();
            if (!open.TryGetValue(Joint(plates, p, i), out var list)) continue;
            double begin = World(plate, start[i], start[i], i).From;
            double end = World(plate, start[(i + 1) % 4], start[(i + 1) % 4], i).From;
            foreach (Gap g in list.Where(g => g.Mode != GapMode.WholePlate))
                gaps[i].Add(end > begin ? new Gap(g.From - begin, g.To - begin, g.Mode) : new Gap(begin - g.To, begin - g.From, g.Mode));
        }

        double CornerReach(int edge, bool atEnd)
        {
            bool filled = gaps[edge].Any(g => g.Mode == GapMode.Fill && (atEnd ? g.To > length[edge] - 1e-6 : g.From < 1e-6));
            return filled ? t : reach[edge];
        }

        for (int i = 0; i < 4; i++)
            foreach (Gap g in gaps[i])
            {
                double from = g.From < 1e-6 ? -CornerReach((i + 3) % 4, atEnd: true) : g.From;
                double to = g.To > length[i] - 1e-6 ? length[i] + CornerReach((i + 1) % 4, atEnd: false) : g.To;
                Pt d = Directions[i], outward = new(d.Y, -d.X);
                Pt a = start[i] + d * from, b = start[i] + d * to + outward * (g.Mode == GapMode.Fill ? t : 10 * t);
                var strip = new RectMm(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                (g.Mode == GapMode.Fill ? added : removed).Add(strip);
            }
    }

    private static List<Pt> Outline(Plate[] plates, int p,
        Dictionary<(int, int), List<Gap>> open, BoxSettings s)
    {
        Plate plate = plates[p];
        double w = plate.W, h = plate.H, t = s.Thickness;

        double[] reach = Reach(plates, p, s);

        // Zinken knapp neben einer Öffnung ergäben Splitter und entfallen ebenfalls
        double near = Math.Max(1, t / 2);

        Pt[] start = { new(0, 0), new(w, 0), new(w, h), new(0, h) };
        double[] length = { w, h, w, h };

        var points = new List<Pt>();
        for (int i = 0; i < 4; i++)
        {
            Pt d = Directions[i], outward = new(d.Y, -d.X), origin = start[i];
            void Add(double along, double away) => points.Add(origin + d * along + outward * away);

            open.TryGetValue(Joint(plates, p, i), out var gaps);
            Add(-reach[(i + 3) % 4], reach[i]);
            foreach (var (a, b) in FingerPositions(length[i], s))
            {
                var (from, to) = World(plate, origin + d * a, origin + d * b, i);
                if (gaps != null && gaps.Any(g => to > g.From - near && from < g.To + near)) continue;

                if (plate.Edges[i] == Edge.Fingers)
                {
                    double tip = t * (1 + s.ExtraLength) + s.SandLength;
                    Add(a, 0); Add(a, tip); Add(b, tip); Add(b, 0);
                }
                else
                {
                    double play = s.Play * t / 2;
                    Add(a - play, reach[i]); Add(a - play, 0); Add(b + play, 0); Add(b + play, reach[i]);
                }
            }
        }
        return Polygon.Clean(points);
    }

    /// <summary>Verteilt die Zinken mittig auf der Kante; der Rest wird gleichmäßig auf beide Enden gelegt.</summary>
    public static List<(double Start, double End)> FingerPositions(double length, BoxSettings s)
    {
        double finger = s.Finger * s.Thickness, space = s.Space * s.Thickness;
        int count = (int)Math.Floor((length - (s.SurroundingSpaces - 1) * space) / (finger + space) + 1e-9);
        if (count < 1)
        {
            // Sehr kurze Kante: ein einzelner Zinken in der Mitte
            count = 1;
            finger = Math.Min(finger, length / 3);
        }
        double margin = (length - count * finger - (count - 1) * space) / 2;
        if (margin < 0)
        {
            count--;
            margin = (length - count * finger - (count - 1) * space) / 2;
        }

        var result = new List<(double, double)>();
        for (int i = 0; i < count; i++)
        {
            double a = margin + i * (finger + space);
            result.Add((a, a + finger));
        }
        return result;
    }
}
