using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

public readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double f) => new(a.X * f, a.Y * f);
    public double Length => Math.Sqrt(X * X + Y * Y);
}

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public double Length => Math.Sqrt(Dot(this, this));
    public static Vec3 operator *(Vec3 a, double f) => new(a.X * f, a.Y * f, a.Z * f);
}

public readonly record struct RectMm(double X0, double Y0, double X1, double Y1);

/// <summary>Streifen zwischen zwei Höhen mit schrägen Seiten (L = links, R = rechts, 0 = unten, 1 = oben).</summary>
public readonly record struct Trapezoid(double Y0, double Y1, double L0, double R0, double L1, double R1)
{
    public double Area => (Y1 - Y0) * (R0 - L0 + R1 - L1) / 2;
}

/// <summary>
/// Hilfen für geschlossene Vielecke, Y nach oben. Das Material liegt in Laufrichtung immer links:
/// Außenränder laufen gegen, Löcher mit dem Uhrzeigersinn.
/// </summary>
public static class Polygon
{
    private const double Eps = 1e-7;

    /// <summary>Entfernt doppelte Punkte und Punkte mitten auf einer Geraden.</summary>
    public static List<Pt> Clean(IEnumerable<Pt> points)
    {
        var p = points.ToList();
        bool changed = true;
        while (changed && p.Count > 3)
        {
            changed = false;
            for (int i = 0; i < p.Count; i++)
            {
                Pt a = p[(i + p.Count - 1) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                bool sameX = Math.Abs(a.X - b.X) < Eps && Math.Abs(b.X - c.X) < Eps;
                bool sameY = Math.Abs(a.Y - b.Y) < Eps && Math.Abs(b.Y - c.Y) < Eps;
                Pt ab = b - a, bc = c - b;
                bool straight = Math.Abs(ab.X * bc.Y - ab.Y * bc.X) < Eps * (ab.Length + bc.Length) && ab.X * bc.X + ab.Y * bc.Y > 0;
                if (sameX || sameY || straight || bc.Length < Eps)
                {
                    p.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }
        return p;
    }

    /// <summary>Verschiebt einen Umriss um den Abbrand vom Material weg.</summary>
    public static List<Pt> OffsetForBurn(IReadOnlyList<Pt> p, double burn, InnerCorner corners)
    {
        var result = new List<Pt>();
        for (int i = 0; i < p.Count; i++)
        {
            Pt a = p[(i + p.Count - 1) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
            Pt d1 = Unit(b - a), d2 = Unit(c - b);
            var outward = new Pt(d1.Y + d2.Y, -d1.X - d2.X);
            // 1 / (1 + cos) hält den Abstand bei jedem Winkel gleich, bei rechten Winkeln ist der Faktor 1
            outward *= 1 / (1 + d1.X * d2.X + d1.Y * d2.Y);
            Pt v = b + outward * burn;
            result.Add(v);

            bool inner = d1.X * d2.Y - d1.Y * d2.X < -0.9;
            if (inner && burn > 0 && corners == InnerCorner.Overcut)
            {
                // Der Strahl (Radius = Abbrand) erreicht die Ecke erst mit diesem kurzen Stich.
                result.Add(v - outward * (burn * (1 - 1 / Math.Sqrt(2))));
                result.Add(v);
            }
        }
        return result;
    }

    /// <summary>Zerlegt die Fläche in waagrechte Streifen (für die 3D-Ansicht).</summary>
    public static List<Trapezoid> ToTrapezoids(IReadOnlyList<IReadOnlyList<Pt>> loops)
    {
        List<double> ys = Distinct(loops.SelectMany(l => l).Select(p => p.Y));
        var edges = new List<(Pt A, Pt B, double Low, double High)>();
        foreach (IReadOnlyList<Pt> p in loops)
            for (int i = 0; i < p.Count; i++)
            {
                Pt a = p[i], b = p[(i + 1) % p.Count];
                if (a.Y != b.Y) edges.Add((a, b, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y)));
            }
        edges.Sort((l, r) => l.Low.CompareTo(r.Low));

        // Von unten nach oben nur die Kanten mitführen, die den Streifen kreuzen
        var active = new List<(Pt A, Pt B, double Low, double High)>();
        int next = 0;
        var result = new List<Trapezoid>();
        for (int k = 0; k + 1 < ys.Count; k++)
        {
            double y0 = ys[k], y1 = ys[k + 1], mid = (y0 + y1) / 2;
            while (next < edges.Count && edges[next].Low < mid) active.Add(edges[next++]);
            active.RemoveAll(e => e.High <= mid);
            var sides = new List<(double Mid, double Low, double High)>();
            foreach (var (a, b, _, _) in active)
            {
                double At(double y) => a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y);
                sides.Add((At(mid), At(y0), At(y1)));
            }
            sides.Sort((l, r) => l.Mid.CompareTo(r.Mid));
            for (int i = 0; i + 1 < sides.Count; i += 2)
                result.Add(new Trapezoid(y0, y1, sides[i].Low, sides[i + 1].Low, sides[i].High, sides[i + 1].High));
        }
        return result;
    }

    /// <summary>Rasterzellen, deren Mitte zwischen from und to liegt (Ende ausgeschlossen).</summary>
    private static (int First, int End) Cells(List<double> grid, double from, double to)
    {
        int After(double limit)
        {
            int low = 0, high = grid.Count - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if ((grid[middle] + grid[middle + 1]) / 2 < limit) low = middle + 1;
                else high = middle;
            }
            return low;
        }
        return (After(from), After(to));
    }

    /// <summary>
    /// Ergänzt einen achsparallelen Umriss um Rechtecke und schneidet danach andere aus.
    /// Das Ergebnis kann aus mehreren Stücken und Löchern bestehen.
    /// </summary>
    public static List<List<Pt>> Combine(List<Pt> outline, IReadOnlyList<RectMm> added, IReadOnlyList<RectMm> holes)
    {
        if (holes.Count == 0 && added.Count == 0) return new List<List<Pt>> { outline };

        List<double> xs = Distinct(outline.Select(p => p.X).Concat(added.Concat(holes).SelectMany(h => new[] { h.X0, h.X1 })));
        List<double> ys = Distinct(outline.Select(p => p.Y).Concat(added.Concat(holes).SelectMany(h => new[] { h.Y0, h.Y1 })));
        List<Trapezoid> solid = ToTrapezoids(new[] { outline });

        // Raster aus allen Kanten; jede Zelle ist ganz Material oder ganz leer
        int nx = xs.Count - 1, ny = ys.Count - 1;
        var filled = new bool[nx, ny];
        foreach (var (h, value) in solid.Select(t => new RectMm(t.L0, t.Y0, t.R0, t.Y1)).Concat(added).Select(h => (h, true)).Concat(holes.Select(h => (h, false))))
        {
            var (i0, i1) = Cells(xs, h.X0, h.X1);
            var (j0, j1) = Cells(ys, h.Y0, h.Y1);
            for (int i = i0; i < i1; i++)
                for (int j = j0; j < j1; j++) filled[i, j] = value;
        }
        bool Solid(int i, int j) => i >= 0 && j >= 0 && i < nx && j < ny && filled[i, j];

        var next = new Dictionary<(int X, int Y), List<(int X, int Y)>>();
        void Link(int x0, int y0, int x1, int y1)
        {
            if (!next.TryGetValue((x0, y0), out var ends)) next[(x0, y0)] = ends = new();
            ends.Add((x1, y1));
        }
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
            {
                if (!filled[i, j]) continue;
                if (!Solid(i, j - 1)) Link(i, j, i + 1, j);
                if (!Solid(i + 1, j)) Link(i + 1, j, i + 1, j + 1);
                if (!Solid(i, j + 1)) Link(i + 1, j + 1, i, j + 1);
                if (!Solid(i - 1, j)) Link(i, j + 1, i, j);
            }

        var loops = new List<List<Pt>>();
        while (next.Count > 0)
        {
            var start = next.First().Key;
            var at = start;
            (int X, int Y) dir = (0, 0);
            var loop = new List<Pt>();
            do
            {
                loop.Add(new Pt(xs[at.X], ys[at.Y]));
                List<(int X, int Y)> ends = next[at];
                // Berühren sich zwei Stücke nur an einer Ecke: links abbiegen, damit sie getrennt bleiben
                int pick = ends.FindIndex(e => dir.X * (e.Y - at.Y) - dir.Y * (e.X - at.X) > 0);
                if (pick < 0) pick = 0;
                var to = ends[pick];
                ends.RemoveAt(pick);
                if (ends.Count == 0) next.Remove(at);
                dir = (to.X - at.X, to.Y - at.Y);
                at = to;
            } while (at != start);
            loops.Add(Clean(loop));
        }
        return loops;
    }

    /// <summary>Rundet die Innenecken (outer: die Außenecken) ab, die an den angegebenen Punkten liegen. Wo der Platz nicht reicht,
    /// wird der Radius kleiner; done bekommt Mittelpunkt und tatsächlichen Radius.</summary>
    public static List<Pt> RoundCorners(List<Pt> p, IReadOnlyList<(Pt Corner, double Radius)> corners, bool outer = false,
        Action<Pt, CircleHole>? done = null)
    {
        if (corners.Count == 0) return p;
        var result = new List<Pt>();
        for (int i = 0; i < p.Count; i++)
        {
            Pt b = p[i], toPrevious = p[(i + p.Count - 1) % p.Count] - b, toNext = p[(i + 1) % p.Count] - b;
            double radius = corners.Where(c => (c.Corner - b).Length < 1e-6).Select(c => c.Radius).FirstOrDefault();
            radius = Math.Min(radius, Math.Min(toPrevious.Length, toNext.Length));
            // Rechtsknick = Innenecke; Außenecken bleiben scharf
            bool inner = toPrevious.X * toNext.Y - toPrevious.Y * toNext.X > 0;
            if (radius <= 0 || inner == outer)
            {
                result.Add(b);
                continue;
            }
            Pt u = Unit(toPrevious), v = Unit(toNext), center = b + (u + v) * radius;
            done?.Invoke(b, new CircleHole(center, radius));
            // Kleine Radien brauchen weniger Zwischenpunkte; Abweichung vom Kreis unter 0,02 mm
            int steps = Math.Clamp((int)Math.Ceiling(radius * 3), 8, 32);
            for (int k = 0; k <= steps; k++)
            {
                double a = Math.PI / 2 * k / steps;
                result.Add(center - v * (radius * Math.Cos(a)) - u * (radius * Math.Sin(a)));
            }
        }
        return Clean(result);
    }

    /// <summary>Kreis als Vieleck im Uhrzeigersinn, also als Loch.</summary>
    public static List<Pt> CircleHole(Pt center, double radius)
    {
        const int n = 128;
        return Enumerable.Range(0, n)
            .Select(i => -2 * Math.PI * i / n)
            .Select(a => new Pt(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a)))
            .ToList();
    }

