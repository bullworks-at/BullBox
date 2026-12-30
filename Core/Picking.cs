using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BullBox.Core;

public enum SelectionKind { Face, Edge, Rounding, Wall }

/// <summary>Linienzug an der Box; beim Auseinanderziehen wandert er mit seiner Platte in Richtung Shift.</summary>
public sealed record MarkedLine(Vec3 Shift, IReadOnlyList<Vec3> Points);

/// <summary>Eine in der 3D-Ansicht angeklickte Fläche, Kante oder Rundung.</summary>
/// <param name="Key">Gleich, wenn dieselbe Stelle noch einmal angeklickt wird.</param>
/// <param name="Title">Kurzer Name für die Anzeige.</param>
/// <param name="Details">Genaue Beschreibung für Claude, mit Maßen.</param>
/// <param name="At">Angeklickter Punkt auf der Platte, gemessen wie die Ausschnitte.</param>
/// <param name="Probe">Punkt auf dem Rand der Platte, an dem sich die Stelle nach einer Änderung wiederfinden lässt.</param>
/// <param name="Joined">Markierung an der zusammengebauten Box, Apart an der auseinandergezogenen.</param>
public sealed record Selection(string Key, SelectionKind Kind, string Title, string Details, string Part, bool Outside,
    Pt At, Pt Probe, IReadOnlyList<MarkedLine> Joined, IReadOnlyList<MarkedLine> Apart)
{
    /// <summary>Gesetzt, wenn ein Stück einer Zwischenwand gemeint ist.</summary>
    public MissingWall? Wall { get; init; }
}

/// <summary>Findet heraus, was an der Box unter der Maus liegt, und beschreibt es.</summary>
public static class Picking
{
    private const double Near = 1e-4;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");

    /// <param name="range">Wie viele Bildpunkte eine Kante höchstens entfernt sein darf; sonst gilt der Klick der Fläche.</param>
    public static Selection? Select(Pt mouse, IReadOnlyList<Part> parts, BoxSettings s, double explode, Projector view, double range)
    {
        double t = s.Thickness;
        if (SharpCorner(mouse, parts, s, explode, view, range + 2) is { } sharp) return sharp;
        (Part Part, int Loop, int Segment, Pt At)? best = null;
        double nearest = range;
        foreach (Part part in parts)
        {
            Vec3 shift = part.Away * explode;
            List<List<Pt>> loops = part.AllLoops();
            for (int l = 0; l < loops.Count; l++)
                foreach (double n in new[] { 0, t })
                {
                    List<Pt> loop = loops[l];
                    Pt[] screen = loop.Select(p => view.ToScreen(Space(part, p, n) + shift)).ToArray();
                    for (int i = 0; i < loop.Count; i++)
                    {
                        int next = (i + 1) % loop.Count;
                        double f = Along(mouse, screen[i], screen[next]);
                        double distance = (screen[i] + (screen[next] - screen[i]) * f - mouse).Length;
                        if (distance >= nearest) continue;
                        Pt at = loop[i] + (loop[next] - loop[i]) * f;
                        if (!Measuring.IsVisible(Space(part, at, n) + shift, parts, t, explode, view)) continue;
                        (best, nearest) = ((part, l, i, at), distance);
                    }
                }
        }

        var hit = Measuring.Pick(parts, t, explode, view, mouse);
        if (best == null && hit is var (plate, point))
        {
            Vec3 local = point - plate.Origin;
            var at = new Pt(Vec3.Dot(local, plate.U), Vec3.Dot(local, plate.V));
            double depth = Vec3.Dot(local, plate.N);
            if (depth < Near || depth > t - Near) return Face(plate, depth > t / 2, at, s);
            // Auf der Schnittfläche: gemeint ist die Kante, zu der sie gehört
            var (loop, segment) = NearestSegment(plate, at);
            best = (plate, loop, segment, at);
        }
        return best is { } b ? Edge(b.Part, b.Loop, b.Segment, b.At, parts, s) : null;
    }

