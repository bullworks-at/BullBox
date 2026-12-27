using System;
using System.Globalization;

namespace BullBox.Core;

public enum CutoutShape { Rectangle, Circle }

/// <summary>
/// Öffnung in einer Platte, von außen gesehen und ab den Innenkanten der Box gemessen.
/// Rechteck: X/Y ist die Ecke links unten; Width oder Height null bedeutet "über die ganze Platte".
/// Radius rundet die Ecken ab, die nicht am Plattenrand liegen; halbe Schmalseite ergibt ein Langloch.
/// TrimFingers gilt, wenn die Öffnung bis an den Rand reicht: true schneidet die Zinken der Nachbarplatten dort ab,
/// false füllt sie zu einer durchgehenden Kante auf.
/// Kreis: X/Y ist die Mitte, Width der Durchmesser.
/// </summary>
public sealed record Cutout(string Part, CutoutShape Shape, double X, double Y, double? Width, double? Height,
                            double Radius = 0, bool TrimFingers = false)
{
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
        string place = (Width == null ? "" : $", {N(X)} mm von links") + (Height == null ? "" : $", {N(Y)} mm von unten");
        return $"{Part}: {size}{place}{(TrimFingers ? ", Nachbarzinken abgeschnitten" : "")}";
    }

    /// <summary>Prüft die Lage auf der Platte. Liefert null, wenn alles passt.</summary>
    public string? Validate(double innerWidth, double innerHeight, double thickness)
    {
        foreach (double v in new[] { X, Y, Width ?? 1, Height ?? 1, Radius })
            if (!double.IsFinite(v)) return "Ein Ausschnitt enthält keine gültige Zahl.";

        RectMm b = Bounds(innerWidth, innerHeight);
        if (b.X1 - b.X0 < 1 || b.Y1 - b.Y0 < 1) return $"Ausschnitt zu klein (unter 1 mm) – {Describe()}";

        if (Radius < 0 || Radius > Math.Min(b.X1 - b.X0, b.Y1 - b.Y0) / 2 + 1e-6)
            return $"Der Eckenradius darf höchstens die halbe Schmalseite sein – {Describe()}";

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
