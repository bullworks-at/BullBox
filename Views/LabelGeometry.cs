using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Wandelt Beschriftungen in Konturen um; 2D-Plan, 3D-Ansicht und SVG nutzen dieselben Formen.</summary>
public static class LabelGeometry
{
    private static readonly Typeface Face = new("Segoe UI");

    /// <summary>Textkontur in Millimetern, mittig um X/Y des Labels.</summary>
    public static Geometry Build(PlanLabel label)
    {
        double size = label.Size;
        Rect bounds = Shape(label.Text, size, new Point(0, 0)).Bounds;
        if (bounds.IsEmpty) return Geometry.Empty;
        if (bounds.Width > label.MaxWidth)
        {
            size *= label.MaxWidth / bounds.Width;
            bounds = Shape(label.Text, size, new Point(0, 0)).Bounds;
        }
        var origin = new Point(label.X - bounds.X - bounds.Width / 2, label.Y - bounds.Y - bounds.Height / 2);
        return Shape(label.Text, size, origin);
    }

    public static IEnumerable<CutPath> Outline(PlanLabel label)
    {
        PathGeometry flat = Build(label).GetFlattenedPathGeometry(0.02, ToleranceType.Absolute);
        foreach (PathFigure figure in flat.Figures)
        {
            var points = new List<Pt> { new(figure.StartPoint.X, figure.StartPoint.Y) };
            foreach (PathSegment segment in figure.Segments)
            {
                if (segment is LineSegment line) points.Add(new Pt(line.Point.X, line.Point.Y));
                else if (segment is PolyLineSegment poly) points.AddRange(poly.Points.Select(p => new Pt(p.X, p.Y)));
            }
            yield return new CutPath(points, true);
        }
    }

    private static Geometry Shape(string text, double size, Point origin) =>
        new FormattedText(text, CultureInfo.GetCultureInfo("de-AT"), FlowDirection.LeftToRight, Face,
            size, Brushes.Gray, 1.0).BuildGeometry(origin);
}