    /// <summary>Sucht nach einer Änderung der Box dieselben Stellen wieder. Was es so nicht mehr gibt, entfällt.</summary>
    public static List<Selection> Refresh(IEnumerable<Selection> old, IReadOnlyList<Part> parts, BoxSettings s)
    {
        var result = new List<Selection>();
        foreach (Selection selection in old)
        {
            if (selection.Wall is { } wall)
            {
                // Beim Entfernen anderer Stücke kann sich der Name der Platte ändern
                Part? holder = parts.FirstOrDefault(p => p.Divider is { } d && d.Axis == wall.Axis && d.Line == wall.Line && d.Spans.Any(q => q.Cell == wall.Cell));
                if (holder == null) continue;
                WallSpan span = holder.Divider!.Spans.First(q => q.Cell == wall.Cell);
                result.Add(WallPiece(holder, selection.Outside, new Pt((span.From + span.To) / 2, holder.InnerHeight / 2)));
                continue;
            }
            Part? part = parts.FirstOrDefault(p => p.Name == selection.Part && p.Loops.Count > 0);
            if (part == null) continue;
            Selection? found = null;
            if (selection.Kind == SelectionKind.Face) found = Face(part, selection.Outside, selection.At, s);
            else if (selection.Key.StartsWith("Außenecke", StringComparison.Ordinal))
                found = part.EdgeCorners.Select(c => AtCorner(part, c, s, selection.At)).FirstOrDefault(c => c.Key == selection.Key);
            else if (selection.Key.StartsWith("Plattenkante", StringComparison.Ordinal))
                found = Enumerable.Range(0, Shape(part).Count).Select(i => PlateEdge(part, i, selection.At, selection.Probe, parts, s))
                    .FirstOrDefault(e => e.Key == selection.Key);
            else
            {
                var (loop, segment) = NearestSegment(part, selection.Probe);
                found = Edge(part, loop, segment, selection.At, parts, s);
                if (found.Key != selection.Key) found = null;
            }
            if (found != null) result.Add(found);
        }
        return result;
    }

    /// <summary>Scharfe Ecke, an der ein Ausschnitt auf den Plattenrand trifft: die kurze Kante quer durch das Material.</summary>
    private static Selection? SharpCorner(Pt mouse, IReadOnlyList<Part> parts, BoxSettings s, double explode, Projector view, double range)
    {
        Selection? best = null;
        double nearest = range;
        foreach (Part part in parts)
            foreach (EdgeCorner corner in part.EdgeCorners.Where(c => c.Round.Radius == 0))
            {
                Vec3 shift = part.Away * explode, a = Space(part, corner.At, 0) + shift, b = Space(part, corner.At, s.Thickness) + shift;
                Pt from = view.ToScreen(a), to = view.ToScreen(b);
                double f = Along(mouse, from, to), distance = (from + (to - from) * f - mouse).Length;
                if (distance >= nearest || !Measuring.IsVisible(a + (b - a) * f, parts, s.Thickness, explode, view)) continue;
                (best, nearest) = (AtCorner(part, corner, s, corner.At), distance);
            }
        return best;
    }

    // ---- Beschreiben ----

