using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>2D-Ansicht des Schnittplans. Mausrad zoomt, Ziehen verschiebt, Doppelklick passt ein; beim Messen setzt ein Klick Punkte.</summary>
public sealed class PlanView : FrameworkElement, INavigationView
{
    private Plan? _plan;
    private double _zoom = 1;
    private Vector _pan;
    private Point _last, _down;
    private bool _dragging, _measuring;
    private Pt? _first, _second, _hover;
    private DimensionMode? _dimensions;

    public PlanView() => ClipToBounds = true;

    /// <param name="dimensions">Welche Maße gezeigt werden, null für keine.</param>
    public void Show(Plan plan, DimensionMode? dimensions)
    {
        _plan = plan;
        _dimensions = dimensions;
        ClearMeasure();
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
        double scale = FitScale * _zoom;
        return (scale, (ActualWidth - _plan!.Width * scale) / 2 + _pan.X, (ActualHeight - _plan.Height * scale) / 2 + _pan.Y);
    }

    private double FitScale => _plan == null || ActualWidth < 40 || ActualHeight < 40
        ? 1 : Math.Min((ActualWidth - 32) / _plan.Width, (ActualHeight - 32) / _plan.Height);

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
        _zoom = 1;
        _pan = new Vector();
        InvalidateVisual();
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
            double scale = Layout().Scale;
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
        if (width <= 0 || ActualWidth <= 0) return;
        double old = _zoom;
        _zoom = Math.Clamp(ActualWidth / 2 / width / FitScale, 0.5, 40);
        _pan *= _zoom / old;
        _hover = null;
        InvalidateVisual();
    }

    public (Vec3 Min, Vec3 Max) Extents => (new Vec3(0, -_plan!.Height, -1), new Vec3(_plan.Width, 0, 0));

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        double old = _zoom;
        _zoom = Math.Clamp(_zoom * Math.Pow(1.0015, e.Delta), 0.5, 40);

        // Der Punkt unter dem Mauszeiger bleibt stehen
        Vector fromCenter = e.GetPosition(this) - new Point(ActualWidth / 2, ActualHeight / 2);
        _pan = fromCenter - (fromCenter - _pan) * (_zoom / old);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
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
        if (!IsMouseCaptured || (_measuring && !_dragging && (now - _down).Length < 4))
        {
            if (!_measuring) return;
            _hover = SnapAt(now);
            InvalidateVisual();
            return;
        }
        _dragging = true;
        _pan += now - _last;
        _last = now;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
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
