using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using BullBox.Core;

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

    public PresetsView(AppSettings settings, bool forDesign)
    {
        _settings = settings;
        _forDesign = forDesign;
        InitializeComponent();
        TitleText.Text = forDesign ? "Einstellungen dieses Entwurfs" : "Voreinstellungen für neue Boxen";
        AsDefaultButton.Visibility = forDesign ? Visibility.Visible : Visibility.Collapsed;

        const string perThickness = "× Material";
        Add(DefaultFields, "Materialstärke", "mm", null, s => s.Thickness, (s, v) => s.Thickness = v);
        Add(DefaultFields, "Abbrand", "mm", "Halbe Schnittbreite des Lasers. Größere Werte ergeben einen festeren Sitz.", s => s.Burn, (s, v) => s.Burn = v);
        Add(DefaultFields, "Referenzmaß", "mm", "Rechteck zum Nachmessen, ohne Abbrandkorrektur. 0 schaltet es aus.", s => s.Reference, (s, v) => s.Reference = v);
        Add(DefaultFields, "Haltestege", "mm", "Breite der Stege, die die Teile im Material halten. 0 schaltet sie aus.", s => s.Tabs, (s, v) => s.Tabs = v);

        Add(FingerFields, "Zinkenbreite", perThickness, null, s => s.Finger, (s, v) => s.Finger = v);
        Add(FingerFields, "Abstand zwischen den Zinken", perThickness, null, s => s.Space, (s, v) => s.Space = v);
        Add(FingerFields, "Randabstand", "× Abstand", "Platz an beiden Enden zusammen, mindestens.", s => s.SurroundingSpaces, (s, v) => s.SurroundingSpaces = v);
        Add(FingerFields, "Spiel", perThickness, "Zusätzliche Luft in den Aussparungen.", s => s.Play, (s, v) => s.Play = v);
        Add(FingerFields, "Zusatzlänge", perThickness, "Überstand der Zinken zum Abschleifen der Brandspuren.", s => s.ExtraLength, (s, v) => s.ExtraLength = v);

        LoadValues();
    }

    private void Add(Panel target, string label, string unit, string? hint,
        Func<BoxSettings, double> get, Action<BoxSettings, double> set)
    {
        var field = new NumberField(label, unit, hint, () => get(Target), v => set(Target, v), Check);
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
        Target = new BoxSettings { Width = old.Width, Depth = old.Depth, Height = old.Height, Outside = old.Outside, Cutouts = old.Cutouts };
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
