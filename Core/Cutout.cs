using System;
using System.Globalization;
using System.Text.Json.Serialization;

namespace BullBox.Core;

public enum CutoutShape { Rectangle, Circle }

/// <summary>
/// Öffnung in einer Platte, von außen gesehen und ab den Innenkanten der Box gemessen.
/// Rechteck: X/Y ist die Ecke links unten; Width oder Height null bedeutet "über die ganze Platte".
/// Radius rundet die Ecken ab, die nicht am Plattenrand liegen; halbe Schmalseite ergibt ein Langloch.
/// TrimFingers gilt, wenn die Öffnung bis an den Rand reicht: true schneidet die Zinken der Nachbarplatten dort ab,
/// false füllt sie zu einer durchgehenden Kante auf.
/// Edge…: Reicht die Öffnung an einer Seite bis zum Plattenrand, entstehen dort zwei Außenecken; diese Radien runden sie einzeln ab.
/// Kreis: X/Y ist die Mitte, Width der Durchmesser.
/// </summary>
public sealed record Cutout(string Part, CutoutShape Shape, double X, double Y, double? Width, double? Height,
                            double Radius = 0, bool TrimFingers = false,
                            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EdgeBottomLeft = 0,
                            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EdgeBottomRight = 0,
                            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EdgeTopRight = 0,
                            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EdgeTopLeft = 0)
{
    /// <summary>Ecken des Rechtecks in der Reihenfolge der Edge…-Radien.</summary>
    public static readonly string[] CornerNames = { "unten links", "unten rechts", "oben rechts", "oben links" };

    public double EdgeRadius(int corner) => corner switch { 0 => EdgeBottomLeft, 1 => EdgeBottomRight, 2 => EdgeTopRight, _ => EdgeTopLeft };

    public Cutout WithEdgeRadius(int corner, double radius) => corner switch
    {
        0 => this with { EdgeBottomLeft = radius }, 1 => this with { EdgeBottomRight = radius },
        2 => this with { EdgeTopRight = radius }, _ => this with { EdgeTopLeft = radius },
    };

    /// <summary>
    /// Trifft die Öffnung an dieser Ecke auf den Plattenrand? Dann liegt genau eine der beiden Seiten, die sich dort treffen, am Rand.
    /// </summary>
    public bool IsEdgeCorner(int corner, double innerWidth, double innerHeight)
    {
        if (Shape == CutoutShape.Circle) return false;
        bool[] touches = ClosedBox.Touches(Bounds(innerWidth, innerHeight), innerWidth, innerHeight);
        return touches[corner is 0 or 1 ? 0 : 2] != touches[corner is 1 or 2 ? 1 : 3];
    }

    public static readonly string[] PartNames = { "Vorne", "Hinten", "Links", "Rechts", "Oben", "Unten" };
    public static readonly string[] SlantedPartNames = { "Vorne", "Hinten", "Links", "Rechts", "Schräge", "Oben", "Unten" };

    /// <summary>Umschließendes Rechteck auf einer Platte mit den angegebenen Innenmaßen.</summary>
    public RectMm Bounds(double innerWidth, double innerHeight)
    {
        if (Shape == CutoutShape.Circle)
        {
            double r = (Width ?? 0) / 2;
            return new RectMm(X - r, Y - r, X + r, Y + r);
        }
        double x0 = Width == null ? 0 : X, y0 = Height == null ? 0 : Y;
        return new RectMm(x0, y0, x0 + (Width ?? innerWidth), y0 + (Height ?? innerHeight));
    }

    /// <summary>Nimmt der Ausschnitt die ganze Platte weg?</summary>
    public bool RemovesPlate(double innerWidth, double innerHeight)
    {
        if (Shape == CutoutShape.Circle) return false;
        RectMm b = Bounds(innerWidth, innerHeight);
        return b.X0 < 1e-6 && b.Y0 < 1e-6 && b.X1 > innerWidth - 1e-6 && b.Y1 > innerHeight - 1e-6;
    }

    /// <summary>Reicht die Öffnung bis an den Rand, ohne die Platte ganz zu entfernen? Nur dann betrifft sie die Zinken der Nachbarn.</summary>
    public bool AffectsNeighbours(double innerWidth, double innerHeight)
    {
        if (Shape == CutoutShape.Circle || RemovesPlate(innerWidth, innerHeight)) return false;
        RectMm b = Bounds(innerWidth, innerHeight);
        return b.X0 < 1e-6 || b.Y0 < 1e-6 || b.X1 > innerWidth - 1e-6 || b.Y1 > innerHeight - 1e-6;
    }

    public string Describe()
    {
        string N(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("de-AT"));
        if (Shape == CutoutShape.Circle)
            return $"{Part}: Loch Ø {N(Width ?? 0)} mm, Mitte {N(X)} / {N(Y)} mm";
        if (Width == null && Height == null) return $"{Part}: offen (Platte entfällt)";
        string size = (Width == null ? "ganze Breite" : N(Width.Value) + " mm breit") + ", " +
                      (Height == null ? "ganze Höhe" : N(Height.Value) + " mm hoch");
        if (Radius > 0) size += $", Eckenradius {N(Radius)} mm";
        for (int i = 0; i < 4; i++)
            if (EdgeRadius(i) > 0) size += $", Außenecke {CornerNames[i]} mit Radius {N(EdgeRadius(i))} mm";
        string place = (Width == null ? "" : $", {N(X)} mm von links") + (Height == null ? "" : $", {N(Y)} mm von unten");
        return $"{Part}: {size}{place}{(TrimFingers ? ", Nachbarzinken abgeschnitten" : "")}";
    }

    /// <summary>Prüft die Lage auf der Platte. Liefert null, wenn alles passt.</summary>
    public string? Validate(double innerWidth, double innerHeight, double thickness)
    {
        foreach (double v in new[] { X, Y, Width ?? 1, Height ?? 1, Radius, EdgeBottomLeft, EdgeBottomRight, EdgeTopRight, EdgeTopLeft })
            if (!double.IsFinite(v)) return "Ein Ausschnitt enthält keine gültige Zahl.";

        RectMm b = Bounds(innerWidth, innerHeight);
        if (b.X1 - b.X0 < 1 || b.Y1 - b.Y0 < 1) return $"Ausschnitt zu klein (unter 1 mm) – {Describe()}";

        if (Radius < 0 || Radius > Math.Min(b.X1 - b.X0, b.Y1 - b.Y0) / 2 + 1e-6)
            return $"Der Eckenradius darf höchstens die halbe Schmalseite sein – {Describe()}";

        for (int i = 0; i < 4; i++)
        {
            double radius = EdgeRadius(i);
            if (radius == 0) continue;
            if (radius < 0) return $"Ein Radius kann nicht negativ sein – {Describe()}";
            if (!IsEdgeCorner(i, innerWidth, innerHeight))
                return $"Die Ecke {CornerNames[i]} trifft nicht auf den Plattenrand, dort gilt der Eckenradius – {Describe()}";
            // Die Seite, die von dieser Ecke in die Platte läuft; am anderen Ende braucht der Eckenradius seinen Platz
            bool upwards = ClosedBox.Touches(b, innerWidth, innerHeight)[i is 0 or 1 ? 0 : 2];
            double side = upwards ? b.Y1 - b.Y0 : b.X1 - b.X0;
            if (radius > side - Radius + 1e-6)
                return string.Format(CultureInfo.GetCultureInfo("de-AT"), "Für die Außenecke {0} sind höchstens {1:0.##} mm Radius möglich – {2}", CornerNames[i], Math.Max(0, side - Radius), Describe());
        }

        double[] gaps = { b.X0, b.Y0, innerWidth - b.X1, innerHeight - b.Y1 };
        foreach (double gap in gaps)
        {
            if (gap < -1e-6) return $"Ausschnitt ragt über die Platte hinaus – {Describe()}";
            bool touches = gap < 1e-6;
            if (touches && Shape == CutoutShape.Circle)
                return $"Ein rundes Loch braucht Abstand zum Rand – {Describe()}";
            if (!touches && gap < thickness - 1e-6)
                return string.Format(CultureInfo.GetCultureInfo("de-AT"),
                    "Neben dem Ausschnitt bleiben weniger als {0:0.##} mm stehen, das bricht leicht – {1}", thickness, Describe());
        }
        return null;
    }
}