    /// <summary>Außenecke eines Ausschnitts am Plattenrand, scharf oder schon gerundet.</summary>
    private static Selection AtCorner(Part part, EdgeCorner corner, BoxSettings s, Pt at, IReadOnlyList<Pt>? arc = null)
    {
        double t = s.Thickness;
        bool round = corner.Round.Radius > 0;
        string name = Cutout.CornerNames[corner.Corner];
        string state = round ? $"gerundet mit Radius {N(corner.Round.Radius)} mm" : "derzeit scharf";
        MarkedLine[] lines = arc != null
            ? new[] { 0, t }.Select(n => new MarkedLine(part.Away, arc.Select(p => Space(part, p, n)).ToList())).ToArray()
            : new[] { new MarkedLine(part.Away, new[] { Space(part, corner.At, 0), Space(part, corner.At, t) }) };
        return new Selection($"Außenecke {part.Name} {corner.Cutout} {corner.Corner}", round ? SelectionKind.Rounding : SelectionKind.Edge,
            $"Außenecke {name} am Ausschnitt ({part.Name})",
            $"Platte {part.Name}: Außenecke \"{name.Replace(' ', '_')}\", an der die Öffnung auf den Plattenrand trifft, {state}, von: Ausschnitt {s.Cutouts[corner.Cutout].Describe()}{InList(corner.Cutout + 1)}",
            part.Name, true, at, corner.At, lines, lines);
    }

    private static Selection Face(Part part, bool outside, Pt at, BoxSettings s)
    {
        if (part.Divider != null) return WallPiece(part, outside, at);
        string side = outside ? "außen" : "innen";
        if (s.Type == BoxType.Drawer && part.Name == "Unten" && Compartment(s, at) is { } cell)
            return new Selection($"Fläche Unten {side}", SelectionKind.Face, $"Fach {cell}{(outside ? " (Unterseite)" : "")}",
                $"Fach {cell}, {(outside ? "Unterseite" : "Innenseite")} der Platte Unten, {Clicked(at)}", part.Name, outside, at, at,
                Array.Empty<MarkedLine>(), Array.Empty<MarkedLine>());
        return new Selection($"Fläche {part.Name} {side}", SelectionKind.Face, $"Fläche {part.Name} ({side})",
            $"{(outside ? "Außenseite" : "Innenseite")} der Platte {part.Name}, {Clicked(at)}", part.Name, outside, at, at,
            Array.Empty<MarkedLine>(), Array.Empty<MarkedLine>());
    }

    /// <summary>Spalte und Reihe des Fachs an dieser Stelle des Bodens.</summary>
    private static string? Compartment(BoxSettings s, Pt at)
    {
        static int Find((double From, double To)[] spans, double x) => Array.FindIndex(spans, f => x >= f.From && x <= f.To);
        int column = Find(s.Drawer.Spans(GridAxis.Columns, s.DrawerFrame), at.X), row = Find(s.Drawer.Spans(GridAxis.Rows, s.DrawerFrame), at.Y);
        return column < 0 || row < 0 ? null : $"Spalte {column + 1}, Reihe {row + 1}";
    }

    /// <summary>
    /// Stück einer Zwischenwand zwischen zwei Kreuzungen, dieselben Stücke wie in der Draufsicht. Fläche und Kanten zählen gleich,
    /// weil immer die Wand gemeint ist.
    /// </summary>
    private static Selection WallPiece(Part part, bool outside, Pt at)
    {
        Divider d = part.Divider!;
        WallSpan span = d.Spans.OrderBy(q => Math.Max(q.From - at.X, at.X - q.To)).First();
        bool lengthwise = d.Axis == GridAxis.Columns;
        string between = $"zwischen {(lengthwise ? "Spalte" : "Reihe")} {d.Line + 1} und {d.Line + 2}", place = $"{(lengthwise ? "Reihe" : "Spalte")} {span.Cell + 1}";
        return new Selection($"Wand {d.Axis} {d.Line} {span.Cell}", SelectionKind.Wall, $"Wand {between}, {place}",
            $"Zwischenwand {part.Name} {between}, und davon das Stück in {place}", part.Name, outside, at, at, Array.Empty<MarkedLine>(), Array.Empty<MarkedLine>())
        { Wall = new MissingWall(d.Axis, d.Line, span.Cell) };
    }

