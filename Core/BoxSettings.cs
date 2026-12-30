using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace BullBox.Core;

/// <summary>Verhalten des Schnitts in Innenecken.</summary>
public enum InnerCorner
{
    /// <summary>Scharfe Ecke auf der Schnittlinie.</summary>
    Corner,
    /// <summary>Kurzer Überschnitt, damit die Ecke trotz rundem Strahl frei wird.</summary>
    Overcut,
}

/// <summary>Bedeutung eines Maßes beim Schubladen-Organizer.</summary>
public enum SizeMode
{
    /// <summary>Innenmaß, bleibt fest.</summary>
    Inner,
    /// <summary>Außenmaß, bleibt fest.</summary>
    Outer,
    /// <summary>Richtwert für die Summe der Fächer; die Wände kommen dazu, die Größe folgt den Fächern. Nicht für die Höhe.</summary>
    Variable,
}

/// <summary>Alle Werte, aus denen eine Box berechnet wird. Vielfache beziehen sich auf die Materialstärke.</summary>
public sealed class BoxSettings
{
    // Maße: starten immer mit den Entwicklungswerten und werden nicht gespeichert.
    [JsonIgnore] public BoxType Type { get; set; }
    [JsonIgnore] public double Width { get; set; } = 112;
    [JsonIgnore] public double Depth { get; set; } = 56;
    [JsonIgnore] public double Height { get; set; } = 310;
    [JsonIgnore] public bool Outside { get; set; }

    // Nur für die Kiste mit Schräge: Höhe der Vorderwand und Tiefe des Deckels, gemessen wie die übrigen Maße
    [JsonIgnore] public double FrontHeight { get; set; } = 35;
    [JsonIgnore] public double TopDepth { get; set; } = 45;

    /// <summary>
    /// Alle Zinken stehen außen etwas über und werden nach dem Kleben bündig geschliffen. An den Knickkanten der Schräge
    /// füllen sie dann den ganzen Keil; bündige Zinken lassen dort außen einen schmalen Spalt.
    /// </summary>
    [JsonIgnore] public bool SandFingers { get; set; }

    /// <summary>Zugabe zum Abschleifen in mm.</summary>
    public const double SandAllowance = 0.3;
    [JsonIgnore] public double SandLength => SandFingers ? SandAllowance : 0;

    // Nur für die Lochplatte: Reihen und Spalten der Löcher (ganze Zahlen) und Radius der Plattenecken
    [JsonIgnore] public double Columns { get; set; } = 27;
    [JsonIgnore] public double Rows { get; set; } = 17;
    [JsonIgnore] public double CornerRadius { get; set; } = 10;

    // Ränder der Lochplatte, jeweils von der Mitte der äußersten Löcher bis zur Kante
    [JsonIgnore] public double TopMargin { get; set; } = 30;
    [JsonIgnore] public double BottomMargin { get; set; } = 20;
    [JsonIgnore] public double LeftMargin { get; set; } = 20;
    [JsonIgnore] public double RightMargin { get; set; } = 20;

    // Nur für den Schubladen-Organizer: Aufteilung in Fächer, und wie jedes Maß gemeint ist. Outside gilt hier nicht
    [JsonIgnore] public DrawerLayout Drawer { get; set; } = DrawerLayout.Equal(3, 2);
    [JsonIgnore] public SizeMode WidthMode { get; set; } = SizeMode.Outer;
    [JsonIgnore] public SizeMode DepthMode { get; set; } = SizeMode.Outer;
    [JsonIgnore] public SizeMode HeightMode { get; set; } = SizeMode.Outer;

    [JsonIgnore] public GridFrame DrawerFrame => new(
        Width - (WidthMode == SizeMode.Outer ? 2 * Thickness : 0), Depth - (DepthMode == SizeMode.Outer ? 2 * Thickness : 0),
        WidthMode == SizeMode.Variable, DepthMode == SizeMode.Variable, Thickness);

