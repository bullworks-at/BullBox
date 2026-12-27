using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BullBox.Core;

/// <summary>
/// Schreibt die zusammengebaute Box als STEP-Datei (AP214, Millimeter). Jede Platte ist ein eigener Volumenkörper,
/// Rundungen sind echte Zylinderflächen. Der Nullpunkt liegt an der äußeren Ecke vorne links unten.
/// </summary>
public sealed class StepExporter
{
    /// <summary>Randstück: Gerade, oder Bogen um Center (Turn +1 gegen, -1 mit dem Uhrzeigersinn).</summary>
    private sealed record Segment(Pt From, Pt To, Pt Center, double Radius, int Turn);

    private readonly StringBuilder _data = new();
    private int _id;

    public static string Export(IReadOnlyList<Part> parts, BoxSettings s, string name) => new StepExporter().Write(parts, s, name);

    private string Write(IReadOnlyList<Part> parts, BoxSettings s, string name)
    {
        Vec3 zero = s.RealBox(outer: true).Min;
        var solids = new List<int>();
        foreach (Part part in parts)
        {
            // Eine Öffnung kann die Platte teilen, jedes Stück wird dann ein eigener Körper
            List<List<Pt>> outlines = part.Loops.Where(l => Polygon.SignedArea(l) > 0).ToList();
            List<List<Pt>> holes = part.Loops.Where(l => Polygon.SignedArea(l) < 0).ToList();
            for (int i = 0; i < outlines.Count; i++)
            {
                var single = new[] { outlines[i] };
                var loops = new List<List<Segment>> { Segments(outlines[i], part.Rounds) };
                loops.AddRange(holes.Where(h => Polygon.Clearance(h[0], single) > 0).Select(h => Segments(h, part.Rounds)));
                loops.AddRange(part.Circles.Where(c => Polygon.Clearance(c.Center, single) > 0).Select(FullCircle));
                string body = outlines.Count > 1 ? $"{part.Name} {i + 1}" : part.Name;
                solids.Add(Solid(body, part with { Origin = part.Origin - zero }, loops, s.Thickness));
            }
        }

        int origin = Placement(new Vec3(0, 0, 0), new Vec3(0, 0, 1), new Vec3(1, 0, 0));
        int length = Add("( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) )");
        int angle = Add("( NAMED_UNIT(*) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.) )");
        int solidAngle = Add("( NAMED_UNIT(*) SI_UNIT($,.STERADIAN.) SOLID_ANGLE_UNIT() )");
        int accuracy = Add($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.0E-5),#{length},'distance_accuracy_value','')");
        int context = Add($"( GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{accuracy})) " +
                          $"GLOBAL_UNIT_ASSIGNED_CONTEXT((#{length},#{angle},#{solidAngle})) REPRESENTATION_CONTEXT('','') )");
        int shape = Add($"ADVANCED_BREP_SHAPE_REPRESENTATION('',({Refs(solids.Prepend(origin))}),#{context})");

        int application = Add("APPLICATION_CONTEXT('automotive design')");
        Add($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,#{application})");
        int productContext = Add($"PRODUCT_CONTEXT('',#{application},'mechanical')");
        int product = Add($"PRODUCT({Quote(name)},{Quote(name)},'',(#{productContext}))");
        Add($"PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(#{product}))");
        int formation = Add($"PRODUCT_DEFINITION_FORMATION('','',#{product})");
        int definitionContext = Add($"PRODUCT_DEFINITION_CONTEXT('part definition',#{application},'design')");
        int definition = Add($"PRODUCT_DEFINITION('design','',#{formation},#{definitionContext})");
        int definitionShape = Add($"PRODUCT_DEFINITION_SHAPE('','',#{definition})");
        Add($"SHAPE_DEFINITION_REPRESENTATION(#{definitionShape},#{shape})");

        return "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('BullBox'),'2;1');\n" +
               $"FILE_NAME({Quote(name)},'{DateTime.Now:yyyy-MM-ddTHH:mm:ss}',(''),(''),'BullBox','BullBox','');\n" +
               "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;\n" +
               _data + "ENDSEC;\nEND-ISO-10303-21;\n";
    }

    // ---- Rand in Geraden und Bögen zerlegen ----

    private static List<Segment> Segments(List<Pt> loop, List<CircleHole> rounds)
    {
        int n = loop.Count;
        CircleHole? RoundOf(int i)
        {
            Pt a = loop[i], b = loop[(i + 1) % n];
            return rounds.FirstOrDefault(r => (b - a).Length < 0.2 * r.Radius &&
                Math.Abs((a - r.Center).Length - r.Radius) < 1e-6 && Math.Abs((b - r.Center).Length - r.Radius) < 1e-6);
        }
        CircleHole?[] round = Enumerable.Range(0, n).Select(RoundOf).ToArray();
        bool Same(int i, int j) => round[i] != null && round[j] != null &&
            (round[i]!.Center - round[j]!.Center).Length < 1e-6 && Math.Abs(round[i]!.Radius - round[j]!.Radius) < 1e-6;

        int start = Enumerable.Range(0, n).FirstOrDefault(i => !Same((i + n - 1) % n, i), -1);
        if (start < 0) return FullCircle(round[0]!); // der ganze Rand ist ein Kreis

        var result = new List<Segment>();
        for (int k = 0; k < n;)
        {
            int i = (start + k) % n, count = 1;
            while (k + count < n && Same((i + count - 1) % n, (i + count) % n)) count++;
            Pt from = loop[i], to = loop[(i + count) % n];
            if (round[i] is CircleHole r)
            {
                Pt a = from - r.Center, b = loop[(i + 1) % n] - r.Center;
                result.Add(new Segment(from, to, r.Center, r.Radius, a.X * b.Y - a.Y * b.X > 0 ? 1 : -1));
            }
            else result.Add(new Segment(from, to, default, 0, 0));
            k += count;
        }
        return result;
    }

    private static List<Segment> FullCircle(CircleHole c)
    {
        Pt p = c.Center + new Pt(c.Radius, 0);
        return new List<Segment> { new(p, p, c.Center, c.Radius, -1) };
    }

    // ---- Körper ----

    /// <summary>Zieht die Ränder um die Materialstärke auf. Kanten und Ecken werden geteilt, der Körper ist dadurch dicht.</summary>
    private int Solid(string name, Part p, List<List<Segment>> loops, double thickness)
    {
        Vec3 Space(Pt q, double n) => p.Origin + p.U * q.X + p.V * q.Y + p.N * n;
        Vec3 Flat(Pt q) => p.U * q.X + p.V * q.Y;

        var faces = new List<int>();
        var lower = new List<int>();
        var upper = new List<int>();
        foreach (List<Segment> loop in loops)
        {
            int n = loop.Count;
            int[] low = loop.Select(s => Vertex(Space(s.From, 0))).ToArray();
            int[] high = loop.Select(s => Vertex(Space(s.From, thickness))).ToArray();
            int[] rise = loop.Select((s, i) => Edge(low[i], high[i], Line(Space(s.From, 0), p.N))).ToArray();

            int Curve(Segment s, double level)
            {
                if (s.Turn == 0) return Line(Space(s.From, level), Flat((s.To - s.From) * (1 / (s.To - s.From).Length)));
                int place = Placement(Space(s.Center, level), p.N * s.Turn, p.U);
                return Add($"CIRCLE('',#{place},{N(s.Radius)})");
            }
            int[] bottom = loop.Select((s, i) => Edge(low[i], low[(i + 1) % n], Curve(s, 0))).ToArray();
            int[] top = loop.Select((s, i) => Edge(high[i], high[(i + 1) % n], Curve(s, thickness))).ToArray();

            upper.Add(Loop(Enumerable.Range(0, n).Select(i => (top[i], true))));
            lower.Add(Loop(Enumerable.Range(0, n).Reverse().Select(i => (bottom[i], false))));
            for (int i = 0; i < n; i++)
            {
                Segment s = loop[i];
                int edges = Loop(new[] { (bottom[i], true), (rise[(i + 1) % n], true), (top[i], false), (rise[i], false) });
                int surface;
                if (s.Turn == 0)
                {
                    Pt d = (s.To - s.From) * (1 / (s.To - s.From).Length);
                    surface = Add($"PLANE('',#{Placement(Space(s.From, 0), Flat(new Pt(d.Y, -d.X)), Flat(d))})");
                }
                else surface = Add($"CYLINDRICAL_SURFACE('',#{Placement(Space(s.Center, 0), p.N, p.U)},{N(s.Radius)})");
                faces.Add(Face(new List<int> { edges }, surface, s.Turn >= 0));
            }
        }
        faces.Add(Face(upper, Add($"PLANE('',#{Placement(Space(default, thickness), p.N, p.U)})"), true));
        faces.Add(Face(lower, Add($"PLANE('',#{Placement(Space(default, 0), p.N * -1, p.U)})"), true));

        int shell = Add($"CLOSED_SHELL('',({Refs(faces)}))");
        return Add($"MANIFOLD_SOLID_BREP({Quote(name)},#{shell})");
    }

    private int Face(List<int> loops, int surface, bool sameSense)
    {
        IEnumerable<int> bounds = loops.Select((l, i) => Add($"{(i == 0 ? "FACE_OUTER_BOUND" : "FACE_BOUND")}('',#{l},.T.)")).ToList();
        return Add($"ADVANCED_FACE('',({Refs(bounds)}),#{surface},{(sameSense ? ".T." : ".F.")})");
    }

    private int Loop(IEnumerable<(int Edge, bool Forward)> edges)
    {
        List<int> oriented = edges.Select(e => Add($"ORIENTED_EDGE('',*,*,#{e.Edge},{(e.Forward ? ".T." : ".F.")})")).ToList();
        return Add($"EDGE_LOOP('',({Refs(oriented)}))");
    }

    private int Edge(int from, int to, int curve) => Add($"EDGE_CURVE('',#{from},#{to},#{curve},.T.)");
    private int Vertex(Vec3 p) => Add($"VERTEX_POINT('',#{Point(p)})");
    private int Point(Vec3 p) => Add($"CARTESIAN_POINT('',({N(p.X)},{N(p.Y)},{N(p.Z)}))");
    private int Direction(Vec3 d) => Add($"DIRECTION('',({N(d.X)},{N(d.Y)},{N(d.Z)}))");
    private int Line(Vec3 p, Vec3 d) => Add($"LINE('',#{Point(p)},#{Add($"VECTOR('',#{Direction(d)},1.0)")})");
    private int Placement(Vec3 p, Vec3 axis, Vec3 reference) =>
        Add($"AXIS2_PLACEMENT_3D('',#{Point(p)},#{Direction(axis)},#{Direction(reference)})");

    private int Add(string entity)
    {
        _data.Append('#').Append(++_id).Append('=').Append(entity).Append(";\n");
        return _id;
    }

    private static string Refs(IEnumerable<int> ids) => string.Join(",", ids.Select(i => "#" + i));

    private static string N(double v)
    {
        string text = Math.Round(v, 9).ToString("0.0########", CultureInfo.InvariantCulture);
        return text == "-0.0" ? "0.0" : text;
    }

    /// <summary>STEP-Text ist reines ASCII; Umlaute und andere Zeichen werden als \X2\...\X0\ geschrieben.</summary>
    private static string Quote(string text)
    {
        var sb = new StringBuilder("'");
        foreach (char c in text)
        {
            if (c == '\'') sb.Append("''");
            else if (c == '\\') sb.Append("\\\\");
            else if (c is >= ' ' and <= '~') sb.Append(c);
            else sb.Append("\\X2\\").Append(((int)c).ToString("X4")).Append("\\X0\\");
        }
        return sb.Append('\'').ToString();
    }
}
