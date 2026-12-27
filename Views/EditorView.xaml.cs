using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BullBox.Core;
using Microsoft.Win32;

namespace BullBox.Views;

/// <summary>Eingabe der Maße, Claude-Chat, 2D-Plan, 3D-Ansicht und SVG-Export.</summary>
public partial class EditorView : UserControl
{
    private readonly AppSettings _settings;
    private readonly DesignSession _design;
    private readonly ChatPanel _chat;
    private readonly List<NumberField> _fields = new();
    private Plan? _plan;
    private List<Part> _parts = new();
    private bool _show3D;
    private RectMm _resizeStart;
    private Point _resizeMouse;

    public event Action? BackRequested;
    public event Action? PresetsRequested;

    /// <summary>Name oder Inhalt des Entwurfs hat sich geändert.</summary>
    public event Action? DesignChanged;

    public EditorView(AppSettings settings, DesignSession design)
    {
        _settings = settings;
        _design = design;
        InitializeComponent();

        AddField("Breite", () => _settings.Box.Width, v => _settings.Box.Width = v);
        AddField("Tiefe", () => _settings.Box.Depth, v => _settings.Box.Depth = v);
        AddField("Höhe", () => _settings.Box.Height, v => _settings.Box.Height = v);

        _chat = new ChatPanel(_settings, box =>
        {
            _settings.Box = box;
            Reload();
        });
        _chat.Dragged += (e, grab) => ShowGhost(DropTarget(e, grab));
        _chat.Dropped += (e, grab) => ApplyDrop(DropTarget(e, grab));
        _chat.DragCancelled += () => Ghost.Visibility = Visibility.Collapsed;
        _chat.PlaceChosen += place =>
        {
            _settings.Chat.Place = place;
            _settings.Chat.Stretch = place != ChatPlace.Floating;
            PlaceChat();
        };
        _chat.CornerStarted += () =>
        {
            _resizeStart = _settings.Chat.Bounds(ViewArea.ActualWidth, ViewArea.ActualHeight);
            _resizeMouse = Mouse.GetPosition(ViewArea);
        };
        _chat.CornerDragged += (left, top) =>
        {
            Vector moved = Mouse.GetPosition(ViewArea) - _resizeMouse;
            _settings.Chat.Resize(_resizeStart, left, top, moved.X, moved.Y, ViewArea.ActualWidth, ViewArea.ActualHeight);
            SizeChat();
        };
        // Beim Tippen den 2D-Plan bzw. das 3D-Bild als fertiges Bild wiederverwenden, statt es je Buchstabe neu zu zeichnen
        _chat.IsKeyboardFocusWithinChanged += (_, e) => Displays.CacheMode = (bool)e.NewValue
            ? new BitmapCache { RenderAtScale = VisualTreeHelper.GetDpi(this).DpiScaleX, SnapsToDevicePixels = true }
            : null;
        PanelColumn.Width = new GridLength(_settings.PanelWidth);
        PlaceChat();
        DimensionBox.IsChecked = _settings.ShowDimensions;
        DimensionKind.SelectedIndex = (int)_settings.Dimensions;
        Reload();
        UpdateToggle();
    }

    /// <summary>Zeigt einen neuen oder geöffneten Entwurf.</summary>
    public void ShowDesign()
    {
        _chat.Reset();
        Reload();
    }

    /// <summary>Speichert unter dem bisherigen Namen oder fragt danach. Liefert false, wenn nicht gespeichert wurde.</summary>
    public bool Save() => _design.FilePath == null ? SaveAs() : SaveTo(_design.FilePath);

    public bool SaveAs()
    {
        BoxSettings s = _settings.Box;
        var dialog = new SaveFileDialog
        {
            Title = "Entwurf speichern",
            Filter = "BullBox-Entwurf (*.bullbox)|*.bullbox",
            DefaultExt = DesignFile.Extension,
            FileName = _design.FilePath != null ? _design.Name
                : string.Create(CultureInfo.InvariantCulture, $"Kiste {s.Width:0.##}x{s.Depth:0.##}x{s.Height:0.##}"),
            InitialDirectory = StartFolder(),
        };
        return dialog.ShowDialog(Application.Current.MainWindow) == true && SaveTo(dialog.FileName);
    }

