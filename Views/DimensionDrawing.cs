using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace BullBox.Views;

/// <summary>Zeichnet Maßlinien und Messpunkte in Bildpunkten; 2D-Plan und 3D-Ansicht sehen damit gleich aus.</summary>
public static class DimensionDrawing
{
    public static readonly Brush Outer = Frozen(Color.FromRgb(0xE0, 0x70, 0x1A));
    public static readonly Brush Inner = Frozen(Color.FromRgb(0x2F, 0x7F, 0xD6));
    public static readonly Brush Measure = Frozen(Color.FromRgb(0xD0, 0x2A, 0x9A));

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");
    private static readonly Typeface Face = new("Segoe UI");

    public static string Millimeters(double v) => v.ToString("0.##", German) + " mm";

    /// <summary>Maßlinie zwischen a und b, um offset verschoben, mit Hilfslinien, Pfeilen und Text.</summary>
    public static void Line(DrawingContext dc, Point a, Point b, Vector offset, Brush brush, Brush background, string text, double dpi)
    {
        Point p = a + offset, q = b + offset;
        Vector d = q - p;
        if (d.Length < 12) return;
        d.Normalize();
        var pen = new Pen(brush, 1.2);
        if (offset.Length > 0.1)
        {
            Vector extra = offset;
            extra.Normalize();
            var thin = new Pen(brush, 0.6);
            dc.DrawLine(thin, a, p + extra * 4);
            dc.DrawLine(thin, b, q + extra * 4);
        }
        dc.DrawLine(pen, p, q);
        Arrow(dc, brush, p, d);
        Arrow(dc, brush, q, -d);

        double angle = Math.Atan2(d.Y, d.X) * 180 / Math.PI;
        // Text immer von unten oder von rechts lesbar
        if (angle > 89.99) angle -= 180;
        else if (angle < -90.01) angle += 180;
        Text(dc, p + (q - p) * 0.5, angle, brush, background, text, dpi);
    }

    public static void Marker(DrawingContext dc, Point p)
    {
        dc.DrawEllipse(null, new Pen(Brushes.White, 3), p, 5, 5);
        dc.DrawEllipse(null, new Pen(Measure, 1.6), p, 5, 5);
        dc.DrawEllipse(Measure, null, p, 1.5, 1.5);
    }

    public static void Text(DrawingContext dc, Point center, double angle, Brush brush, Brush background, string text, double dpi)
    {
        var shape = new FormattedText(text, German, FlowDirection.LeftToRight, Face, 12, brush, dpi);
        dc.PushTransform(new RotateTransform(angle, center.X, center.Y));
        var origin = new Point(center.X - shape.Width / 2, center.Y - shape.Height / 2);
        dc.DrawRectangle(background, null, new Rect(origin.X - 3, origin.Y, shape.Width + 6, shape.Height));
        dc.DrawText(shape, origin);
        dc.Pop();
    }

    private static void Arrow(DrawingContext dc, Brush brush, Point tip, Vector d)
    {
        var side = new Vector(-d.Y, d.X);
        var shape = new StreamGeometry();
        using (StreamGeometryContext g = shape.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(tip + d * 8 + side * 2.5, true, false);
            g.LineTo(tip + d * 8 - side * 2.5, true, false);
        }
        shape.Freeze();
        dc.DrawGeometry(brush, null, shape);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