    private static Selection Edge(Part part, int loopIndex, int segment, Pt at, IReadOnlyList<Part> parts, BoxSettings s)
    {
        if (part.Divider != null) return WallPiece(part, true, at);
        double t = s.Thickness;
        List<Pt> loop = part.AllLoops()[loopIndex];
        Pt a = loop[segment], b = loop[(segment + 1) % loop.Count], middle = (a + b) * 0.5;
        List<Cutout> cutouts = s.Cutouts.ToList();

        Selection Make(SelectionKind kind, string title, string details, IReadOnlyList<Pt> path)
        {
            var lines = new List<MarkedLine>();
            foreach (double n in new[] { 0, t }) lines.Add(new MarkedLine(part.Away, path.Select(p => Space(part, p, n)).ToList()));
            return new Selection($"{part.Name}: {details}", kind, title, $"Platte {part.Name}: {details}, {Clicked(at)}", part.Name, true, at, middle, lines, lines);
        }

        if (loopIndex >= part.Loops.Count)
        {
            CircleHole hole = part.Circles[loopIndex - part.Loops.Count];
            int number = cutouts.FindIndex(c => c.Part == part.Name && c.Shape == CutoutShape.Circle && (new Pt(c.X, c.Y) - hole.Center).Length < Near) + 1;
            string size = $"Ø {N(hole.Radius * 2)} mm";
            return Make(SelectionKind.Rounding, $"Rundes Loch {size} ({part.Name})",
                $"Rand des runden Lochs {size}, Mitte {Point(hole.Center)}{InList(number)}", loop.Append(loop[0]).ToList());
        }

        // Rundungen: beide Enden des Stücks liegen auf demselben Kreis
        bool On(CircleHole c, Pt p) => Math.Abs((p - c.Center).Length - c.Radius) < Near;
        CircleHole? round = part.Rounds.Where(c => On(c, a) && On(c, b)).Cast<CircleHole?>().FirstOrDefault();
        if (round is { } circle)
        {
            // Bogen vom ersten bis zum letzten Punkt auf diesem Kreis
            int count = loop.Count;
            var path = new List<Pt>();
            int start = segment;
            for (int k = 0; k < count && On(circle, loop[(start + count - 1) % count]); k++) start = (start + count - 1) % count;
            for (int k = 0; k <= count; k++)
            {
                Pt p = loop[(start + k) % count];
                if (!On(circle, p)) break;
                path.Add(p);
            }
            if (part.EdgeCorners.FirstOrDefault(c => c.Round.Radius > 0 && (c.Round.Center - circle.Center).Length < Near) is { } rounded)
                return AtCorner(part, rounded, s, at, path);
            Pt toArc = path[path.Count / 2] - circle.Center;
            string radius = $"Radius {N(circle.Radius)} mm";
            var (owner, bounds) = Opening(part, circle.Center, s, inside: true);
            if (owner == null)
                return Make(SelectionKind.Rounding, $"Rundung {Corner(toArc)} ({part.Name})", $"abgerundete Plattenecke {Corner(toArc)}, {radius}", path);

            bool wholeEnd = Math.Min(bounds.X1 - bounds.X0, bounds.Y1 - bounds.Y0) < 2 * circle.Radius + Near;
            string where = wholeEnd ? "Ende " + Side(toArc) : "Ecke " + Corner(toArc);
            return Make(SelectionKind.Rounding, $"Rundung {where} ({part.Name})", $"Rundung, {where}, {radius}, von: {owner}", path);
        }

        var (opening, box) = Opening(part, middle, s, inside: false);
        if (opening != null)
        {
            string side = Math.Abs(middle.Y - box.Y0) < Near ? "unten" : Math.Abs(middle.Y - box.Y1) < Near ? "oben"
                : Math.Abs(middle.X - box.X0) < Near ? "links" : "rechts";
            return Make(SelectionKind.Edge, $"Kante {side} am {(opening[0] == 'L' ? "Loch" : opening[0] == 'S' ? "Schlitz" : "Ausschnitt")} ({part.Name})", $"Kante {side}, {N((b - a).Length)} mm lang, von: {opening}", new[] { a, b });
        }

        IReadOnlyList<Pt> shape = Shape(part);
        int edge = Enumerable.Range(0, shape.Count).OrderBy(i => FromSegment(at, shape[i], shape[(i + 1) % shape.Count])).First();
        return PlateEdge(part, edge, at, middle, parts, s);
    }

