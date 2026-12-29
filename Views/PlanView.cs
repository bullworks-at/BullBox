using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BullBox.Core;
using Bullworks.Design;

namespace BullBox.Views;

/// <summary>
/// 2D-Ansicht des Schnittplans. Mausrad zoomt, Ziehen verschiebt, Doppelklick passt ein; beim Messen setzt ein Klick Punkte.
/// Nach einem Doppelklick und bei einem neuen Entwurf passt sich der Plan laufend ein, bis jemand zoomt oder verschiebt.
/// </summary>
public sealed class PlanView : FrameworkElement, INavigationView, IZoomTarget
{
    private Plan? _plan;
    private readonly SpaceKey _space;
    private double _scale = 1, _shownZoom; // Bildpunkte je Millimeter
    private bool _auto = true;
    private Vector _pan;
    private Point _last, _down;
    private bool _dragging, _measuring;
    private MouseButton _button;
    private Pt? _first, _second, _hover;
    private DimensionMode? _dimensions;

    public PlanView()
    {
        ClipToBounds = true;
        _space = new SpaceKey(this);
        SizeChanged += (_, _) => ReportZoom();
    }

    /// <param name="dimensions">Welche Maße gezeigt werden, null für keine.</param>
    public void Show(Plan plan, DimensionMode? dimensions)
    {
        _plan = plan;
        _dimensions = dimensions;
        ClearMeasure();
        ReportZoom();
    }

    public bool Measuring
    {
        get => _measuring;
        set
        {
            _measuring = value;
            Cursor = value ? Cursors.Cross : null;
            ClearMeasure();
        }
    }

    private void ClearMeasure()
    {
        _first = _second = _hover = null;
        InvalidateVisual();
    }

    private (double Scale, double Left, double Top) Layout()
    {
        double scale = _auto ? FitScale : _scale;
        return (scale, (ActualWidth - _plan!.Width * scale) / 2 + _pan.X, (ActualHeight - _plan.Height * scale) / 2 + _pan.Y);
    }

    private double FitScale => _plan == null || ActualWidth < 40 || ActualHeight < 40 ? 1
        : Math.Min(ZoomRange.Max * ViewScale.Original, Math.Min((ActualWidth - 32) / _plan.Width, (ActualHeight - 32) / _plan.Height));

    // ---- Fußzeile ----

    public event Action? ZoomChanged;

    /// <summary>1 = Originalgröße, 1 mm im Plan ist dann 1 mm am Bildschirm (bei richtig eingestellter Skalierung).</summary>
    public double Zoom => (_auto ? FitScale : _scale) / ViewScale.Original;

    public void ZoomTo(double zoom) => ZoomAt(zoom, new Point(ActualWidth / 2, ActualHeight / 2));

    public void Fit(FitMode mode)
    {
        if (_plan == null || ActualWidth < 40 || ActualHeight < 40) return;
        _pan = new Vector();
        _scale = mode == FitMode.All ? FitScale : Math.Min(ZoomRange.Max * ViewScale.Original, (ActualWidth - 32) / _plan.Width);
        // Passt der Plan in der Höhe nicht ganz hinein, oben beginnen
        double over = _plan.Height * _scale - (ActualHeight - 32);
        if (over > 0) _pan.Y = over / 2;
        _auto = false;
        Redraw();
    }

    /// <summary>Zoomt so, dass die Stelle unter <paramref name="point"/> stehen bleibt.</summary>
    private void ZoomAt(double zoom, Point point)
    {
        if (_plan == null) return;
        double old = Layout().Scale;
        _scale = ViewScale.Limit(zoom, FitScale / ViewScale.Original) * ViewScale.Original;
        _auto = false;
        Vector fromCenter = point - new Point(ActualWidth / 2, ActualHeight / 2);
        _pan = fromCenter - (fromCenter - _pan) * (_scale / old);
        Redraw();
    }

    private void Redraw()
    {
        _hover = null;
        InvalidateVisual();
        ReportZoom();
    }

    private void ReportZoom()
    {
        if (Math.Abs(Zoom - _shownZoom) < 1e-6) return;
        _shownZoom = Zoom;
        ZoomChanged?.Invoke();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_plan == null || ActualWidth < 40 || ActualHeight < 40) return;