    /// <summary>
    /// Ändert, wie Breite oder Tiefe gemeint ist. Haben alle Fächer in dieser Richtung feste Maße, übernimmt ein fixes Maß die Größe,
    /// die sie zusammen brauchen, sonst ginge die Rechnung nicht auf.
    /// </summary>
    public void SetSizeMode(GridAxis axis, SizeMode mode)
    {
        double inner = Drawer.Spans(axis, DrawerFrame)[^1].To;
        bool adopt = mode != SizeMode.Variable && !Drawer.Sizes(axis).Contains(null);
        double size = inner + (mode == SizeMode.Outer ? 2 * Thickness : 0);
        if (axis == GridAxis.Columns)
        {
            WidthMode = mode;
            if (adopt) Width = size;
        }
        else
        {
            DepthMode = mode;
            if (adopt) Depth = size;
        }
    }

    /// <summary>Ist das Maß quer zu dieser Platte außen gemessen? Davon hängt ab, wie weit die Box an einer offenen Seite reicht.</summary>
    public bool IsOutside(string part) => Type != BoxType.Drawer ? Outside : SizeMode.Outer == part switch
    {
        "Links" or "Rechts" => WidthMode, "Vorne" or "Hinten" => DepthMode, _ => HeightMode,
    };

    /// <summary>Öffnungen in den Platten. Die Liste wird immer als Ganzes ersetzt, nie verändert.</summary>
    [JsonIgnore] public IReadOnlyList<Cutout> Cutouts { get; set; } = Array.Empty<Cutout>();

    // Standardeinstellungen
    public double Thickness { get; set; } = 3;
    public double Burn { get; set; } = 0.1;
    public bool Labels { get; set; } = true;
    public double Reference { get; set; } = 100;
    public double Tabs { get; set; }
    public InnerCorner InnerCorners { get; set; } = InnerCorner.Overcut;

    // Fingerzinken
    public double Finger { get; set; } = 2;
    public double Space { get; set; } = 2;
    public double SurroundingSpaces { get; set; } = 2;
    public double Play { get; set; }
    public double ExtraLength { get; set; }

    [JsonIgnore] public double InnerWidth => Type == BoxType.Drawer ? Drawer.InnerSize(GridAxis.Columns, DrawerFrame) : Type == BoxType.Pegboard ? Pegboard.Size(Columns, LeftMargin, RightMargin) : Outside ? Width - 2 * Thickness : Width;
    [JsonIgnore] public double InnerDepth => Type == BoxType.Drawer ? Drawer.InnerSize(GridAxis.Rows, DrawerFrame) : Type == BoxType.Pegboard ? 0 : Outside ? Depth - 2 * Thickness : Depth;
    [JsonIgnore] public double InnerHeight => Type == BoxType.Pegboard ? Pegboard.Size(Rows, TopMargin, BottomMargin) : IsOutside("Oben") ? Height - 2 * Thickness : Height;

    /// <summary>Steigung der Schräge gegen die Waagrechte. Innen- und Außenkontur sind parallel, der Winkel ist also derselbe.</summary>
    [JsonIgnore] public double SlopeAngle => Math.Atan2(Height - FrontHeight, Depth - TopDepth);

    // Die äußere Knickkante liegt um die halbe Gehrung weiter als die innere
    [JsonIgnore] public double InnerFrontHeight => Outside
        ? FrontHeight - Thickness * (1 + Math.Tan((Math.PI / 2 - SlopeAngle) / 2)) : FrontHeight;
    [JsonIgnore] public double InnerTopDepth => Outside ? TopDepth - Thickness * (1 + Math.Tan(SlopeAngle / 2)) : TopDepth;
    [JsonIgnore] public double SlopeLength => new Pt(InnerDepth - InnerTopDepth, InnerHeight - InnerFrontHeight).Length;

