using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

/// <summary>Rechnet zwischen Raumkoordinaten der Box und Bildpunkten um. AxisX/Y/Z sind die gedrehten Achsen der Box,
/// Pan ist ihre Verschiebung nach rechts und oben.</summary>
public sealed record Projector(Vec3 AxisX, Vec3 AxisY, Vec3 AxisZ, Vec3 Center,
                               double Distance, double FieldOfView, double Width, double Height, Pt Pan = default)
{
    // Bildpunkte je Längeneinheit im Abstand 1; der Blickwinkel gilt wie in WPF waagrecht
    private double Focal => Width / 2 / Math.Tan(FieldOfView * Math.PI / 360);

    public Pt ToScreen(Vec3 p)
    {
        Vec3 q = p - Center;
        Vec3 c = AxisX * q.X + AxisY * q.Y + AxisZ * q.Z;
        double f = Focal / (Distance - c.Z);
        return new Pt(Width / 2 + (c.X + Pan.X) * f, Height / 2 - (c.Y + Pan.Y) * f);
    }

    /// <summary>Entfernung von der Kamera in Blickrichtung.</summary>
    public double Depth(Vec3 p)
    {
        Vec3 q = p - Center;
        return Distance - (AxisX.Z * q.X + AxisY.Z * q.Y + AxisZ.Z * q.Z);
    }

    /// <summary>Sehstrahl durch einen Bildpunkt.</summary>
    public (Vec3 Origin, Vec3 Direction) Ray(Pt screen)
    {
        Vec3 Back(Vec3 c) => new(Vec3.Dot(AxisX, c), Vec3.Dot(AxisY, c), Vec3.Dot(AxisZ, c));
        var direction = new Vec3((screen.X - Width / 2) / Focal, (Height / 2 - screen.Y) / Focal, -1);
        return (Back(new Vec3(-Pan.X, -Pan.Y, Distance)) + Center, Back(direction));
    }
}

/// <summary>Messpunkt: Position an der zusammengebauten Box und Ort in der (auseinandergezogenen) Anzeige.</summary>
public sealed record MeasurePoint(Vec3 Position, Vec3 Shown);

/// <summary>Fangfunktionen des Messwerkzeugs: zuerst Ecken und Mittelpunkte, dann Kanten.</summary>
public static class Measuring
{
    public static Pt Snap(Pt q, IReadOnlyList<List<Pt>> loops, IReadOnlyList<Pt> centers, double pointRange, double edgeRange)
    {
        Pt? best = null;
        double distance = pointRange;
        foreach (Pt p in loops.SelectMany(Corners).Concat(centers))
        {
            double d = (p - q).Length;
            if (d > distance) continue;
            (best, distance) = (p, d);
        }
        if (best != null) return best.Value;

        distance = edgeRange;
        foreach (List<Pt> loop in loops)
            for (int i = 0; i < loop.Count; i++)
            {
                Pt p = Nearest(q, loop[i], loop[(i + 1) % loop.Count]);
                double d = (p - q).Length;
                if (d > distance) continue;
                (best, distance) = (p, d);
            }
        return best ?? q;
    }

    public static MeasurePoint? Snap(Pt mouse, IReadOnlyList<Part> parts, double thickness, double explode,
        Projector view, double pointRange, double edgeRange)
    {
        var hit = Pick(parts, thickness, explode, view, mouse);
        MeasurePoint? best = null;
        double score = double.MaxValue;

        void Try(Part part, Pt uv, double n, double range)
        {
            Vec3 position = Space(part, uv, n), shown = position + part.Away * explode;
            double onScreen = (view.ToScreen(shown) - mouse).Length;
            if (onScreen > range || onScreen >= score || !IsVisible(shown, parts, thickness, explode, view)) return;
            (best, score) = (new MeasurePoint(position, shown), onScreen);
        }

        foreach (Part part in parts)
        {
            foreach (Pt p in part.Loops.SelectMany(Corners).Concat(part.Circles.Select(c => c.Center)))
            {
                Try(part, p, 0, pointRange);
                Try(part, p, thickness, pointRange);
            }
        }
        if (best != null || hit == null) return best;

        var (plate, point) = hit.Value;
        Vec3 local = point - plate.Origin;
        var at = new Pt(Vec3.Dot(local, plate.U), Vec3.Dot(local, plate.V));
        double depth = Vec3.Dot(local, plate.N) < thickness / 2 ? 0 : thickness;
        foreach (List<Pt> loop in plate.AllLoops())
            for (int i = 0; i < loop.Count; i++)
                Try(plate, Nearest(at, loop[i], loop[(i + 1) % loop.Count]), depth, edgeRange);
        return best ?? new MeasurePoint(point, point + plate.Away * explode);
    }

