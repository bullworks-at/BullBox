using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

/// <summary>Wandstück einer Zwischenwand: Feld der anderen Richtung (ab 0) und sein Bereich entlang der Wand.</summary>
public sealed record WallSpan(int Cell, double From, double To);

/// <summary>Was eine Zwischenwand trennt: die Felder Line und Line + 1 (ab 0) in Richtung Axis.</summary>
public sealed record Divider(GridAxis Axis, int Line, IReadOnlyList<WallSpan> Spans);

/// <summary>
/// Schubladen-Organizer: oben offene Kiste aus Vorne, Hinten, Links, Rechts und Unten mit Zwischenwänden.
/// Die Zwischenwände stecken mit Zinken im Boden und in den Außenwänden. Endet eine Zwischenwand an einer anderen, steckt sie auch dort mit
/// Zinken. An einer Kreuzung behält die Längswand die untere und die Querwand die obere Hälfte, siehe DrawerJoints.
/// </summary>
public static class DrawerBox
{
    public static readonly string[] PartNames = { "Vorne", "Hinten", "Links", "Rechts", "Unten" };

    /// <summary>Die Kiste ohne Zwischenwände: eine geschlossene Kiste, der oben die Platte fehlt.</summary>
    private static readonly Cutout OpenTop = new("Oben", CutoutShape.Rectangle, 0, 0, null, null);

    public static List<Part> Build(BoxSettings s)
    {
        var slots = PartNames.ToDictionary(name => name, _ => new List<RectMm>());
        List<Part> dividers = Dividers(s, slots);

        BoxSettings shell = s.Clone();
        shell.Cutouts = s.Cutouts.Append(OpenTop).ToList();
        var parts = ClosedBox.Build(shell, slots).Where(p => p.Name != "Oben")
            .Select(p => p with { JointHoles = slots[p.Name] }).ToList();
        parts.AddRange(dividers);
        return parts;
    }