    // Tiefe der Aussparungen an den Knickkanten der Schräge, unten zur Vorderwand und oben zum Deckel
    [JsonIgnore] public double FrontJointDepth => JointDepth(Math.PI / 2 - SlopeAngle);
    [JsonIgnore] public double TopJointDepth => JointDepth(SlopeAngle);

    /// <summary>Länge der Zinken an einer Kante, an der zwei Platten um den Winkel bend abknicken.</summary>
    public double JointLength(double bend) => SandFingers ? Thickness / Math.Sin(bend) : Thickness * Math.Tan(bend / 2);

    /// <summary>So weit muss die Nachbarplatte zwischen ihren Zinken dafür zurückweichen.</summary>
    private double JointDepth(double bend) => JointLength(bend) * Math.Cos(bend);

    /// <summary>Namen der Platten dieses Boxentyps.</summary>
    [JsonIgnore] public IReadOnlyList<string> PartNames => Type switch
    {
        BoxType.Slanted => Cutout.SlantedPartNames,
        BoxType.Pegboard => new[] { Pegboard.PartName },
        BoxType.Drawer => DrawerBox.PartNames,
        _ => Cutout.PartNames,
    };

    /// <summary>Maße für Dateinamen und Listen.</summary>
    public string SizeText(IFormatProvider culture, string times) => Type == BoxType.Drawer
        ? string.Format(culture, "{0:0.##}{3}{1:0.##}{3}{2:0.##}", RealSize(InnerWidth, "Links", "Rechts").Outer,
            RealSize(InnerDepth, "Vorne", "Hinten").Outer, RealSize(InnerHeight, "Unten", "Oben").Outer, times)
        : Type == BoxType.Pegboard
        ? string.Format(culture, "{0:0.##}{2}{1:0.##}", InnerWidth, InnerHeight, times)
        : string.Format(culture, "{0:0.##}{3}{1:0.##}{3}{2:0.##}", Width, Depth, Height, times);

    /// <summary>Betrifft der Ausschnitt die Zinken von Nachbarplatten?</summary>
    public bool AffectsNeighbours(Cutout cutout)
    {
        var (w, h) = PartSize(cutout.Part);
        return Type != BoxType.Pegboard && cutout.AffectsNeighbours(w, h);
    }

    /// <summary>Neue Box dieses Typs mit den Voreinstellungen für Material und Zinken.</summary>
    public BoxSettings NewBox(BoxType type)
    {
        BoxSettings box = AsDefaults();
        box.Type = type;
        if (type == BoxType.Slanted) (box.Width, box.Depth, box.Height, box.SandFingers) = (120, 100, 100, true);
        if (type == BoxType.Drawer) (box.Width, box.Depth, box.Height) = (300, 200, 50);
        if (type == BoxType.Pegboard)
        {
            // Das Zubehör passt nur bei 5 mm Stärke, und zwischen den Löchern ist kein Platz für eine Beschriftung
            box.Thickness = Pegboard.OriginalThickness;
            box.Labels = false;
        }
        return box;
    }

    /// <summary>Innenmaße einer Platte (Breite, Höhe) in ihrer Ansicht von außen.</summary>
    public (double Width, double Height) PartSize(string part) => part switch
    {
        Pegboard.PartName => (InnerWidth, InnerHeight),
        "Vorne" when Type == BoxType.Slanted => (InnerWidth, InnerFrontHeight),
        "Oben" when Type == BoxType.Slanted => (InnerWidth, InnerTopDepth),
        "Schräge" => (InnerWidth, SlopeLength),
        "Vorne" or "Hinten" => (InnerWidth, InnerHeight),
        "Links" or "Rechts" => (InnerDepth, InnerHeight),
        _ => (InnerWidth, InnerDepth),
    };

    /// <summary>Ist diese Seite offen, die Platte also ganz entfernt?</summary>
    public bool IsOpen(string part)
    {
        if (Type == BoxType.Drawer && part == "Oben") return true;
        var (w, h) = PartSize(part);
        foreach (Cutout c in Cutouts)
            if (c.Part == part && c.RemovesPlate(w, h)) return true;
        return false;
    }