    /// <summary>Fläche mit Vorzeichen: positiv für Außenränder, negativ für Löcher.</summary>
    public static double SignedArea(IReadOnlyList<Pt> p)
    {
        double sum = 0;
        for (int i = 0; i < p.Count; i++)
        {
            Pt a = p[i], b = p[(i + 1) % p.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum / 2;
    }

    /// <summary>Abstand eines Punkts zum nächsten Rand, negativ außerhalb des Materials.</summary>
    public static double Clearance(Pt q, IReadOnlyList<IReadOnlyList<Pt>> loops)
    {
        double best = double.MaxValue;
        bool inside = false;
        foreach (IReadOnlyList<Pt> p in loops)
            for (int i = 0; i < p.Count; i++)
            {
                Pt a = p[i], d = p[(i + 1) % p.Count] - a, v = q - a;
                double f = Math.Clamp((v.X * d.X + v.Y * d.Y) / (d.X * d.X + d.Y * d.Y), 0, 1);
                best = Math.Min(best, (v - d * f).Length);
                Pt b = a + d;
                if (a.Y > q.Y != b.Y > q.Y && q.X < a.X + d.X * (q.Y - a.Y) / d.Y) inside = !inside;
            }
        return inside ? best : -best;
    }

    private static List<double> Distinct(IEnumerable<double> values)
    {
        var result = new List<double>();
        foreach (double v in values.OrderBy(v => v))
            if (result.Count == 0 || v - result[^1] > Eps) result.Add(v);
        return result;
    }

    private static Pt Unit(Pt d) => d * (1 / d.Length);
}
