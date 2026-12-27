using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Frei drehbare 3D-Ansicht. Ziehen dreht, mit der rechten Taste verschiebt es, Mausrad zoomt, Doppelklick setzt die Ansicht zurück; beim Messen setzt ein Klick Punkte.</summary>
public sealed class Box3DView : Border, INavigationView
{
    private static readonly Vector3D XAxis = new(1, 0, 0), YAxis = new(0, 1, 0);

    private readonly PerspectiveCamera _camera = new() { FieldOfView = 35, LookDirection = new Vector3D(0, 0, -1), UpDirection = YAxis };
    private readonly Model3DGroup _box = new();
    private readonly QuaternionRotation3D _rotation = new(StartRotation());
    private readonly TranslateTransform3D _center = new();
    private readonly List<(TranslateTransform3D Shift, Vec3 Normal)> _parts = new();

    private double _radius = 100, _zoom = 1, _explode;
    private Pt _pan;
    private Point _last, _down;
    private readonly Overlay _overlay;
    private IReadOnlyList<Part> _plates = Array.Empty<Part>();
    private BoxSettings _settings = new();
    private DimensionMode? _dimensions;
    private MeasurePoint? _first, _second, _hover;
    private bool _dragging, _measuring, _panning;

    public Box3DView()
    {
        Background = Brushes.Transparent; // damit die Maus überall reagiert
        ClipToBounds = true;

        var transform = new Transform3DGroup();
        transform.Children.Add(_center);
        transform.Children.Add(new RotateTransform3D(_rotation));
        _box.Transform = transform;

        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x78, 0x78, 0x78)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0x90, 0x90, 0x90), new Vector3D(-0.4, -0.7, -1)));
        scene.Children.Add(_box);

        var viewport = new Viewport3D { Camera = _camera, IsHitTestVisible = false };
        viewport.Children.Add(new ModelVisual3D { Content = scene });
        _overlay = new Overlay(DrawOverlay);
        var layers = new Grid();
        layers.Children.Add(viewport);
        layers.Children.Add(_overlay);
        Child = layers;
        SizeChanged += (_, _) => UpdateCamera();
    }

    /// <summary>Abstand in Millimetern, um den die Platten auseinandergezogen werden.</summary>
    public double Explode
    {
        get => _explode;
        set
        {
            _explode = value;
            _first = _second = _hover = null;
            ApplyExplode();
            UpdateCamera();
        }
    }

    public bool Measuring
    {
        get => _measuring;
        set
        {
            _measuring = value;
            Cursor = value ? Cursors.Cross : null;
            _first = _second = _hover = null;
            _overlay.InvalidateVisual();
        }
    }

    /// <param name="dimensions">Welche Maße gezeigt werden, null für keine.</param>
    public void Show(IReadOnlyList<Part> parts, BoxSettings s, DimensionMode? dimensions)
    {
        _plates = parts;
        _settings = s.Clone(); // passt immer zu den gezeigten Platten, auch während einer ungültigen Eingabe
        _dimensions = dimensions;
        _first = _second = _hover = null;
        _box.Children.Clear();
        _parts.Clear();
        double x = s.InnerWidth, y = s.InnerDepth, h = s.InnerHeight, t = s.Thickness;
        _center.OffsetX = -x / 2;
        _center.OffsetY = -y / 2;
        _center.OffsetZ = -h / 2;
        _radius = Math.Sqrt(Sq(x + 2 * t) + Sq(y + 2 * t) + Sq(h + 2 * t)) / 2;

        Material wood = Solid(Color.FromRgb(0xE6, 0xC9, 0x9A));
        Material burnt = Solid(Color.FromRgb(0x7A, 0x52, 0x30));
        foreach (Part part in parts)
        {
            var shift = new TranslateTransform3D();
            var group = new Model3DGroup { Transform = shift };
            group.Children.Add(Model(Faces(part, t), wood));
            group.Children.Add(Model(Sides(part, t), burnt));
            if (s.Labels && part.Loops.Count > 0) group.Children.Add(Label(part, t));
            _box.Children.Add(group);
            _parts.Add((shift, part.N));
        }
        ApplyExplode();
        UpdateCamera();
    }

    private void ApplyExplode()
    {
        foreach (var (shift, n) in _parts)
        {
            shift.OffsetX = n.X * _explode;
            shift.OffsetY = n.Y * _explode;
            shift.OffsetZ = n.Z * _explode;
        }
    }

    /// <summary>Abstand der Kamera, bei dem die ganze Box ins Bild passt.</summary>
    private double FitDistance
    {
        get
        {
            // FieldOfView gilt in WPF waagrecht; bei breiten Fenstern begrenzt die Höhe.
            double half = Math.Tan(_camera.FieldOfView / 2 * Math.PI / 180);
            if (ActualWidth > ActualHeight && ActualHeight > 0) half *= ActualHeight / ActualWidth;
            return (_radius + _explode) / Math.Sin(Math.Atan(half)) * 1.03;
        }
    }

    private void UpdateCamera()
    {
        double radius = _radius + _explode, distance = FitDistance / _zoom;
        _camera.Position = new Point3D(-_pan.X, -_pan.Y, distance);
        _camera.NearPlaneDistance = Math.Max(1, distance - radius * 1.2);
        _camera.FarPlaneDistance = distance + radius * 1.5;
        _overlay.InvalidateVisual();
    }

    // ---- Maße und Messen ----

    /// <summary>Dieselbe Abbildung, die WPF für das 3D-Bild verwendet.</summary>
    private Projector Projection()
    {
        Matrix3D m = new RotateTransform3D(_rotation).Value;
        Vec3 Axis(double x, double y, double z)
        {
            Vector3D v = m.Transform(new Vector3D(x, y, z));
            return new Vec3(v.X, v.Y, v.Z);
        }
        return new Projector(Axis(1, 0, 0), Axis(0, 1, 0), Axis(0, 0, 1),
            new Vec3(-_center.OffsetX, -_center.OffsetY, -_center.OffsetZ),
            _camera.Position.Z, _camera.FieldOfView, ActualWidth, ActualHeight, _pan);
    }

    private void DrawOverlay(DrawingContext dc)
    {
        if (_plates.Count == 0 || ActualWidth < 40 || ActualHeight < 40) return;
        Projector view = Projection();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush background = TryFindResource("bw-bench") as Brush ?? Brushes.White;

        if (_dimensions is DimensionMode mode)
        {
            if (_explode > 0.01)
            {
                DimensionDrawing.Text(dc, new Point(ActualWidth / 2, 14), 0, DimensionDrawing.Outer, background,
                    "Bemaßung nur bei zusammengebauter Box", dpi);
            }
            else
            {
                if (mode != DimensionMode.Inner) DrawBox(dc, view, true, background, dpi);
                if (mode != DimensionMode.Outer) DrawBox(dc, view, false, background, dpi);
            }
        }

        if (!_measuring) return;
        MeasurePoint? end = _second ?? _hover;
        if (_first != null && end != null)
        {
            Vec3 d = end.Position - _first.Position;
            Point a = ToPoint(view.ToScreen(_first.Shown)), b = ToPoint(view.ToScreen(end.Shown));
            DimensionDrawing.Line(dc, a, b, new Vector(), DimensionDrawing.Measure, background, DimensionDrawing.Millimeters(d.Length), dpi);
            DimensionDrawing.Marker(dc, a);
            DimensionDrawing.Marker(dc, b);
            DimensionDrawing.Text(dc, new Point(ActualWidth / 2, ActualHeight - 14), 0, DimensionDrawing.Measure, background,
                $"Abstand {DimensionDrawing.Millimeters(d.Length)}   Breite {DimensionDrawing.Millimeters(Math.Abs(d.X))}   " +
                $"Tiefe {DimensionDrawing.Millimeters(Math.Abs(d.Y))}   Höhe {DimensionDrawing.Millimeters(Math.Abs(d.Z))}", dpi);
        }
        if (_hover != null) DimensionDrawing.Marker(dc, ToPoint(view.ToScreen(_hover.Shown)));
    }

    /// <summary>Breite, Tiefe und Höhe, jeweils an der Kante, die am Bildschirm am weitesten außen liegt.</summary>
    private void DrawBox(DrawingContext dc, Projector view, bool outer, Brush background, double dpi)
    {
        var (min, max) = _settings.RealBox(outer);
        Point middle = ToPoint(view.ToScreen((min + max) * 0.5));
        for (int axis = 0; axis < 3; axis++)
        {
            Point bestA = default, bestB = default;
            double farthest = -1;
            for (int corner = 0; corner < 4; corner++)
            {
                bool first = (corner & 1) != 0, second = (corner & 2) != 0;
                Vec3 At(bool end) => axis switch
                {
                    0 => new Vec3(end ? max.X : min.X, first ? max.Y : min.Y, second ? max.Z : min.Z),
                    1 => new Vec3(first ? max.X : min.X, end ? max.Y : min.Y, second ? max.Z : min.Z),
                    _ => new Vec3(first ? max.X : min.X, second ? max.Y : min.Y, end ? max.Z : min.Z),
                };
                // Vorne oben fehlt die Ecke, dort gäbe es keine Kante zum Maß
                if (_settings.Type == BoxType.Slanted && (axis == 0 ? !first && second : axis == 1 ? second : !second)) continue;
                Point a = ToPoint(view.ToScreen(At(false))), b = ToPoint(view.ToScreen(At(true)));
                double distance = FromLine(middle, a, b).Length;
                if (distance <= farthest) continue;
                (bestA, bestB, farthest) = (a, b, distance);
            }
            if (farthest < 1) continue;

            // Außenmaße nach außen, Innenmaße nach innen rücken
            Vector side = FromLine(middle, bestA, bestB);
            side.Normalize();
            Vec3 size = max - min;
            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z;
            DimensionDrawing.Line(dc, bestA, bestB, side * (outer ? 22 : -18),
                outer ? DimensionDrawing.Outer : DimensionDrawing.Inner, background, DimensionDrawing.Millimeters(length), dpi);
        }
        if (_settings.Type == BoxType.Slanted) DrawSlope(dc, view, outer, middle, background, dpi);
    }

    /// <summary>Vorderwand, Schräge und Deckel an der Seitenwand, deren Kante am Bildschirm weiter außen liegt.</summary>
    private void DrawSlope(DrawingContext dc, Projector view, bool outer, Point middle, Brush background, double dpi)
    {
        for (int step = -1; step <= 1; step++) // Kante vor der Schräge, Schräge, Kante danach
        {
            Point bestA = default, bestB = default;
            double farthest = -1, length = 0;
            string note = "";
            foreach (Part part in _plates)
            {
                if ((outer ? part.OuterShape : part.InnerShape) is not { } shape || part.SlopeEdge < 0) continue;
                // Links und rechts laufen die Konturen entgegengesetzt; so ist es auf beiden Wänden dieselbe Kante
                int edge = part.SlopeEdge + (part.Name == "Links" ? step : -step);
                Pt p = shape[edge], q = shape[(edge + 1) % shape.Count];
                Vec3 At(Pt c) => part.Origin + part.U * c.X + part.V * c.Y + part.N * (outer ? _settings.Thickness : 0);
                Point a = ToPoint(view.ToScreen(At(p))), b = ToPoint(view.ToScreen(At(q)));
                double distance = FromLine(middle, a, b).Length;
                if (distance <= farthest) continue;
                (bestA, bestB, farthest, length) = (a, b, distance, (q - p).Length);
                note = step == 0 ? Plan.SlopeNote(q - p) : "";
            }
            if (farthest < 1) continue;
            Vector side = FromLine(middle, bestA, bestB);
            side.Normalize();
            DimensionDrawing.Line(dc, bestA, bestB, side * (outer ? 22 : -18),
                outer ? DimensionDrawing.Outer : DimensionDrawing.Inner, background, DimensionDrawing.Millimeters(length) + note, dpi);
        }
    }

    /// <summary>Senkrechter Abstand vom Punkt zur Geraden durch a und b.</summary>
    private static Vector FromLine(Point p, Point a, Point b)
    {
        Vector d = b - a, v = a - p;
        return d.LengthSquared < 1e-6 ? new Vector() : v - d * ((v * d) / d.LengthSquared);
    }

    private static Point ToPoint(Pt p) => new(p.X, p.Y);

    private MeasurePoint? SnapAt(Point p) => _plates.Count == 0
        ? null : Core.Measuring.Snap(new Pt(p.X, p.Y), _plates, _settings.Thickness, _explode, Projection(), 12, 8);

    /// <summary>Durchsichtige Ebene über dem 3D-Bild für Linien und Text.</summary>
    private sealed class Overlay : FrameworkElement
    {
        private readonly Action<DrawingContext> _draw;

        public Overlay(Action<DrawingContext> draw)
        {
            _draw = draw;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc) => _draw(dc);
    }

    // ---- Bedienung ----

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) return; // es wird schon gedreht
        _last = e.GetPosition(this);
        _panning = CaptureMouse();
        if (_panning) Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (!_panning) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    // Kommt auch, wenn Windows das Ziehen abbricht, zum Beispiel beim Fensterwechsel
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!_panning) return;
        _panning = false;
        Cursor = _measuring ? Cursors.Cross : null;
    }

    /// <summary>Verschiebt das Modell so, dass es in der Ebene der Boxmitte genau dem Mauszeiger folgt.</summary>
    private void PanBy(Vector pixels)
    {
        if (ActualWidth <= 0) return;
        double perPixel = 2 * HalfSize.Width * _camera.Position.Z / ActualWidth;
        _pan = new Pt(_pan.X + pixels.X * perPixel, _pan.Y - pixels.Y * perPixel);
        UpdateCamera();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_panning) return;
        if (e.ClickCount == 2 && !_measuring)
        {
            ResetView();
            return;
        }
        _last = _down = e.GetPosition(this);
        _dragging = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point now = e.GetPosition(this);
        if (_panning)
        {
            _hover = null;
            PanBy(now - _last);
            _last = now;
            return;
        }
        if (!IsMouseCaptured || (_measuring && !_dragging && (now - _down).Length < 4))
        {
            if (!_measuring) return;
            _hover = SnapAt(now);
            _overlay.InvalidateVisual();
            return;
        }
        _dragging = true;
        _hover = null;
        Vector d = now - _last;
        _last = now;
        var turn = new Quaternion(YAxis, d.X * 0.5) * new Quaternion(XAxis, d.Y * 0.5) * _rotation.Quaternion;
        turn.Normalize();
        _rotation.Quaternion = turn;
        _overlay.InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured || _panning) return;
        ReleaseMouseCapture();
        if (!_measuring || _dragging) return;

        MeasurePoint? point = SnapAt(e.GetPosition(this));
        if (point == null) return;
        if (_first == null || _second != null) (_first, _second) = (point, null);
        else _second = point;
        _overlay.InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = null;
        _overlay.InvalidateVisual();
    }

    public void ResetView()
    {
        _rotation.Quaternion = StartRotation();
        _zoom = 1;
        _pan = default;
        UpdateCamera();
    }

    // ---- 3D-Maus ----

    public bool Is3D => true;

    public CameraPose Camera
    {
        get
        {
            Projector p = Projection();
            return CameraPose.FromView(p.AxisX, p.AxisY, p.AxisZ, p.Center, p.Pan, p.Distance);
        }
        set
        {
            var (x, y, z, w) = value.ModelRotation();
            _rotation.Quaternion = new Quaternion(x, y, z, w);
            var (pan, distance) = value.ToView(Projection().Center);
            _pan = pan;
            _zoom = distance > 0 ? Math.Clamp(FitDistance / distance, 0.3, 8) : 8;
            _hover = null;
            UpdateCamera();
        }
    }

    public (double Width, double Height) HalfSize
    {
        get
        {
            double half = Math.Tan(_camera.FieldOfView / 2 * Math.PI / 180);
            return (half, ActualWidth > 0 ? half * ActualHeight / ActualWidth : half);
        }
    }

    // Der Zoom geht hier über den Abstand der Kamera
    public void SetHalfWidth(double width) { }

    public (Vec3 Min, Vec3 Max) Extents
    {
        get
        {
            var (min, max) = _settings.RealBox(true);
            var apart = new Vec3(_explode, _explode, _explode);
            return (min - apart, max + apart);
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * Math.Pow(1.001, e.Delta), 0.3, 8);
        UpdateCamera();
        e.Handled = true;
    }

    private static Quaternion StartRotation() =>
        new Quaternion(XAxis, 22) * new Quaternion(YAxis, -35) * new Quaternion(XAxis, -90);

    // ---- Netze ----

    private static MeshGeometry3D Faces(Part part, double t)
    {
        var mesh = new MeshGeometry3D();
        foreach (Trapezoid r in Polygon.ToTrapezoids(part.AllLoops()))
        {
            Quad(mesh, At(part, r.L0, r.Y0, t), At(part, r.R0, r.Y0, t), At(part, r.R1, r.Y1, t), At(part, r.L1, r.Y1, t));
            Quad(mesh, At(part, r.L1, r.Y1, 0), At(part, r.R1, r.Y1, 0), At(part, r.R0, r.Y0, 0), At(part, r.L0, r.Y0, 0));
        }
        return mesh;
    }

    private static MeshGeometry3D Sides(Part part, double t)
    {
        var mesh = new MeshGeometry3D();
        foreach (List<Pt> p in part.AllLoops())
            for (int i = 0; i < p.Count; i++)
            {
                Pt a = p[i], b = p[(i + 1) % p.Count];
                Quad(mesh, At(part, a.X, a.Y, 0), At(part, b.X, b.Y, 0), At(part, b.X, b.Y, t), At(part, a.X, a.Y, t));
            }
        return mesh;
    }

    private static GeometryModel3D Label(Part part, double t)
    {
        PlanLabel label = Plan.LabelFor(part, 16);
        Geometry text = LabelGeometry.Build(label with { X = 0, Y = 0 });
        Rect b = text.Bounds;
        double u = label.X, v = label.Y, n = t + 0.15;

        var mesh = new MeshGeometry3D();
        Quad(mesh, At(part, u - b.Width / 2, v - b.Height / 2, n), At(part, u + b.Width / 2, v - b.Height / 2, n),
                   At(part, u + b.Width / 2, v + b.Height / 2, n), At(part, u - b.Width / 2, v + b.Height / 2, n));
        mesh.TextureCoordinates.Add(new Point(0, 1));
        mesh.TextureCoordinates.Add(new Point(1, 1));
        mesh.TextureCoordinates.Add(new Point(1, 0));
        mesh.TextureCoordinates.Add(new Point(0, 0));

        var brush = new DrawingBrush(new GeometryDrawing(Brushes.Gray, null, text)) { Stretch = Stretch.Fill };
        return new GeometryModel3D(mesh, new DiffuseMaterial(brush));
    }

    private static void Quad(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d)
    {
        int i = mesh.Positions.Count;
        mesh.Positions.Add(a);
        mesh.Positions.Add(b);
        mesh.Positions.Add(c);
        mesh.Positions.Add(d);
        foreach (int k in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(i + k);
    }

    private static Point3D At(Part p, double u, double v, double n)
    {
        Vec3 r = p.Origin + p.U * u + p.V * v + p.N * n;
        return new Point3D(r.X, r.Y, r.Z);
    }

    private static GeometryModel3D Model(MeshGeometry3D mesh, Material material) =>
        new(mesh, material) { BackMaterial = material };

    private static Material Solid(Color color) => new DiffuseMaterial(new SolidColorBrush(color));

    private static double Sq(double v) => v * v;
}