    /// <summary>Tatsächliche Innen- und Außenmaße unter Berücksichtigung offener Seiten.</summary>
    public (double Inner, double Outer) RealSize(double inner, string sideA, string sideB)
    {
        var (i0, i1) = RealRange(inner, sideA, sideB, outer: false);
        var (o0, o1) = RealRange(inner, sideA, sideB, outer: true);
        return (i1 - i0, o1 - o0);
    }

    /// <summary>Tatsächlicher Innen- oder Außenraum der Box in Raumkoordinaten.</summary>
    public (Vec3 Min, Vec3 Max) RealBox(bool outer)
    {
        if (Type == BoxType.Pegboard) return (new Vec3(0, -Thickness, 0), new Vec3(InnerWidth, 0, InnerHeight));
        var (x0, x1) = RealRange(InnerWidth, "Links", "Rechts", outer);
        var (y0, y1) = RealRange(InnerDepth, "Vorne", "Hinten", outer);
        var (z0, z1) = RealRange(InnerHeight, "Unten", "Oben", outer);
        return (new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
    }

    private (double From, double To) RealRange(double inner, string low, string high, bool outer)
    {
        // Offene Seite: bei Außenmaßen reicht der Innenraum bis außen, bei Innenmaßen endet die Box am Innenmaß
        double Reach(string side) => IsOpen(side) ? (IsOutside(side) ? Thickness : 0) : outer ? Thickness : 0;
        return (-Reach(low), inner + Reach(high));
    }

    /// <summary>Material, Zinken und Darstellung ohne die Maße und Ausschnitte dieser Box.</summary>
    public BoxSettings AsDefaults()
    {
        var empty = new BoxSettings();
        BoxSettings result = Clone();
        (result.Width, result.Depth, result.Height, result.Outside) = (empty.Width, empty.Depth, empty.Height, empty.Outside);
        (result.Type, result.FrontHeight, result.TopDepth) = (empty.Type, empty.FrontHeight, empty.TopDepth);
        (result.Columns, result.Rows, result.CornerRadius, result.TopMargin) = (empty.Columns, empty.Rows, empty.CornerRadius, empty.TopMargin);
        (result.BottomMargin, result.LeftMargin, result.RightMargin) = (empty.BottomMargin, empty.LeftMargin, empty.RightMargin);
        (result.Drawer, result.WidthMode, result.DepthMode, result.HeightMode) = (empty.Drawer, empty.WidthMode, empty.DepthMode, empty.HeightMode);
        result.SandFingers = empty.SandFingers;
        result.Cutouts = empty.Cutouts;
        return result;
    }

    public BoxSettings Clone() => (BoxSettings)MemberwiseClone();

    /// <summary>Liefert null, wenn alles passt, sonst eine Meldung für den Benutzer.</summary>
    public string? Validate()
    {
        foreach (var v in new[] { Width, Depth, Height, FrontHeight, TopDepth, Columns, Rows, CornerRadius, TopMargin, BottomMargin, LeftMargin, RightMargin, Thickness, Burn, Reference, Tabs,
                                  Finger, Space, SurroundingSpaces, Play, ExtraLength })
            if (!double.IsFinite(v)) return "Ein Wert ist keine gültige Zahl.";

        if (Thickness < 0.5 || Thickness > 50) return "Die Materialstärke muss zwischen 0,5 und 50 mm liegen.";
        if (Type == BoxType.Pegboard) return ValidatePegboard();
        if (Type == BoxType.Drawer && Drawer.Validate(DrawerFrame) is { } layout) return layout;
        if (Math.Min(InnerWidth, Math.Min(InnerDepth, InnerHeight)) < 2 * Thickness)
            return "Die Innenmaße müssen mindestens doppelt so groß wie die Materialstärke sein.";
        if (Math.Max(Math.Max(Width, InnerWidth), Math.Max(Math.Max(Depth, InnerDepth), Height)) > 5000) return "Mehr als 5000 mm sind nicht möglich.";

        if (Type == BoxType.Slanted)
        {
            if (Depth - TopDepth < 2 * Thickness) return "Die Tiefe oben muss deutlich kleiner als die Tiefe sein, sonst bleibt keine Schräge.";
            if (Height - FrontHeight < 2 * Thickness) return "Die Höhe vorne muss deutlich kleiner als die Höhe sein, sonst bleibt keine Schräge.";
            if (InnerFrontHeight < 2 * Thickness) return "Die Höhe vorne muss innen mindestens doppelt so groß wie die Materialstärke sein.";
            if (InnerTopDepth < 2 * Thickness) return "Die Tiefe oben muss innen mindestens doppelt so groß wie die Materialstärke sein.";
            double degrees = SlopeAngle * 180 / Math.PI;
            if (degrees < 15 || degrees > 75)
                return $"Die Schräge muss zwischen 15° und 75° geneigt sein, derzeit sind es {degrees:0}°. Sonst werden ihre Zinken zu lang.";
            var de = CultureInfo.GetCultureInfo("de-AT");
            if (InnerFrontHeight < FrontJointDepth + 2 * Thickness)
                return string.Format(de, "Bei dieser Neigung muss die Höhe vorne innen mindestens {0:0.#} mm sein, damit die Zinken der Schräge Platz haben.", FrontJointDepth + 2 * Thickness);
            if (InnerTopDepth < TopJointDepth + 2 * Thickness)
                return string.Format(de, "Bei dieser Neigung muss die Tiefe oben innen mindestens {0:0.#} mm sein, damit die Zinken der Schräge Platz haben.", TopJointDepth + 2 * Thickness);
            if (SlopeLength < FrontJointDepth + TopJointDepth + 2 * Thickness)
                return "Die Schräge ist zu kurz für ihre Zinken.";
        }

        double finger = Finger * Thickness, space = Space * Thickness, play = Play * Thickness;
        if (finger < 0.5) return "Die Zinken sind zu schmal (unter 0,5 mm).";
        if (space < 0.5) return "Der Abstand zwischen den Zinken ist zu klein (unter 0,5 mm).";
        if (SurroundingSpaces < 0 || SurroundingSpaces > 100) return "Der Randabstand muss zwischen 0 und 100 liegen.";
        if (Play < 0 || play > space / 2) return "Das Spiel darf höchstens halb so groß wie der Zinkenabstand sein.";
        if (ExtraLength < 0 || ExtraLength > 5) return "Die Zusatzlänge muss zwischen 0 und 5 liegen.";
        if (Math.Abs(Burn) > 2 || Math.Abs(Burn) * 4 > Math.Min(finger, space))
            return "Der Abbrand ist für diese Zinken zu groß.";
        if (ValidateSheet() is { } sheet) return sheet;

        if (Cutouts.Count > 100) return "Mehr als 100 Ausschnitte sind nicht möglich.";
        foreach (Cutout cutout in Cutouts)
        {
            var (w, h) = PartSize(cutout.Part);
            string? error = cutout.Validate(w, h, Thickness);
            if (error != null) return error;
            if (Type == BoxType.Slanted && JointConflict(cutout, w, h) is { } conflict) return conflict;
            if (Type == BoxType.Slanted && cutout.Part is "Links" or "Rechts" && !FitsSideWall(cutout, w, h))
                return $"In den Seitenwänden mit Schräge braucht ein Ausschnitt rundum mindestens {Thickness:0.##} mm Abstand zum Rand – {cutout.Describe()}";
        }
        return null;
    }

    private string? ValidateSheet()
    {
        if (Reference < 0 || Reference > 1000) return "Das Referenzmaß muss zwischen 0 und 1000 mm liegen.";
        if (Tabs < 0 || Tabs > 10) return "Haltestege können 0 bis 10 mm breit sein.";
        return null;
    }

    private string? ValidatePegboard()
    {
        foreach (var (name, count) in new[] { ("Spalten", Columns), ("Reihen", Rows) })
            if (!Pegboard.IsValidCount(count))
                return $"Die Zahl der {name} muss ungerade sein, von 1 bis {Pegboard.MaxCount}.";
        foreach (var (side, margin) in new[] { ("oben", TopMargin), ("unten", BottomMargin), ("links", LeftMargin), ("rechts", RightMargin) })
            if (margin < 15 || margin > 100) return $"Der Rand {side} muss zwischen 15 und 100 mm liegen.";
        if (Columns + Rows < 3) return "Eine Reihe mit einer Spalte ergibt kein Loch, nimm mindestens drei Spalten oder Reihen.";
        if (CornerRadius < 0 || CornerRadius > Pegboard.Pitch) return $"Der Eckenradius muss zwischen 0 und {Pegboard.Pitch:0} mm liegen.";
        if (Math.Abs(Burn) > 1) return "Der Abbrand ist für diese Löcher zu groß.";
        if (ValidateSheet() is { } sheet) return sheet;

        if (Cutouts.Count > 100) return "Mehr als 100 Ausschnitte sind nicht möglich.";
        foreach (Cutout cutout in Cutouts)
        {
            if (cutout.RemovesPlate(InnerWidth, InnerHeight)) return "Die Lochplatte besteht nur aus einer Platte, sie kann nicht ganz entfallen.";
            if (cutout.Validate(InnerWidth, InnerHeight, Thickness) is { } error) return error;
        }
        return null;
    }

    /// <summary>An den Knickkanten reichen die Aussparungen tief in die Platte, ein Ausschnitt daneben braucht mehr Abstand.</summary>
    private string? JointConflict(Cutout cutout, double w, double h)
    {
        RectMm b = cutout.Bounds(w, h);
        (double below, double above) = cutout.Part switch
        {
            "Vorne" => (0, FrontJointDepth), "Schräge" => (FrontJointDepth, TopJointDepth), "Oben" => (TopJointDepth, 0.0), _ => (0, 0),
        };
        string? Check(double gap, double depth) => depth > 0 && gap > 1e-6 && gap < depth + Thickness - 1e-6
            ? string.Format(CultureInfo.GetCultureInfo("de-AT"),
                "Zur Knickkante der Schräge braucht der Ausschnitt mindestens {0:0.#} mm Abstand, weil dort die Zinken tief hineinreichen – {1}",
                depth + Thickness, cutout.Describe())
            : null;
        return Check(b.Y0, below) ?? Check(h - b.Y1, above);
    }

    /// <summary>Liegt der Ausschnitt weit genug innerhalb der fünfeckigen Seitenwand?</summary>
    private bool FitsSideWall(Cutout cutout, double w, double h)
    {
        if (cutout.RemovesPlate(w, h)) return true;
        RectMm b = cutout.Bounds(w, h);
        if (cutout.AffectsNeighbours(w, h)) return false;

        // Abstand zur Schräge; auf der linken Wand liegt vorne rechts, auf der rechten links
        double Distance(double x, double y)
        {
            double fromFront = cutout.Part == "Links" ? w - x : x;
            return ((InnerFrontHeight - y) * (InnerDepth - InnerTopDepth) + fromFront * (InnerHeight - InnerFrontHeight)) / SlopeLength;
        }
        double nearest = cutout.Shape == CutoutShape.Circle
            ? Distance(cutout.X, cutout.Y) - (b.X1 - b.X0) / 2
            : Distance(cutout.Part == "Links" ? b.X1 : b.X0, b.Y1) + cutout.Radius * CornerGain();
        return nearest >= Thickness - 1e-6;
    }

    /// <summary>Eine gerundete Ecke ist weiter von der Schräge entfernt als eine scharfe.</summary>
    private double CornerGain() => Math.Sin(SlopeAngle) + Math.Cos(SlopeAngle) - 1;
}