    /// <summary>Kante einer Platte, meist zugleich die Verbindung mit der Nachbarplatte.</summary>
    private static Selection PlateEdge(Part part, int edge, Pt at, Pt probe, IReadOnlyList<Part> parts, BoxSettings s)
    {
        double t = s.Thickness;
        IReadOnlyList<Pt> shape = Shape(part);
        Pt a = shape[edge], b = shape[(edge + 1) % shape.Count];
        Vec3 from = Space(part, a, 0), to = Space(part, b, 0);

        // Die Innenkante liegt auch in der Innenfläche der Nachbarplatte
        Part? other = parts.FirstOrDefault(q => q != part && q.Divider == null && Math.Abs(Vec3.Dot(from - q.Origin, q.N)) < 0.01 && Math.Abs(Vec3.Dot(to - q.Origin, q.N)) < 0.01);
        string length = $"innen {N((b - a).Length)} mm lang";
        MarkedLine Line(Part p, Vec3 offset) => new(p.Away, new[] { from + offset, to + offset });

        if (other == null)
        {
            var both = new[] { Line(part, default), Line(part, part.N * t) };
            string side = SideOf(part, edge);
            return new Selection($"Plattenkante {part.Name} {side}", SelectionKind.Edge, $"Kante {side} ({part.Name})",
                $"Außenkante {side} der Platte {part.Name}, {N((b - a).Length)} mm lang, {Clicked(at)}", part.Name, true, at, probe, both, both);
        }

        int own = IndexOf(parts, part), neighbour = IndexOf(parts, other);
        string first = own < neighbour ? part.Name : other.Name, second = own < neighbour ? other.Name : part.Name;
        string sides = $"auf {part.Name} die Kante {SideOf(part, edge)}, auf {other.Name} die Kante {SideOf(other, EdgeAt(other, (from + to) * 0.5))}";
        string open = other.Loops.Count == 0 ? $"; {other.Name} ist offen, die Kante ist dort frei" : "";
        // Außenkante: Schnittlinie der beiden Außenflächen, bei jedem Winkel
        Vec3 corner = (part.N + other.N) * (t / (1 + Vec3.Dot(part.N, other.N)));
        var apart = new List<MarkedLine> { Line(part, part.N * t) };
        if (other.Loops.Count > 0) apart.Add(Line(other, other.N * t));
        return new Selection($"Plattenkante {first} {second}", SelectionKind.Edge, $"Kante {first} / {second}",
            $"Kante zwischen den Platten {first} und {second} ({sides}), {length}{open}, auf {part.Name} {Clicked(at)}",
            part.Name, true, at, probe, other.Loops.Count == 0 ? apart : new[] { Line(part, corner) }, apart);
    }

    /// <summary>Öffnung, an deren Rand (inside: in der) der Punkt liegt, mit Beschreibung.</summary>
    private static (string? Text, RectMm Bounds) Opening(Part part, Pt p, BoxSettings s, bool inside)
    {
        bool Fits(RectMm b)
        {
            if (p.X < b.X0 - Near || p.X > b.X1 + Near || p.Y < b.Y0 - Near || p.Y > b.Y1 + Near) return false;
            return inside || Math.Min(Math.Min(p.X - b.X0, b.X1 - p.X), Math.Min(p.Y - b.Y0, b.Y1 - p.Y)) < Near;
        }
        for (int i = 0; i < s.Cutouts.Count; i++)
        {
            Cutout c = s.Cutouts[i];
            if (c.Part != part.Name || c.Shape != CutoutShape.Rectangle) continue;
            RectMm b = c.Bounds(part.InnerWidth, part.InnerHeight);
            if (Fits(b) && !c.RemovesPlate(part.InnerWidth, part.InnerHeight)) return ("Ausschnitt " + c.Describe() + InList(i + 1), b);
        }
        if (s.Type == BoxType.Pegboard)
            foreach (RectMm b in Pegboard.Slots(s))
                if (Fits(b)) return ($"Loch des festen Rasters, Mitte {Point(new Pt((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2))}", b);
        foreach (RectMm b in part.JointHoles)
            if (Fits(b)) return ("Schlitz für die Zinken einer Zwischenwand", b);
        return (null, default);
    }

