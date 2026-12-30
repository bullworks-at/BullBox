using System;

namespace BullBox.Core;

public enum ChatPlace { Top, Bottom, Left, Right, Floating, Panel }

/// <summary>
/// Lage und Größe des Chatfensters und des Detailbereichs im Anzeigebereich von 2D-Plan und 3D-Ansicht.
/// Angedockt haftet es an einem Rand. Mit Stretch füllt es dessen ganze Länge und die Anzeige macht Platz,
/// sonst hat es eine eigene Größe und liegt über der Anzeige.
/// </summary>
public sealed class ChatLayout
{
    public const double MinWidth = 260, MinHeight = 150;
    private const double DockRange = 48, StretchRange = 16;

    public ChatPlace Place { get; set; } = ChatPlace.Top;
    public bool Stretch { get; set; } = true;
    public double X { get; set; } = 40;
    public double Y { get; set; } = 40;
    public double Width { get; set; } = 440;
    public double Height { get; set; } = 320;

    /// <summary>Breite bzw. Höhe, wenn das Fenster einen ganzen Rand füllt.</summary>
    public double DockedWidth { get; set; } = 340;
    public double DockedHeight { get; set; } = 210;

    private bool Horizontal => Place is ChatPlace.Top or ChatPlace.Bottom;
    private bool Vertical => Place is ChatPlace.Left or ChatPlace.Right;

    /// <summary>Muss die Anzeige dem Fenster Platz machen?</summary>
    public bool ReservesSpace => Stretch && (Horizontal || Vertical);

    /// <summary>Wohin das Fenster beim Loslassen kommt; x/y ist die Maus im Anzeigebereich.</summary>
    public static ChatPlace Target(double x, double y, double areaWidth, double areaHeight)
    {
        if (x < 0) return ChatPlace.Panel; // links davon liegt der Bedienbereich
        double left = x, right = areaWidth - x, top = y, bottom = areaHeight - y;
        double nearest = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
        if (nearest > DockRange) return ChatPlace.Floating;
        if (nearest == top) return ChatPlace.Top;
        if (nearest == bottom) return ChatPlace.Bottom;
        return nearest == left ? ChatPlace.Left : ChatPlace.Right;
    }

    /// <summary>Rechteck des Fensters, immer vollständig im Anzeigebereich.</summary>
    public RectMm Bounds(double areaWidth, double areaHeight)
    {
        if (ReservesSpace)
        {
            double across = Horizontal ? Fit(DockedHeight, MinHeight, areaHeight * 0.7) : Fit(DockedWidth, MinWidth, areaWidth * 0.7);
            return Place switch
            {
                ChatPlace.Top => new RectMm(0, 0, areaWidth, across),
                ChatPlace.Bottom => new RectMm(0, areaHeight - across, areaWidth, areaHeight),
                ChatPlace.Left => new RectMm(0, 0, across, areaHeight),
                _ => new RectMm(areaWidth - across, 0, areaWidth, areaHeight),
            };
        }

        double w = Fit(Width, MinWidth, areaWidth), h = Fit(Height, MinHeight, areaHeight);
        double x = Place == ChatPlace.Left ? 0 : Place == ChatPlace.Right ? areaWidth - w : X;
        double y = Place == ChatPlace.Top ? 0 : Place == ChatPlace.Bottom ? areaHeight - h : Y;
        x = Fit(x, 0, areaWidth - w);
        y = Fit(y, 0, areaHeight - h);
        return new RectMm(x, y, x + w, y + h);
    }

    /// <summary>Setzt das Fenster beim Loslassen ab; seine eigene Größe bleibt dabei erhalten.</summary>
    public void Drop(ChatPlace place, double x, double y, double areaWidth, double areaHeight)
    {
        Place = place;
        Stretch = false;
        if (place == ChatPlace.Panel) return;
        (X, Y) = (x, y);
        Store(Bounds(areaWidth, areaHeight), areaWidth, areaHeight);
    }

    /// <summary>Zieht an einer Ecke, ausgehend vom Rechteck zu Beginn. Der angedockte Rand bleibt fest.</summary>
    public void Resize(RectMm start, bool leftCorner, bool topCorner, double dx, double dy, double areaWidth, double areaHeight)
    {
        var (x0, y0, x1, y1) = (start.X0, start.Y0, start.X1, start.Y1);
        if (leftCorner && Place != ChatPlace.Left) x0 = Fit(x0 + dx, 0, x1 - MinWidth);
        if (!leftCorner && Place != ChatPlace.Right) x1 = Math.Min(areaWidth, Math.Max(x1 + dx, x0 + MinWidth));
        if (topCorner && Place != ChatPlace.Top) y0 = Fit(y0 + dy, 0, y1 - MinHeight);
        if (!topCorner && Place != ChatPlace.Bottom) y1 = Math.Min(areaHeight, Math.Max(y1 + dy, y0 + MinHeight));
        Store(new RectMm(x0, y0, x1, y1), areaWidth, areaHeight);
    }

    /// <summary>Übernimmt ein Rechteck. Reicht es angedockt fast von Ende zu Ende, füllt es den ganzen Rand.</summary>
    private void Store(RectMm b, double areaWidth, double areaHeight)
    {
        double width = b.X1 - b.X0, height = b.Y1 - b.Y0;
        Stretch = (Horizontal && b.X0 < StretchRange && b.X1 > areaWidth - StretchRange) ||
                  (Vertical && b.Y0 < StretchRange && b.Y1 > areaHeight - StretchRange);
        if (Stretch)
        {
            if (Horizontal) DockedHeight = height;
            else DockedWidth = width;
            return;
        }
        (X, Y, Width, Height) = (b.X0, b.Y0, width, height);
    }

    public ChatLayout Clone() => (ChatLayout)MemberwiseClone();

    public bool IsValid()
    {
        foreach (double v in new[] { X, Y, Width, Height, DockedWidth, DockedHeight })
            if (!double.IsFinite(v)) return false;
        return Enum.IsDefined(Place);
    }

    private static double Fit(double v, double min, double max) => Math.Max(min, Math.Min(v, Math.Max(min, max)));
}