    /// <summary>Nur sichtbare Punkte zählen, nicht solche auf der Rückseite der Box.</summary>
    internal static bool IsVisible(Vec3 shown, IReadOnlyList<Part> parts, double thickness, double explode, Projector view)
    {
        var front = Pick(parts, thickness, explode, view, view.ToScreen(shown));
        return front == null || view.Depth(front.Value.Point + front.Value.Part.Away * explode) > view.Depth(shown) - 0.5;
    }

    /// <summary>Vorderster Punkt der Box unter der Maus.</summary>
    public static (Part Part, Vec3 Point)? Pick(IReadOnlyList<Part> parts, double thickness, double explode, Projector view, Pt mouse)
    {
        var (origin, direction) = view.Ray(mouse);
        (Part, Vec3)? best = null;
        double nearest = double.MaxValue;
        foreach (Part part in parts)
        {
            Vec3 o = origin - part.Away * explode - part.Origin;
            var p = new Pt(Vec3.Dot(o, part.U), Vec3.Dot(o, part.V));
            var d = new Pt(Vec3.Dot(direction, part.U), Vec3.Dot(direction, part.V));
            double pn = Vec3.Dot(o, part.N), dn = Vec3.Dot(direction, part.N);
            List<List<Pt>> loops = part.AllLoops();

            void Hit(double k)
            {
                if (k <= 0 || k >= nearest) return;
                nearest = k;
                best = (part, Space(part, p + d * k, pn + dn * k));
            }

            if (Math.Abs(dn) > 1e-9)
                foreach (double n in new[] { 0, thickness })
                {
                    double k = (n - pn) / dn;
                    if (Polygon.Clearance(p + d * k, loops) > 0) Hit(k);
                }
            foreach (List<Pt> loop in loops)
                for (int i = 0; i < loop.Count; i++)
                {
                    Pt a = loop[i], e = loop[(i + 1) % loop.Count] - a;
                    double across = d.X * e.Y - d.Y * e.X;
                    if (Math.Abs(across) < 1e-9) continue;
                    double k = ((a.X - p.X) * e.Y - (a.Y - p.Y) * e.X) / across;
                    Pt q = p + d * k - a;
                    double along = (q.X * e.X + q.Y * e.Y) / (e.X * e.X + e.Y * e.Y), n = pn + dn * k;
                    if (along >= 0 && along <= 1 && n >= 0 && n <= thickness) Hit(k);
                }
        }
        return best;
    }

    private static Vec3 Space(Part p, Pt uv, double n) => p.Origin + p.U * uv.X + p.V * uv.Y + p.N * n;

    /// <summary>Echte Ecken; die vielen Zwischenpunkte von Rundungen zählen nicht.</summary>
    private static IEnumerable<Pt> Corners(List<Pt> loop)
    {
        for (int i = 0; i < loop.Count; i++)
        {
            Pt a = loop[i] - loop[(i + loop.Count - 1) % loop.Count], b = loop[(i + 1) % loop.Count] - loop[i];
            if (Math.Abs(a.X * b.Y - a.Y * b.X) > 0.3 * a.Length * b.Length) yield return loop[i];
        }
    }

    private static Pt Nearest(Pt q, Pt a, Pt b)
    {
        Pt d = b - a, v = q - a;
        double f = Math.Clamp((v.X * d.X + v.Y * d.Y) / (d.X * d.X + d.Y * d.Y), 0, 1);
        return a + d * f;
    }
}
