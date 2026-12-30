using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Detailbereich des Schubladen-Organizers: Draufsicht der Fächer und die Maße. Lässt sich wie der Chat verschieben und andocken.</summary>
public partial class DetailPanel : UserControl, IDockPanel
{
    private readonly AppSettings _settings;
    private Point _grab;
    private bool _dragging, _inPanel;

    public event Action<MouseEventArgs, Point>? Dragged;
    public event Action<MouseEventArgs, Point>? Dropped;
    public event Action? DragCancelled;
    public event Action? CornerStarted;
    public event Action<bool, bool>? CornerDragged;
    public event Action<ChatPlace>? PlaceChosen;

    public DetailPanel(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        ArrangeParts();
    }

    /// <summary>Draufsicht der Fächer.</summary>
    public DrawerView TopView => Picture;

    /// <summary>Platz für die Maße, die bei anderen Boxen links im Bedienbereich stehen.</summary>
    public ContentControl SizesPlace => Sizes;

    public bool InPanel
    {
        set
        {
            _inPanel = value;
            Corners.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            ArrangeParts();
        }
    }

    private void OnSize(object sender, SizeChangedEventArgs e) => ArrangeParts();

    /// <summary>
    /// Nebeneinander, wenn der Bereich breiter als hoch ist. Links im Bedienbereich richtet sich seine Höhe nach dem Inhalt, dort steht
    /// immer alles untereinander.
    /// </summary>
    private void ArrangeParts()
    {
        bool beside = !_inPanel && ActualWidth > ActualHeight;
        SecondColumn.Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(Sizes, beside ? 1 : 0);
        Grid.SetRow(Sizes, beside ? 0 : 1);
        Sizes.Margin = beside ? new Thickness(20, 0, 0, 0) : new Thickness(0, 12, 0, 0);
        // Titelzeile, Ränder, Maßzahlen und Hinweis brauchen nebeneinander etwa 140 Bildpunkte, den Rest bekommt das Bild
        Picture.MaxPictureHeight = beside ? Math.Max(60, ActualHeight - 140) : DrawerView.DefaultPictureHeight;
    }

    /// <summary>Im Bedienbereich scrollt das Mausrad den ganzen Bereich, nicht dieses Fenster.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_inPanel || e.Handled) return;
        e.Handled = true;
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not Visual source || (source != Header && !Header.IsAncestorOf(source))) return;
        _grab = e.GetPosition(this);
        _dragging = false;
        Header.CaptureMouse();
        e.Handled = true;
    }

    private void OnHeaderMove(object sender, MouseEventArgs e)
    {
        if (!Header.IsMouseCaptured) return;
        if (!_dragging && (e.GetPosition(this) - _grab).Length < 5) return;
        _dragging = true;
        Dragged?.Invoke(e, _grab);
    }

    private void OnHeaderUp(object sender, MouseButtonEventArgs e)
    {
        if (!Header.IsMouseCaptured) return;
        bool dropped = _dragging;
        _dragging = false;
        Header.ReleaseMouseCapture();
        if (dropped) Dropped?.Invoke(e, _grab);
    }

    private void OnHeaderLost(object sender, MouseEventArgs e)
    {
        _dragging = false;
        DragCancelled?.Invoke();
    }

    private void OnCornerStart(object sender, DragStartedEventArgs e) => CornerStarted?.Invoke();

    private void OnCorner(object sender, DragDeltaEventArgs e)
    {
        string corner = (string)((FrameworkElement)sender).Tag;
        CornerDragged?.Invoke(corner[0] == 'L', corner[1] == 'T');
    }

    private void OnPlaceMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = PlaceButton, Placement = PlacementMode.Bottom };
        foreach (var (text, place) in new[]
                 {
                     ("Frei schwebend", ChatPlace.Floating), ("Oben, ganze Breite", ChatPlace.Top), ("Unten, ganze Breite", ChatPlace.Bottom),
                     ("Links, ganze Höhe", ChatPlace.Left), ("Rechts, ganze Höhe", ChatPlace.Right), ("Im linken Bereich", ChatPlace.Panel),
                 })
        {
            ChatLayout now = _settings.Details;
            var item = new MenuItem { Header = text, IsChecked = now.Place == place && (now.Stretch || place is ChatPlace.Floating or ChatPlace.Panel) };
            item.Click += (_, _) => PlaceChosen?.Invoke(place);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