    private static List<Part> Dividers(BoxSettings s, Dictionary<string, List<RectMm>> slots)
    {
        DrawerLayout layout = s.Drawer;
        GridFrame frame = s.DrawerFrame;
        double t = s.Thickness, width = s.InnerWidth, depth = s.InnerDepth;
        // Offene Seiten wie bei den Außenwänden: bei Außenmaßen bis außen, bei Innenmaßen bis zum Innenmaß
        double Beyond(string side) => s.IsOpen(side) && s.IsOutside(side) ? t : 0;
        double top = s.InnerHeight + Beyond("Oben"), bottom = -Beyond("Unten"), middle = (top + bottom) / 2;
        double play = s.Play * t / 2, tip = t * (1 + s.ExtraLength) + s.SandLength;
        double web = Math.Max(1, t / 2);
        // Schlitze brauchen auch bei kleinem Randabstand Material bis zur nächsten Kante
        BoxSettings spacing = s.Clone();
        spacing.SurroundingSpaces = Math.Max(s.SurroundingSpaces, 2 / s.Space);

        // Schlitz in einer Außenplatte, falls dort noch Material ist; der Zinken dazu entfällt sonst ebenfalls
        bool Slot(string part, double u0, double v0, double u1, double v1)
        {
            var (w, h) = s.PartSize(part);
            if (s.IsOpen(part)) return false;
            foreach (Cutout c in s.Cutouts.Where(c => c.Part == part))
            {
                RectMm b = c.Bounds(w, h);
                if (b.X0 < u1 + web && b.X1 > u0 - web && b.Y0 < v1 + web && b.Y1 > v0 - web) return false;
            }
            slots[part].Add(new RectMm(u0 - play, v0 - play, u1 + play, v1 + play));
            return true;
        }

        var joints = new DrawerJoints(layout, frame);
        var parts = new List<Part>();
        foreach (GridAxis axis in new[] { GridAxis.Columns, GridAxis.Rows })
        {
            bool lengthwise = axis == GridAxis.Columns;
            var lines = layout.Spans(axis, frame);
            GridAxis other = lengthwise ? GridAxis.Rows : GridAxis.Columns;
            var cells = layout.Spans(other, frame);
            string word = lengthwise ? "Längs" : "Quer";
            string low = lengthwise ? "Hinten" : "Links", high = lengthwise ? "Vorne" : "Rechts";
            double whole = lengthwise ? depth : width;

            for (int line = 0; line < lines.Length - 1; line++)
            {
                List<DrawerJoints.Wall> runs = joints.Walls.Where(w => w.Axis == axis && w.Line == line).ToList();
                double at = lines[line].To; // die Wand reicht von at bis at + t
                for (int k = 0; k < runs.Count; k++)
                {
                    var (_, _, first, last) = runs[k];
                    string name = $"{word} {line + 1}" + (runs.Count > 1 ? (char)('a' + k) : "");

                    // Verbindung mit der Wand hinter Feld i. Diese Wand reicht bis zu deren anderer Seite, außer sie endet dort mit Zinken
                    WallJoint ending = lengthwise ? WallJoint.LengthwiseEnds : WallJoint.CrosswiseEnds;
                    WallJoint Joint(int i) => joints.At(axis, line, i);
                    bool Meets(int i) => Joint(i) != WallJoint.None && Joint(i) != ending;
                    double from = first == 0 ? -Beyond(low) : cells[first].From - (Meets(first - 1) ? t : 0);
                    double to = last == cells.Length - 1 ? whole + Beyond(high) : cells[last].To + (Meets(last) ? t : 0);

                    var added = new List<RectMm>();
                    var removed = new List<RectMm>();
                    for (int i = first - 1; i <= last; i++)
                    {
                        if (i < 0 || i >= cells.Length - 1 || Joint(i) == WallJoint.None) continue;
                        if (Joint(i) == ending)
                        {
                            // Innen wird nicht geschliffen, die Zinken schließen genau mit der anderen Wand ab
                            foreach (var (low1, high1) in ClosedBox.FingerPositions(top, spacing))
                                added.Add(i == last ? new RectMm(to - from, low1, to - from + t, high1) : new RectMm(-t, low1, 0, high1));
                            continue;
                        }
                        double a = cells[i].To - from - play, b = cells[i].To + t - from + play;
                        // Am Ende der Wand bis über den Rand schneiden
                        if (i == first - 1) a = -t;
                        if (i == last) b = to - from + t;
                        if (Joint(i) != WallJoint.Halved)
                            foreach (var (low1, high1) in ClosedBox.FingerPositions(top, spacing)) removed.Add(new RectMm(a, low1 - play, b, high1 + play));
                        else removed.Add(lengthwise ? new RectMm(a, middle, b, top + t) : new RectMm(a, bottom - 2 * tip, b, middle));
                    }

                    // Zinken in den Boden: je Fach verteilt, damit an den Kreuzungen keine liegen
                    for (int i = first; i <= last; i++)
                        foreach (var (a, b) in ClosedBox.FingerPositions(cells[i].To - cells[i].From, spacing))
                        {
                            double c0 = cells[i].From + a, c1 = cells[i].From + b;
                            bool ok = lengthwise ? Slot("Unten", at, c0, at + t, c1) : Slot("Unten", c0, at, c1, at + t);
                            if (ok) added.Add(new RectMm(c0 - from, -tip, c1 - from, 0));
                        }

                    // Zinken in die Außenwände
                    foreach (var (a, b) in ClosedBox.FingerPositions(top, spacing))
                    {
                        // Von außen gesehen: Hinten und Links laufen andersherum als die Spalten und Reihen
                        if (first == 0 && (lengthwise ? Slot("Hinten", width - at - t, a, width - at, b) : Slot("Links", at, a, at + t, b)))
                            added.Add(new RectMm(-tip, a, 0, b));
                        if (last == cells.Length - 1 && (lengthwise ? Slot("Vorne", at, a, at + t, b) : Slot("Rechts", depth - at - t, a, depth - at, b)))
                            added.Add(new RectMm(to - from, a, to - from + tip, b));
                    }

                    var outline = new List<Pt> { new(0, bottom), new(to - from, bottom), new(to - from, top), new(0, top) };
                    List<List<Pt>> loops = Polygon.Combine(outline, added, removed);
                    // Reihen zählen von hinten, die Wände werden deshalb von hinten bzw. von links gemessen
                    Vec3 up = new(0, 0, 1);
                    parts.Add(new Part(name, loops, new List<CircleHole>(), new List<CircleHole>(), to - from, top,
                        lengthwise ? new Vec3(at + t, depth - from, 0) : new Vec3(from, depth - at, 0),
                        lengthwise ? new Vec3(0, -1, 0) : new Vec3(1, 0, 0), up,
                        lengthwise ? new Vec3(-1, 0, 0) : new Vec3(0, -1, 0), new bool[4])
                    {
                        // Beim Auseinanderziehen gehen erst die Längswände nach oben heraus, darüber die Querwände
                        Away = up * (lengthwise ? 1 : 2.2),
                        Divider = new Divider(axis, line, Enumerable.Range(first, last - first + 1)
                            .Select(i => new WallSpan(i, cells[i].From - from, cells[i].To - from)).ToList()),
                    });
                }
            }
        }
        return parts;
    }
}
