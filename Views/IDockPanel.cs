using System;
using System.Windows;
using System.Windows.Input;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Verschiebbares Fenster im Hauptbereich. Es meldet nur, was die Maus tut; platziert wird es vom Editor.</summary>
public interface IDockPanel
{
    /// <summary>Das Fenster wird gezogen; dazu der Punkt, an dem es angefasst wurde.</summary>
    event Action<MouseEventArgs, Point>? Dragged;
    event Action<MouseEventArgs, Point>? Dropped;
    event Action? DragCancelled;
    event Action? CornerStarted;
    /// <summary>Ecke gezogen: links? und oben?; wie weit, misst der Editor an der Maus.</summary>
    event Action<bool, bool>? CornerDragged;
    event Action<ChatPlace>? PlaceChosen;

    /// <summary>Liegt das Fenster links im Bedienbereich? Dort gibt es keine Größe zum Ziehen.</summary>
    bool InPanel { set; }
}
