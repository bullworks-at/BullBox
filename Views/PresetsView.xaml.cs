using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using BullBox.Core;
using Bullworks.Design;

namespace BullBox.Views;

/// <summary>Seite mit Standardeinstellungen, Fingerzinken und Claude.</summary>
public partial class PresetsView : UserControl
{
    private readonly AppSettings _settings;
    private readonly List<NumberField> _fields = new();
    private readonly bool _forDesign;
    private bool _loading = true;

    /// <summary>Aus dem Editor heraus gelten die Werte für den Entwurf, von der Startseite für neue Boxen.</summary>
    private BoxSettings Target
    {
        get => _forDesign ? _settings.Box : _settings.Defaults;
        set
        {
            if (_forDesign) _settings.Box = value;
            else _settings.Defaults = value;
        }
    }

    public event Action? Done;

    public PresetsView(AppSettings settings, bool forDesign, bool spaceMouse)
    {
        _settings = settings;
        _forDesign = forDesign;
        InitializeComponent();
        TitleText.Text = forDesign ? "Einstellungen dieses Entwurfs" : "Voreinstellungen für neue Boxen";
        SpaceMouseText.Text = spaceMouse
            ? "Mit der 3Dconnexion-Software verbunden. Geschwindigkeit, Richtungen und Tasten stellst du dort ein, während BullBox im Vordergrund ist."
            : "Keine Verbindung zur 3Dconnexion-Software. Für eine 3D-Maus muss 3DxWare 10 installiert sein.";
        AsDefaultButton.Visibility = forDesign ? Visibility.Visible : Visibility.Collapsed;

        const string perThickness = "× Material";
        Add(DefaultFields, "Materialstärke", "mm",
            "Dicke der Platten, aus denen du schneidest. Miss sie mit dem Messschieber nach, denn 3-mm-Platten sind oft etwas dünner oder dicker.\n\nDavon hängen auch die Zinken ab: Ihre Länge entspricht der Materialstärke, und die Werte bei „Fingerzinken“ mit „× Material“ sind ein Vielfaches davon.",
            s => s.Thickness, (s, v) => s.Thickness = v);
        Add(DefaultFields, "Abbrand", "mm",
            "Der Laser verbrennt einen schmalen Streifen Material. Hier steht die halbe Breite dieses Schnitts. BullBox rückt die Schnittlinien um diesen Wert nach außen, damit die Teile ihr richtiges Maß behalten.\n\nGrößere Werte ergeben einen festeren Sitz, kleinere einen lockereren. Den passenden Wert findest du mit dem Referenzmaß.",
            s => s.Burn, (s, v) => s.Burn = v);
        Add(DefaultFields, "Referenzmaß", "mm",
            "Länge eines Test-Rechtecks, das mit auf den Plan kommt. Es wird ohne Abbrandkorrektur geschnitten.\n\nMiss es nach dem Schneiden: Die Differenz geteilt durch 2 ist dein Abbrand. Beispiel: 100 mm eingestellt, 99,8 mm gemessen, ergibt 0,1 mm Abbrand.\n\n0 lässt das Rechteck weg.",
            s => s.Reference, (s, v) => s.Reference = v);
        Add(DefaultFields, "Haltestege", "mm",
            "Breite der kleinen Stege, die nicht durchgeschnitten werden. Sie halten die Teile in der Platte, damit nichts herausfällt oder verkantet. Jedes Teil bekommt bis zu zwei davon, an seinen längsten geraden Kanten. Nach dem Schneiden brichst du sie heraus.\n\n0 schaltet sie aus, höchstens 10 mm sind möglich.",
            s => s.Tabs, (s, v) => s.Tabs = v);
        Add(FingerFields, "Zinkenbreite", perThickness,
            "Breite eines Zinkens als Vielfaches der Materialstärke. Beispiel: 2 bei 3 mm Material ergibt 6 mm breite Zinken.\n\nSchmale Zinken geben mehr Klebefläche, breite sind schneller geschnitten und brechen nicht so leicht.",
            s => s.Finger, (s, v) => s.Finger = v);
        Add(FingerFields, "Abstand zwischen den Zinken", perThickness,
            "Lücke zwischen zwei Zinken als Vielfaches der Materialstärke. Beispiel: 2 bei 3 mm Material ergibt 6 mm Abstand.\n\nIst der Wert gleich groß wie die Zinkenbreite, wird die Kante gleichmäßig aufgeteilt.",
            s => s.Space, (s, v) => s.Space = v);
        Add(FingerFields, "Randabstand", "× Abstand",
            "Platz, der an den Enden einer Kante mindestens ohne Zinken bleibt, beide Enden zusammen gerechnet. Der Wert ist ein Vielfaches des Zinkenabstands.\n\nBeispiel: 2 lässt an jedem Ende mindestens einen ganzen Abstand frei. Größere Werte machen die Ecken stabiler, dafür gibt es weniger Zinken.",
            s => s.SurroundingSpaces, (s, v) => s.SurroundingSpaces = v);
        Add(FingerFields, "Spiel", perThickness,
            "Zusätzliche Luft in den Aussparungen als Vielfaches der Materialstärke. Jede Aussparung wird insgesamt um diesen Wert breiter. Beispiel: 0,05 bei 3 mm Material ergibt 0,15 mm mehr Platz.\n\n0 passt meistens. Erhöhe den Wert, wenn sich die Teile nur schwer zusammenstecken lassen.",
            s => s.Play, (s, v) => s.Play = v);
        Add(FingerFields, "Zusatzlänge", perThickness,
            "Verlängert die Zinken, damit sie außen etwas überstehen. Der Wert ist ein Vielfaches der Materialstärke. Beispiel: 0,1 bei 3 mm Material ergibt 0,3 mm Überstand.\n\nDen Überstand schleifst du nach dem Kleben bündig ab, dabei verschwinden auch die Brandspuren. 0 schließt bündig ab.",
            s => s.ExtraLength, (s, v) => s.ExtraLength = v);

        LoadValues();
    }