    /// <summary>Ordner des aktuellen oder zuletzt benutzten Entwurfs, sonst "Dokumente".</summary>
    private string StartFolder()
    {
        string? folder = Path.GetDirectoryName(_design.FilePath ?? _settings.Recent.FirstOrDefault() ?? "");
        return Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private bool SaveTo(string path)
    {
        try
        {
            _design.Save(path);
        }
        catch (DesignException e)
        {
            MessageBox.Show(Application.Current.MainWindow, e.Message, "BullBox", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        SettingsStore.Save(_settings); // Liste der letzten Entwürfe sofort sichern
        UpdateName();
        return true;
    }

    private void UpdateName()
    {
        NameText.Text = _design.Name + (_design.IsDirty ? " (nicht gespeichert)" : "");
        NameText.ToolTip = _design.FilePath;
        DesignChanged?.Invoke();
    }

    /// <summary>Übernimmt geänderte Einstellungen in alle Felder und Ansichten.</summary>
    public void Reload()
    {
        foreach (NumberField field in _fields) field.Refresh();
        OutsideBox.IsChecked = _settings.Box.Outside;
        ShowCutouts();
        Recalculate();
    }

    /// <summary>Liste der Ausschnitte mit je einem Knopf zum Entfernen.</summary>
    private void ShowCutouts()
    {
        CutoutPanel.Visibility = _settings.Box.Cutouts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CutoutList.Children.Clear();
        foreach (Cutout cutout in _settings.Box.Cutouts)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var remove = new Button { Content = "Entfernen", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            remove.Click += (_, _) =>
            {
                BoxSettings box = _settings.Box.Clone();
                box.Cutouts = box.Cutouts.Where(c => !ReferenceEquals(c, cutout)).ToList();
                _settings.Box = box;
                Reload();
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = cutout.Describe(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            CutoutList.Children.Add(row);

            var (w, h) = _settings.Box.PartSize(cutout.Part);
            if (!cutout.AffectsNeighbours(w, h)) continue;
            var fill = new CheckBox { Content = "Nachbarzinken auffüllen", IsChecked = !cutout.TrimFingers, Margin = new Thickness(0, 0, 0, 10) };
            fill.Click += (_, _) =>
            {
                BoxSettings box = _settings.Box.Clone();
                box.Cutouts = box.Cutouts.Select(c => ReferenceEquals(c, cutout) ? c with { TrimFingers = fill.IsChecked != true } : c).ToList();
                _settings.Box = box;
                Reload();
            };
            CutoutList.Children.Add(fill);
        }
    }

    private void AddField(string label, Func<double> get, Action<double> set)
    {
        var field = new NumberField(label, null, null, get, set, Recalculate);
        _fields.Add(field);
        Fields.Children.Add(field);
    }

    private void Recalculate()
    {
        UpdateName();
        BoxSettings s = _settings.Box;
        string? error = s.Validate();
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = StepButton.IsEnabled = error == null;
        DimensionKind.IsEnabled = _settings.ShowDimensions;
        if (error != null) return; // letzte gültige Ansicht stehen lassen

        List<Part> parts = _parts = ClosedBox.Build(s);
        _plan = Plan.Create(parts, s);

        // Für die Maßlinien stehen die Platten am Bildschirm weiter auseinander, der SVG-Export bleibt platzsparend
        DimensionMode? dimensions = _settings.ShowDimensions ? _settings.Dimensions : null;
        bool spread = dimensions is DimensionMode.Outer or DimensionMode.Both;
        PlanArea.Show(spread ? Plan.Create(parts, s, 26) : _plan, dimensions);
        BoxArea.Show(parts, s, dimensions);

        var w = s.RealSize(s.InnerWidth, "Links", "Rechts");
        var d = s.RealSize(s.InnerDepth, "Vorne", "Hinten");
        var h = s.RealSize(s.InnerHeight, "Oben", "Unten");
        InfoText.Text = string.Format(CultureInfo.GetCultureInfo("de-AT"),
            "Innen: {0:0.##} × {1:0.##} × {2:0.##} mm\nAußen: {3:0.##} × {4:0.##} × {5:0.##} mm\nPlan: {6:0} × {7:0} mm",
            w.Inner, d.Inner, h.Inner, w.Outer, d.Outer, h.Outer, _plan.Width, _plan.Height);
    }

    // ---- Platz des Chats ----

    /// <summary>Der Chat liegt über der Anzeige oder links im Bedienbereich; ein Element darf in WPF nur einen Platz haben.</summary>
    private void PlaceChat()
    {
        bool inPanel = _settings.Chat.Place == ChatPlace.Panel;
        if (inPanel)
        {
            FloatingChat.Content = null;
            PanelChat.Content = _chat;
        }
        else
        {
            PanelChat.Content = null;
            FloatingChat.Content = _chat;
        }
        PanelChat.Visibility = inPanel ? Visibility.Visible : Visibility.Collapsed;
        FloatingChat.Visibility = inPanel ? Visibility.Collapsed : Visibility.Visible;
        _chat.CanResize = !inPanel;
        SizeChat();
    }

    private void SizeChat()
    {
        double width = ViewArea.ActualWidth, height = ViewArea.ActualHeight;
        if (width < 1 || height < 1) return;
        ChatLayout chat = _settings.Chat;
        RectMm b = chat.Bounds(width, height);
        if (chat.Place != ChatPlace.Panel)
        {
            Canvas.SetLeft(FloatingChat, b.X0);
            Canvas.SetTop(FloatingChat, b.Y0);
            FloatingChat.Width = b.X1 - b.X0;
            FloatingChat.Height = b.Y1 - b.Y0;
        }

        // Füllt der Chat einen ganzen Rand, rückt die Anzeige zur Seite
        const double gap = 8;
        Displays.Margin = !chat.ReservesSpace ? new Thickness() : chat.Place switch
        {
            ChatPlace.Top => new Thickness(0, b.Y1 + gap, 0, 0),
            ChatPlace.Bottom => new Thickness(0, 0, 0, height - b.Y0 + gap),
            ChatPlace.Left => new Thickness(b.X1 + gap, 0, 0, 0),
            _ => new Thickness(0, 0, width - b.X0 + gap, 0),
        };
    }

    private void OnAreaSize(object sender, SizeChangedEventArgs e) => SizeChat();

    private void OnPanelResized(object sender, DragCompletedEventArgs e) => _settings.PanelWidth = PanelColumn.ActualWidth;

    /// <summary>So läge der Chat, wenn er jetzt losgelassen würde.</summary>
    private ChatLayout DropTarget(MouseEventArgs e, Point grab)
    {
        Point p = e.GetPosition(ViewArea);
        double width = ViewArea.ActualWidth, height = ViewArea.ActualHeight;
        ChatLayout layout = _settings.Chat.Clone();
        // War der Chat breiter angedockt, soll das kleinere Fenster trotzdem unter der Maus liegen
        layout.Drop(ChatLayout.Target(p.X, p.Y, width, height),
            p.X - Math.Min(grab.X, layout.Width / 2), p.Y - Math.Min(grab.Y, 30), width, height);
        return layout;
    }

    private void ShowGhost(ChatLayout target)
    {
        Rect shown;
        if (target.Place == ChatPlace.Panel)
        {
            Point top = MeasureBox.TranslatePoint(new Point(0, MeasureBox.ActualHeight + 8), DragLayer);
            Point bottom = LeftScroll.TranslatePoint(new Point(LeftScroll.ActualWidth, LeftScroll.ActualHeight), DragLayer);
            shown = new Rect(top, new Point(bottom.X, Math.Max(bottom.Y, top.Y + 40)));
        }
        else
        {
            RectMm b = target.Bounds(ViewArea.ActualWidth, ViewArea.ActualHeight);
            Point origin = ViewArea.TranslatePoint(new Point(b.X0, b.Y0), DragLayer);
            shown = new Rect(origin, new Size(b.X1 - b.X0, b.Y1 - b.Y0));
        }
        Canvas.SetLeft(Ghost, shown.X);
        Canvas.SetTop(Ghost, shown.Y);
        Ghost.Width = shown.Width;
        Ghost.Height = shown.Height;
        Ghost.Visibility = Visibility.Visible;
    }

    private void ApplyDrop(ChatLayout target)
    {
        Ghost.Visibility = Visibility.Collapsed;
        _settings.Chat = target;
        PlaceChat();
    }

    private void UpdateToggle()
    {
        ToggleButton.Content = _show3D ? "2D-Plan anzeigen" : "3D-Ansicht anzeigen";
        PlanArea.Visibility = _show3D ? Visibility.Collapsed : Visibility.Visible;
        Area3D.Visibility = _show3D ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        _show3D = !_show3D;
        UpdateToggle();
    }

    private void OnOutside(object sender, RoutedEventArgs e)
    {
        _settings.Box.Outside = OutsideBox.IsChecked == true;
        Recalculate();
    }

    private void OnDimensions(object sender, RoutedEventArgs e)
    {
        _settings.ShowDimensions = DimensionBox.IsChecked == true;
        Recalculate();
    }

    private void OnDimensionKind(object sender, SelectionChangedEventArgs e)
    {
        if (DimensionKind.SelectedIndex < 0 || DimensionKind.SelectedIndex == (int)_settings.Dimensions) return;
        _settings.Dimensions = (DimensionMode)DimensionKind.SelectedIndex;
        Recalculate();
    }

    private void OnMeasure(object sender, RoutedEventArgs e)
    {
        bool on = MeasureBox.IsChecked == true;
        MeasureHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PlanArea.Measuring = on;
        BoxArea.Measuring = on;
    }

    private void OnExplode(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Kann schon beim Aufbau der Oberfläche kommen, bevor BoxArea existiert
        if (BoxArea != null) BoxArea.Explode = e.NewValue;
    }

    private void OnSave(object sender, RoutedEventArgs e) => Save();
    private void OnSaveAs(object sender, RoutedEventArgs e) => SaveAs();
    private void OnBack(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
    private void OnPresets(object sender, RoutedEventArgs e) => PresetsRequested?.Invoke();

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (_plan == null) return;
        BoxSettings s = _settings.Box;
        var dialog = new SaveFileDialog
        {
            Filter = "SVG-Datei (*.svg)|*.svg",
            DefaultExt = ".svg",
            FileName = _design.FilePath != null ? _design.Name + ".svg"
                : string.Create(CultureInfo.InvariantCulture, $"Kiste_{s.Width:0.##}x{s.Depth:0.##}x{s.Height:0.##}.svg"),
        };
        if (dialog.ShowDialog(Application.Current.MainWindow) == true)
            WriteFile(dialog.FileName, SvgExporter.Export(_plan, LabelGeometry.Outline));
    }

    private void OnExportStep(object sender, RoutedEventArgs e)
    {
        BoxSettings s = _settings.Box;
        if (_parts.All(p => p.Loops.Count == 0)) return;
        string name = _design.FilePath != null ? _design.Name
            : string.Create(CultureInfo.InvariantCulture, $"Kiste_{s.Width:0.##}x{s.Depth:0.##}x{s.Height:0.##}");
        var dialog = new SaveFileDialog { Filter = "STEP-Datei (*.step)|*.step", DefaultExt = ".step", FileName = name + ".step" };
        if (dialog.ShowDialog(Application.Current.MainWindow) == true)
            WriteFile(dialog.FileName, StepExporter.Export(_parts, s, Path.GetFileNameWithoutExtension(dialog.FileName)));
    }

    private static void WriteFile(string path, string content)
    {
        try
        {
            File.WriteAllText(path, content, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Application.Current.MainWindow, "Speichern nicht möglich: " + ex.Message, "BullBox",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
