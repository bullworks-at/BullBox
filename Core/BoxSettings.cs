using System;
using System.Collections.Generic;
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

/// <summary>Alle Werte, aus denen eine Box berechnet wird. Vielfache beziehen sich auf die Materialstärke.</summary>
public sealed class BoxSettings
{
    // Maße: starten immer mit den Entwicklungswerten und werden nicht gespeichert.
    [JsonIgnore] public double Width { get; set; } = 112;
    [JsonIgnore] public double Depth { get; set; } = 56;
    [JsonIgnore] public double Height { get; set; } = 310;
    [JsonIgnore] public bool Outside { get; set; }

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

    [JsonIgnore] public double InnerWidth => Outside ? Width - 2 * Thickness : Width;
    [JsonIgnore] public double InnerDepth => Outside ? Depth - 2 * Thickness : Depth;
    [JsonIgnore] public double InnerHeight => Outside ? Height - 2 * Thickness : Height;

    /// <summary>Innenmaße einer Platte (Breite, Höhe) in ihrer Ansicht von außen.</summary>
    public (double Width, double Height) PartSize(string part) => part switch
    {
        "Vorne" or "Hinten" => (InnerWidth, InnerHeight),
        "Links" or "Rechts" => (InnerDepth, InnerHeight),
        _ => (InnerWidth, InnerDepth),
    };

    /// <summary>Ist diese Seite offen, die Platte also ganz entfernt?</summary>
    public bool IsOpen(string part)
    {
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
        var (x0, x1) = RealRange(InnerWidth, "Links", "Rechts", outer);
        var (y0, y1) = RealRange(InnerDepth, "Vorne", "Hinten", outer);
        var (z0, z1) = RealRange(InnerHeight, "Unten", "Oben", outer);
        return (new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
    }

    private (double From, double To) RealRange(double inner, string low, string high, bool outer)
    {
        // Offene Seite: bei Außenmaßen reicht der Innenraum bis außen, bei Innenmaßen endet die Box am Innenmaß
        double Reach(string side) => IsOpen(side) ? (Outside ? Thickness : 0) : outer ? Thickness : 0;
        return (-Reach(low), inner + Reach(high));
    }

    /// <summary>Material, Zinken und Darstellung ohne die Maße und Ausschnitte dieser Box.</summary>
    public BoxSettings AsDefaults()
    {
        var empty = new BoxSettings();
        BoxSettings result = Clone();
        (result.Width, result.Depth, result.Height, result.Outside) = (empty.Width, empty.Depth, empty.Height, empty.Outside);
        result.Cutouts = empty.Cutouts;
        return result;
    }

    public BoxSettings Clone() => (BoxSettings)MemberwiseClone();

    /// <summary>Liefert null, wenn alles passt, sonst eine Meldung für den Benutzer.</summary>
    public string? Validate()
    {
        foreach (var v in new[] { Width, Depth, Height, Thickness, Burn, Reference, Tabs,
                                  Finger, Space, SurroundingSpaces, Play, ExtraLength })
            if (!double.IsFinite(v)) return "Ein Wert ist keine gültige Zahl.";

        if (Thickness < 0.5 || Thickness > 50) return "Die Materialstärke muss zwischen 0,5 und 50 mm liegen.";
        if (Math.Min(InnerWidth, Math.Min(InnerDepth, InnerHeight)) < 2 * Thickness)
            return "Die Innenmaße müssen mindestens doppelt so groß wie die Materialstärke sein.";
        if (Math.Max(Width, Math.Max(Depth, Height)) > 5000) return "Mehr als 5000 mm sind nicht möglich.";

        double finger = Finger * Thickness, space = Space * Thickness, play = Play * Thickness;
        if (finger < 0.5) return "Die Zinken sind zu schmal (unter 0,5 mm).";
        if (space < 0.5) return "Der Abstand zwischen den Zinken ist zu klein (unter 0,5 mm).";
        if (SurroundingSpaces < 0 || SurroundingSpaces > 100) return "Der Randabstand muss zwischen 0 und 100 liegen.";
        if (Play < 0 || play > space / 2) return "Das Spiel darf höchstens halb so groß wie der Zinkenabstand sein.";
        if (ExtraLength < 0 || ExtraLength > 5) return "Die Zusatzlänge muss zwischen 0 und 5 liegen.";
        if (Math.Abs(Burn) > 2 || Math.Abs(Burn) * 4 > Math.Min(finger, space))
            return "Der Abbrand ist für diese Zinken zu groß.";
        if (Reference < 0 || Reference > 1000) return "Das Referenzmaß muss zwischen 0 und 1000 mm liegen.";
        if (Tabs < 0 || Tabs > 10) return "Haltestege können 0 bis 10 mm breit sein.";

        if (Cutouts.Count > 100) return "Mehr als 100 Ausschnitte sind nicht möglich.";
        foreach (Cutout cutout in Cutouts)
        {
            var (w, h) = PartSize(cutout.Part);
            string? error = cutout.Validate(w, h, Thickness);
            if (error != null) return error;
        }
        return null;
    }
}
