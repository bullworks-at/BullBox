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

    /// <summary>Meldung für die Fußzeile.</summary>
    public event Action<string>? Reported;

    public EditorView(AppSettings settings, DesignSession design)
    {
        _settings = settings;
        _design = design;
        InitializeComponent();

        AddField(Fields, "Breite", () => _settings.Box.Width, v => _settings.Box.Width = v);
        AddField(Fields, "Tiefe", () => _settings.Box.Depth, v => _settings.Box.Depth = v);
        AddField(Fields, "Höhe", () => _settings.Box.Height, v => _settings.Box.Height = v);
        AddField(BoardFields, "Spalten", () => _settings.Box.Columns, v => _settings.Box.Columns = v,
            "Zahl der senkrechten Lochspalten, alle 20 mm eine. Benachbarte Spalten sind versetzt.\n\nDie Zahl muss ungerade sein, eine gerade erhöht BullBox um eins. So sind alle Ecken gleich und das Raster läuft über angrenzende Platten weiter.\n\nPlattenbreite = (Spalten − 1) × 20 mm + Rand links + Rand rechts. Wie bei IKEA: 17 für 36 cm, 27 für 56 cm, 37 für 76 cm.",
            Pegboard.NextOdd);
        AddField(BoardFields, "Reihen", () => _settings.Box.Rows, v => _settings.Box.Rows = v,
            "Zahl der waagrechten Lochreihen, alle 20 mm eine. In einer Reihe liegen die Löcher 40 mm auseinander, die nächste Reihe ist um 20 mm versetzt.\n\nDie Zahl muss ungerade sein, eine gerade erhöht BullBox um eins.\n\nPlattenhöhe = (Reihen − 1) × 20 mm + Rand oben + Rand unten. Wie bei IKEA: 17 mit 30 mm Rand oben für 37 cm, 27 mit 20 mm Rand oben für 56 cm.",
            Pegboard.NextOdd);
        AddField(BoardFields, "Radius", () => _settings.Box.CornerRadius, v => _settings.Box.CornerRadius = v,
            "Rundung der vier Plattenecken in mm. 0 ergibt scharfe Ecken, höchstens 20 mm sind möglich.");
        var standard = new BoxSettings();
        AddField(MarginFields, "Oben", () => _settings.Box.TopMargin, v => _settings.Box.TopMargin = v, standard: standard.TopMargin);
        AddField(MarginFields, "Unten", () => _settings.Box.BottomMargin, v => _settings.Box.BottomMargin = v, standard: standard.BottomMargin);
        AddField(MarginFields, "Links", () => _settings.Box.LeftMargin, v => _settings.Box.LeftMargin = v, standard: standard.LeftMargin);
        AddField(MarginFields, "Rechts", () => _settings.Box.RightMargin, v => _settings.Box.RightMargin = v, standard: standard.RightMargin);
        AddField(SlopeFields, "Höhe vorne", () => _settings.Box.FrontHeight, v => _settings.Box.FrontHeight = v,
            "Höhe der senkrechten Vorderwand. Darüber beginnt die Schräge.");
        AddField(SlopeFields, "Tiefe oben", () => _settings.Box.TopDepth, v => _settings.Box.TopDepth = v,
            "Tiefe des waagrechten Deckels, von der Rückwand bis zum Beginn der Schräge.");

        _chat = new ChatPanel(_settings, box =>
        {
            _settings.Box = box;
            Reload();
        });
        _chat.Unselected += item => BoxArea.Unselect(item);
        BoxArea.SelectionChanged += () => _chat.ShowSelection(BoxArea.Selection);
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
        BoxArea.ClearSelection();
        Reload();
        PlanArea.ResetView();
        BoxArea.ResetView();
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
                : DefaultName(s),
            InitialDirectory = StartFolder(),
        };
        return dialog.ShowDialog(Application.Current.MainWindow) == true && SaveTo(dialog.FileName);
    }

    private static string DefaultName(BoxSettings s) => $"{s.Type.Title()} {s.SizeText(CultureInfo.InvariantCulture, "x")}";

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
        Reported?.Invoke("Gespeichert: " + path);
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
        TypeText.Text = _settings.Box.Type.Title();
        SandBox.IsChecked = _settings.Box.SandFingers;
        SlopePanel.Visibility = _settings.Box.Type == BoxType.Slanted ? Visibility.Visible : Visibility.Collapsed;
        bool board = _settings.Box.Type == BoxType.Pegboard;
        BoardFields.Visibility = MarginPanel.Visibility = board ? Visibility.Visible : Visibility.Collapsed;
        SizePanel.Visibility = SandPanel.Visibility = OutsideBox.Visibility = DimensionKind.Visibility = ExplodePanel.Visibility =
            board ? Visibility.Collapsed : Visibility.Visible;
        if (board) ExplodeSlider.Value = 0;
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

            if (!_settings.Box.AffectsNeighbours(cutout)) continue;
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

    private void AddField(Panel target, string label, Func<double> get, Action<double> set, string? info = null,
        Func<double, double>? correct = null, double? standard = null)
    {
        var field = new NumberField(label, null, info, get, set, Recalculate, correct, standard);
        _fields.Add(field);
        if (ReferenceEquals(target, MarginFields)) field.Margin = new Thickness(0, 0, 8, 12); // steht in zwei Zeilen
        target.Children.Add(field);
    }

    private void Recalculate()
    {
        UpdateName();
        BoxSettings s = _settings.Box;
        ThicknessText.Text = string.Format(CultureInfo.GetCultureInfo("de-AT"), "{0:0.##} mm", s.Thickness);
        string? error = s.Validate();
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = StepButton.IsEnabled = error == null;
        DimensionKind.IsEnabled = _settings.ShowDimensions;
        if (error != null) return; // letzte gültige Ansicht stehen lassen

        List<Part> parts = _parts = BoxTypes.Build(s);
        _plan = Plan.Create(parts, s);

        // Für die Maßlinien stehen die Platten am Bildschirm weiter auseinander, der SVG-Export bleibt platzsparend
        DimensionMode? dimensions = !_settings.ShowDimensions ? null : s.Type == BoxType.Pegboard ? DimensionMode.Outer : _settings.Dimensions;
        bool spread = dimensions is DimensionMode.Outer or DimensionMode.Both;
        PlanArea.Show(spread ? Plan.Create(parts, s, 26) : _plan, dimensions);
        BoxArea.Show(parts, s, dimensions);

        if (s.Type == BoxType.Pegboard)
        {
            ShowBoardInfo(s);
            return;
        }
        var w = s.RealSize(s.InnerWidth, "Links", "Rechts");
        var d = s.RealSize(s.InnerDepth, "Vorne", "Hinten");
        var h = s.RealSize(s.InnerHeight, "Oben", "Unten");
        InfoText.Text = string.Format(CultureInfo.GetCultureInfo("de-AT"),
            "Innen: {0:0.##} × {1:0.##} × {2:0.##} mm\nAußen: {3:0.##} × {4:0.##} × {5:0.##} mm\nPlan: {6:0} × {7:0} mm",
            w.Inner, d.Inner, h.Inner, w.Outer, d.Outer, h.Outer, _plan.Width, _plan.Height);
        if (s.Type == BoxType.Slanted)
            InfoText.Text += string.Format(CultureInfo.GetCultureInfo("de-AT"), "\nSchräge: {0:0.#}° geneigt, innen {1:0.##} mm lang",
                s.SlopeAngle * 180 / Math.PI, s.SlopeLength);
    }

    private void ShowBoardInfo(BoxSettings s)
    {
        var de = CultureInfo.GetCultureInfo("de-AT");
        string? original = Pegboard.OriginalSize(s);
        InfoText.Text = string.Format(de, "Platte: {0:0.##} × {1:0.##} mm{2}\nLöcher: {3} Stück, 5 × 15 mm\nPlan: {4:0} × {5:0} mm",
            s.InnerWidth, s.InnerHeight, original == null ? "" : $" (wie IKEA {original})", Pegboard.Slots(s).Count, _plan!.Width, _plan.Height);
        if (Math.Abs(s.Thickness - Pegboard.OriginalThickness) > 0.3)
            InfoText.Text += string.Format(de, "\nMaterial {0:0.##} mm: Das IKEA-Zubehör ist für 5 mm gemacht und passt dann vielleicht nicht.", s.Thickness);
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

    /// <summary>Die sichtbare Ansicht, für die 3D-Maus.</summary>
    public INavigationView ActiveView => _show3D ? BoxArea : PlanArea;

    public event Action? ViewChanged;

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        _show3D = !_show3D;
        UpdateToggle();
        ViewChanged?.Invoke();
    }

    private void OnOutside(object sender, RoutedEventArgs e)
    {
        _settings.Box.Outside = OutsideBox.IsChecked == true;
        Recalculate();
    }

    private void OnSand(object sender, RoutedEventArgs e)
    {
        _settings.Box.SandFingers = SandBox.IsChecked == true;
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
                : DefaultName(s) + ".svg",
        };
        if (dialog.ShowDialog(Application.Current.MainWindow) == true)
            WriteFile(dialog.FileName, SvgExporter.Export(_plan, LabelGeometry.Outline));
    }

    private void OnExportStep(object sender, RoutedEventArgs e)
    {
        BoxSettings s = _settings.Box;
        if (_parts.All(p => p.Loops.Count == 0)) return;
        string name = _design.FilePath != null ? _design.Name
            : DefaultName(s);
        var dialog = new SaveFileDialog { Filter = "STEP-Datei (*.step)|*.step", DefaultExt = ".step", FileName = name + ".step" };
        if (dialog.ShowDialog(Application.Current.MainWindow) == true)
            WriteFile(dialog.FileName, StepExporter.Export(_parts, s, Path.GetFileNameWithoutExtension(dialog.FileName)));
    }

    private void WriteFile(string path, string content)
    {
        try
        {
            File.WriteAllText(path, content, new UTF8Encoding(false));
            Reported?.Invoke("Exportiert: " + path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Application.Current.MainWindow, "Speichern nicht möglich: " + ex.Message, "BullBox",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
