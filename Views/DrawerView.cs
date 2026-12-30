using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>
/// Draufsicht der Fächer eines Schubladen-Organizers, hinten ist oben. Ein Klick auf ein Wandstück entfernt es oder setzt es wieder ein.
/// </summary>
public sealed class DrawerView : FrameworkElement
{
    private const double LabelSpace = 30, Range = 7;
    public const double DefaultPictureHeight = 280;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");

    public static readonly DependencyProperty InkProperty = Register(nameof(Ink));
    public static readonly DependencyProperty MutedProperty = Register(nameof(Muted));
    public static readonly DependencyProperty HighlightProperty = Register(nameof(Highlight));

    public static readonly DependencyProperty AccentProperty = Register(nameof(Accent));

    private DrawerLayout? _layout;
    private GridFrame _frame;
    private double _maxPictureHeight = DefaultPictureHeight;
    private MissingWall? _hover;
    private IReadOnlyCollection<MissingWall> _selected = Array.Empty<MissingWall>();

    public DrawerView()
    {
        // Als Ressourcen, damit die Farben beim Wechsel zwischen Hell und Dunkel mitgehen
        SetResourceReference(InkProperty, "bw-ink");
        SetResourceReference(MutedProperty, "bw-muted");
        SetResourceReference(HighlightProperty, "bw-danger");
        SetResourceReference(AccentProperty, "bw-accent");
    }

    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush? Muted { get => (Brush?)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
    public Brush? Highlight { get => (Brush?)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }

    public Brush? Accent { get => (Brush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>Höchstens so hoch wird die Kiste gezeichnet, in Bildpunkten.</summary>
    public double MaxPictureHeight
    {
        get => _maxPictureHeight;
        set
        {
            if (value == _maxPictureHeight) return;
            _maxPictureHeight = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <summary>In der 3D-Ansicht markierte Wandstücke.</summary>
    public IReadOnlyCollection<MissingWall> Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    /// <summary>Angeklicktes Wandstück, das entfernt oder wieder eingesetzt werden soll.</summary>
    public event Action<MissingWall>? WallClicked;

    public void Show(DrawerLayout layout, GridFrame frame)
    {
        (_layout, _frame, _hover) = (layout, frame, null);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(DrawerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Gezeichnete Länge. Während einer ungültigen Eingabe passen die Fächer nicht zur Kiste, dann zählen die Fächer.</summary>
    private double Length(GridAxis axis) => _layout!.Spans(axis, _frame)[^1].To;

    /// <summary>Bildpunkte je Millimeter bei dieser Breite.</summary>
    private double ScaleFor(double width)
    {
        if (_layout == null) return 0;
        double w = Length(GridAxis.Columns), d = Length(GridAxis.Rows);
        return w > 0 && d > 0 ? Math.Min(Math.Max(width - LabelSpace - 4, 1) / w, MaxPictureHeight / d) : 0;
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 300 : available.Width;
        return new Size(width, _layout == null ? 0 : Length(GridAxis.Rows) * ScaleFor(width) + LabelSpace);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double scale = ScaleFor(ActualWidth);
        if (_layout == null || scale <= 0 || Ink == null || Muted == null) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // auch leere Stellen sollen die Maus bemerken

        var columns = _layout.Spans(GridAxis.Columns, _frame);
        var rows = _layout.Spans(GridAxis.Rows, _frame);
        var outside = new Rect(LabelSpace, LabelSpace - 8, columns[^1].To * scale, rows[^1].To * scale);
        dc.DrawRectangle(null, new Pen(Ink, 3), outside);

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < columns.Length; i++)
            Label(dc, columns[i], i, scale, dpi, (columns[i].To - columns[i].From) * scale - 2,
                (text, middle) => new Point(outside.X + middle - text.Width / 2, outside.Y - text.Height - 4));
        for (int i = 0; i < rows.Length; i++)
            Label(dc, rows[i], i, scale, dpi, LabelSpace - 5,
                (text, middle) => new Point(outside.X - text.Width - 5, outside.Y + middle - text.Height / 2));

        var solid = new Pen(Ink, 2.5);
        var gone = new Pen(Muted, 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) };
        foreach (var (wall, a, b) in Walls(scale))
        {
            bool present = _layout.HasWall(wall.Axis, wall.Line, wall.Cell);
            if (_selected.Contains(wall) && Accent != null) dc.DrawLine(new Pen(Accent, 7), a, b);
            if (wall == _hover && Highlight != null) dc.DrawLine(new Pen(Highlight, 5), a, b);
            dc.DrawLine(present ? solid : gone, a, b);
        }
    }

    /// <summary>Lichte Weite des Feldes; ist dafür kein Platz, nur seine Nummer oder gar nichts.</summary>
    private void Label(DrawingContext dc, (double From, double To) span, int index, double scale, double dpi, double room, Func<FormattedText, double, Point> place)
    {
        foreach (string label in new[] { Math.Round(span.To - span.From, 1).ToString("0.#", German), (index + 1).ToString(German) })
        {
            var text = new FormattedText(label, German, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Muted, dpi);
            if (text.Width > room || (span.To - span.From) * scale < Math.Min(text.Width, text.Height) - 2) continue;
            dc.DrawText(text, place(text, (span.From + span.To) / 2 * scale));
            return;
        }
    }

    /// <summary>Alle möglichen Wandstücke mit ihrer Lage im Bild.</summary>
    private IEnumerable<(MissingWall Wall, Point A, Point B)> Walls(double scale)
    {
        if (_layout == null) yield break;
        var columns = _layout.Spans(GridAxis.Columns, _frame);
        var rows = _layout.Spans(GridAxis.Rows, _frame);
        double half = _frame.Thickness / 2;
        foreach (GridAxis axis in new[] { GridAxis.Columns, GridAxis.Rows })
        {
            var (lines, cells) = axis == GridAxis.Columns ? (columns, rows) : (rows, columns);
            for (int line = 0; line < lines.Length - 1; line++)
                for (int cell = 0; cell < cells.Length; cell++)
                {
                    double at = (lines[line].To + half) * scale;
                    double from = (cells[cell].From - (cell > 0 ? half : 0)) * scale, to = (cells[cell].To + (cell < cells.Length - 1 ? half : 0)) * scale;
                    Point At(double along) => axis == GridAxis.Columns
                        ? new Point(LabelSpace + at, LabelSpace - 8 + along) : new Point(LabelSpace + along, LabelSpace - 8 + at);
                    yield return (new MissingWall(axis, line, cell), At(from), At(to));
                }
        }
    }

    private MissingWall? WallAt(Point p)
    {
        MissingWall? best = null;
        double nearest = Range;
        foreach (var (wall, a, b) in Walls(ScaleFor(ActualWidth)))
        {
            Vector d = b - a;
            double f = d.LengthSquared < 1e-9 ? 0 : Math.Clamp((p - a) * d / d.LengthSquared, 0, 1);
            double distance = (a + d * f - p).Length;
            if (distance < nearest) (best, nearest) = (wall, distance);
        }
        return best;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHover(WallAt(e.GetPosition(this)));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHover(null);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (WallAt(e.GetPosition(this)) is { } wall) WallClicked?.Invoke(wall);
    }

    private void SetHover(MissingWall? wall)
    {
        if (wall == _hover) return;
        _hover = wall;
        Cursor = wall == null ? null : Cursors.Hand;
        InvalidateVisual();
    }
}