    private static string InList(int number) => number > 0 ? $" (Nr. {number} in der Liste ausschnitte)" : "";
    private static string Clicked(Pt p) => "angeklickt bei " + Point(p);
    private static string Point(Pt p) => $"{N(Math.Round(p.X, 1))} mm von links, {N(Math.Round(p.Y, 1))} mm von unten";
    private static string N(double v) => v.ToString("0.##", German);

    // ---- Geometrie ----

    private static IReadOnlyList<Pt> Shape(Part p) => p.InnerShape ??
        new Pt[] { new(0, 0), new(p.InnerWidth, 0), new(p.InnerWidth, p.InnerHeight), new(0, p.InnerHeight) };

    private static string SideOf(Part part, int edge)
    {
        if (edge == part.SlopeEdge) return "an der Schräge";
        IReadOnlyList<Pt> shape = Shape(part);
        Pt d = shape[(edge + 1) % shape.Count] - shape[edge];
        return Side(new Pt(d.Y, -d.X)); // das Material liegt links, außen ist rechts
    }

    private static string Side(Pt d) => Math.Abs(d.Y) >= Math.Abs(d.X) ? (d.Y > 0 ? "oben" : "unten") : d.X > 0 ? "rechts" : "links";
    private static string Corner(Pt d) => (d.Y > 0 ? "oben " : "unten ") + (d.X > 0 ? "rechts" : "links");

    private static int EdgeAt(Part part, Vec3 point)
    {
        Vec3 local = point - part.Origin;
        var p = new Pt(Vec3.Dot(local, part.U), Vec3.Dot(local, part.V));
        IReadOnlyList<Pt> shape = Shape(part);
        return Enumerable.Range(0, shape.Count).OrderBy(i => FromSegment(p, shape[i], shape[(i + 1) % shape.Count])).First();
    }

    private static (int Loop, int Segment) NearestSegment(Part part, Pt p)
    {
        List<List<Pt>> loops = part.AllLoops();
        (int, int) best = (0, 0);
        double nearest = double.MaxValue;
        for (int l = 0; l < loops.Count; l++)
            for (int i = 0; i < loops[l].Count; i++)
            {
                double d = FromSegment(p, loops[l][i], loops[l][(i + 1) % loops[l].Count]);
                if (d < nearest) (best, nearest) = ((l, i), d);
            }
        return best;
    }

    private static int IndexOf(IReadOnlyList<Part> parts, Part part)
    {
        for (int i = 0; i < parts.Count; i++)
            if (ReferenceEquals(parts[i], part)) return i;
        return -1;
    }

    private static double FromSegment(Pt p, Pt a, Pt b) => (a + (b - a) * Along(p, a, b) - p).Length;

    private static double Along(Pt p, Pt a, Pt b)
    {
        Pt d = b - a, v = p - a;
        double square = d.X * d.X + d.Y * d.Y;
        return square < 1e-12 ? 0 : Math.Clamp((v.X * d.X + v.Y * d.Y) / square, 0, 1);
    }

    private static Vec3 Space(Part p, Pt uv, double n) => p.Origin + p.U * uv.X + p.V * uv.Y + p.N * n;
}