    private void Add(Panel target, string label, string unit, string info,
        Func<BoxSettings, double> get, Action<BoxSettings, double> set)
    {
        var field = new NumberField(label, unit, info, () => get(Target), v => set(Target, v), Check);
        _fields.Add(field);
        target.Children.Add(field);
    }

    private void LoadValues()
    {
        _loading = true;
        foreach (NumberField field in _fields) field.Refresh();
        CornerBox.SelectedIndex = (int)Target.InnerCorners;
        ThemeBox.SelectedIndex = (int)_settings.Theme;
        LabelsBox.IsChecked = Target.Labels;
        ClaudeModelBox.Text = _settings.ClaudeModel;
        _loading = false;
        Check();
    }

    private void Check()
    {
        // Nur ein Hinweis: der Fehler kann auch an den Maßen liegen, die im Editor stehen
        ErrorText.Text = Target.Validate() ?? "";
    }

    private void OnCorner(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) Target.InnerCorners = (InnerCorner)CornerBox.SelectedIndex;
    }

    private void OnTheme(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedIndex < 0) return;
        _settings.Theme = (AppTheme)ThemeBox.SelectedIndex;
        ThemeManager.Apply(_settings.Theme);
    }

    private void OnLabels(object sender, RoutedEventArgs e) => Target.Labels = LabelsBox.IsChecked == true;

    private void OnReset(object sender, RoutedEventArgs e)
    {
        // Maße der Box bleiben, nur die Voreinstellungen werden zurückgesetzt
        BoxSettings old = Target;
        Target = new BoxSettings { Type = old.Type, FrontHeight = old.FrontHeight, TopDepth = old.TopDepth, SandFingers = old.SandFingers,
            Columns = old.Columns, Rows = old.Rows, CornerRadius = old.CornerRadius, TopMargin = old.TopMargin,
            BottomMargin = old.BottomMargin, LeftMargin = old.LeftMargin, RightMargin = old.RightMargin, Width = old.Width, Depth = old.Depth, Height = old.Height, Outside = old.Outside,
            Drawer = old.Drawer, WidthMode = old.WidthMode, DepthMode = old.DepthMode, HeightMode = old.HeightMode, Cutouts = old.Cutouts };
        if (Target.Type == BoxType.Pegboard) (Target.Thickness, Target.Labels) = (Pegboard.OriginalThickness, false);
        _settings.ClaudeModel = ClaudeModelBox.Text.Trim();
        LoadValues();
    }

    private void OnAsDefault(object sender, RoutedEventArgs e)
    {
        string? error = Target.AsDefaults().Validate();
        if (error == null) _settings.Defaults = Target.AsDefaults();
        AsDefaultButton.Content = error == null ? "Übernommen ✓" : "Nicht möglich";
        if (error != null) ErrorText.Text = error;
    }

    private void OnDone(object sender, RoutedEventArgs e)
    {
        _settings.ClaudeModel = ClaudeModelBox.Text.Trim();
        Done?.Invoke();
    }
}