        var (scale, left, top) = Layout();
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, left, top));
        dc.DrawRectangle(Brushes.White, new Pen(Brushes.LightGray, 1 / scale), new Rect(0, 0, _plan.Width, _plan.Height));

        // Runde Verbindung: sonst zeichnet WPF an den winzigen Überschnitten der Innenecken lange Spitzen
        var pen = new Pen(Brushes.Black, 1.2 / scale) { LineJoin = PenLineJoin.Round };
        foreach (CutPath cut in _plan.Cuts)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext g = geometry.Open())
            {
                g.BeginFigure(new Point(cut.Points[0].X, cut.Points[0].Y), false, cut.Closed);
                for (int i = 1; i < cut.Points.Count; i++)
                    g.LineTo(new Point(cut.Points[i].X, cut.Points[i].Y), true, false);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }
        foreach (PlanLabel label in _plan.Labels)
            dc.DrawGeometry(Brushes.Gray, null, LabelGeometry.Build(label));
        dc.Pop();

        // Maße in Bildpunkten zeichnen, damit Schrift und Linien beim Zoomen gleich groß bleiben
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Point ToScreen(Pt p) => new(left + p.X * scale, top + p.Y * scale);
        if (_dimensions is DimensionMode mode)
            foreach (PlanDimension d in _plan.Dimensions)
            {
                if (mode != DimensionMode.Both && d.Outer != (mode == DimensionMode.Outer)) continue;
                DimensionDrawing.Line(dc, ToScreen(d.A), ToScreen(d.B), new Vector(d.Side.X, d.Side.Y) * (d.Outer ? 16 : 20),
                    d.Outer ? DimensionDrawing.Outer : DimensionDrawing.Inner, Brushes.White,
                    DimensionDrawing.Millimeters(d.Length) + d.Note, dpi);
            }

        if (!_measuring) return;
        Pt? end = _second ?? _hover;
        if (_first is Pt from && end is Pt to)
        {
            Pt d = to - from;
            Point a = ToScreen(from), b = ToScreen(to);
            DimensionDrawing.Line(dc, a, b, new Vector(), DimensionDrawing.Measure, Brushes.White,
                DimensionDrawing.Millimeters(d.Length), dpi);
            DimensionDrawing.Marker(dc, a);
            DimensionDrawing.Marker(dc, b);
            DimensionDrawing.Text(dc, new Point(ActualWidth / 2, ActualHeight - 14), 0, DimensionDrawing.Measure, Brushes.White,
                $"Abstand {DimensionDrawing.Millimeters(d.Length)}   waagrecht {DimensionDrawing.Millimeters(Math.Abs(d.X))}   senkrecht {DimensionDrawing.Millimeters(Math.Abs(d.Y))}", dpi);
        }
        if (_hover is Pt hover) DimensionDrawing.Marker(dc, ToScreen(hover));
    }

    private Pt? SnapAt(Point p)
    {
        if (_plan == null) return null;
        var (scale, left, top) = Layout();
        return Core.Measuring.Snap(new Pt((p.X - left) / scale, (p.Y - top) / scale),
            _plan.Shapes, _plan.Centers, 12 / scale, 8 / scale);
    }

    public void ResetView()
    {
        _auto = true;
        _pan = new Vector();
        Redraw();
    }

    // ---- 3D-Maus: der Plan liegt in der Ebene Z = 0, Y nach oben ----

    public bool Is3D => false;

    public CameraPose Camera
    {
        get
        {
            var (scale, left, top) = Layout();
            return new CameraPose(new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1),
                new Vec3((ActualWidth / 2 - left) / scale, (top - ActualHeight / 2) / scale, 0));
        }
        set
        {
            double scale = _scale = Layout().Scale;
            _auto = false;
            _pan = new Vector(_plan!.Width / 2 - value.Position.X, _plan.Height / 2 + value.Position.Y) * scale;
            _hover = null;
            InvalidateVisual();
        }
    }

    public (double Width, double Height) HalfSize
    {
        get
        {
            double scale = Layout().Scale;
            return (ActualWidth / 2 / scale, ActualHeight / 2 / scale);
        }
    }

    public void SetHalfWidth(double width)
    {
        if (width > 0 && ActualWidth > 0) ZoomTo(ActualWidth / 2 / width / ViewScale.Original);
    }

    public (Vec3 Min, Vec3 Max) Extents => (new Vec3(0, -_plan!.Height, -1), new Vec3(_plan.Width, 0, 0));

    // Strg+Mausrad wie in allen Programmen, das Mausrad allein zoomt hier ebenfalls
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(Zoom * ZoomRange.WheelFactor(e.Delta), e.GetPosition(this));
        e.Handled = true;
    }

    // Mittlere Maustaste oder Leertaste + Ziehen verschieben immer, auch beim Messen
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (IsMouseCaptured || !(e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && _space.IsDown))) return;
        _last = _down = e.GetPosition(this);
        _button = e.ChangedButton;
        _dragging = CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Middle && _button == MouseButton.Middle && IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) return; // wird schon verschoben
        if (e.ClickCount == 2 && !_measuring)
        {
            ResetView();
            return;
        }
        _last = _down = e.GetPosition(this);
        _dragging = false;
        _button = MouseButton.Left;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point now = e.GetPosition(this);
        if (!IsMouseCaptured || (!_dragging && (now - _down).Length < 4))
        {
            if (!_measuring) return;
            _hover = SnapAt(now);
            InvalidateVisual();
            return;
        }
        _dragging = true;
        _scale = Layout().Scale; // ab jetzt bleibt der Zoom, wie er ist
        _auto = false;
        _pan += now - _last;
        _last = now;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured || _button != MouseButton.Left) return;
        ReleaseMouseCapture();
        if (!_measuring || _dragging) return;

        Pt? point = SnapAt(e.GetPosition(this));
        if (_first == null || _second != null) (_first, _second) = (point, null);
        else _second = point;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = null;
        InvalidateVisual();
    }
}

/// <summary>Gemeinsame Maße für den Zoom der 2D- und der 3D-Ansicht.</summary>
public static class ViewScale
{
    /// <summary>Bildpunkte je Millimeter in Originalgröße; WPF rechnet mit 96 Punkten je Zoll.</summary>
    public const double Original = 96 / 25.4;

    /// <summary>Grenzen der Fußzeile. Sehr große Boxen dürfen kleiner werden, bis sie ganz ins Bild passen.</summary>
    public static double Limit(double zoom, double fit) => Math.Clamp(zoom, Math.Min(ZoomRange.Min, fit), ZoomRange.Max);
}
