using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

/// <summary>
/// Lochplatte im Raster von IKEA SKÅDIS: senkrechte Langlöcher 5 × 15 mm. In einer Reihe liegen sie 40 mm auseinander,
/// jede zweite Reihe ist um 20 mm versetzt, die Reihen folgen alle 20 mm. Die vier Ränder
/// (Lochmitte bis Kante) sind einstellbar, üblich sind 20 mm; oben sind 30 mm voreingestellt, weil die 37 cm hohe Platte im
/// Raster nicht aufgeht. Reihen und Spalten sind immer ungerade, dann sind alle vier
/// Ecken gleich und das Raster läuft über angrenzende Platten weiter.
/// </summary>
public static class Pegboard
{
    public const string PartName = "Platte";
    public const double Pitch = 20, SlotWidth = 5, SlotHeight = 15, OriginalThickness = 5;
    public const int MaxCount = 59;

    /// <summary>Steg, der zwischen einem Loch und einem Ausschnitt mindestens stehen bleibt; sonst entfällt das Loch.</summary>
    private const double Web = 3;

    public static bool IsValidCount(double count) => count >= 1 && count <= MaxCount && count % 2 == 1;

    /// <summary>Nächste erlaubte Zahl von Reihen oder Spalten; gerade Zahlen werden um eins erhöht.</summary>
    public static double NextOdd(double count) =>
        double.IsFinite(count) ? Math.Clamp(2 * Math.Floor(count / 2) + 1, 1, MaxCount) : 1;

    /// <summary>Plattenbreite oder -höhe aus der Zahl der Spalten oder Reihen und den beiden Rändern.</summary>
    public static double Size(double count, double margin, double otherMargin) => (count - 1) * Pitch + margin + otherMargin;

    public static List<Part> Build(BoxSettings s)
    {
        double w = s.InnerWidth, h = s.InnerHeight, r = s.CornerRadius;
        var slots = Slots(s);
        var corners = new List<(Pt, double)>();
        var rounds = new List<CircleHole>();
        const double end = SlotWidth / 2;
        foreach (RectMm b in slots)
        {
            foreach (double x in new[] { b.X0, b.X1 })
                foreach (double y in new[] { b.Y0, b.Y1 }) corners.Add((new Pt(x, y), end));
            rounds.Add(new CircleHole(new Pt(b.X0 + end, b.Y0 + end), end));
            rounds.Add(new CircleHole(new Pt(b.X0 + end, b.Y1 - end), end));
        }

        var outline = new List<Pt> { new(0, 0), new(w, 0), new(w, h), new(0, h) };
        return new List<Part>
        {
            ClosedBox.MakePart(PartName, outline, new List<RectMm>(), slots, w, h, new Vec3(0, 0, 0),
                new Vec3(1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, -1, 0), new bool[4], s, freeShape: false, corners, rounds, r),
        };
    }

    /// <summary>Alle Löcher von links oben an. Wie beim Original bleibt die Ecke leer, die äußerste Reihe beginnt mit der zweiten Spalte. Löcher, denen ein Ausschnitt zu nahe kommt, entfallen.</summary>
    public static List<RectMm> Slots(BoxSettings s)
    {
        RectMm[] cutouts = s.Cutouts.Select(c => c.Bounds(s.InnerWidth, s.InnerHeight)).ToArray();
        var result = new List<RectMm>();
        for (int row = 0; row < (int)s.Rows; row++)
            for (int column = 1 - row % 2; column < (int)s.Columns; column += 2)
            {
                double x = s.LeftMargin + column * Pitch, y = s.BottomMargin + (s.Rows - 1 - row) * Pitch;
                var b = new RectMm(x - SlotWidth / 2, y - SlotHeight / 2, x + SlotWidth / 2, y + SlotHeight / 2);
                if (!cutouts.Any(c => c.X0 < b.X1 + Web && c.X1 > b.X0 - Web && c.Y0 < b.Y1 + Web && c.Y1 > b.Y0 - Web)) result.Add(b);
            }
        return result;
    }

    /// <summary>Name der IKEA-Platte mit diesen Maßen, sonst null.</summary>
    public static string? OriginalSize(BoxSettings s) => (s.InnerWidth, s.InnerHeight) switch
    {
        (360, 560) => "36 × 56 cm", (560, 560) => "56 × 56 cm", (760, 560) => "76 × 56 cm", (560, 370) => "56 × 37 cm", _ => null,
    };
}
