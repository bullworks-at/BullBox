using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Einstiegsseite mit den Boxentypen und den letzten Entwürfen. Weitere Typen kommen als zusätzliche Kacheln dazu.</summary>
public partial class StartView : UserControl
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");
    private readonly AppSettings _settings;
    private readonly DesignSession _design;

    public event Action<BoxType>? BoxSelected;
    public event Action? PresetsRequested;
    public event Action? OpenRequested;
    public event Action? UpdateRequested;
    public event Action<string>? RecentSelected;

    public StartView(AppSettings settings, DesignSession design)
    {
        _settings = settings;
        _design = design;
        InitializeComponent();
        VersionText.Text = "Version " + Updater.CurrentVersion;
        ShowUpdate(null);
    }

    /// <summary>Knopf oben rechts: mit neuer Version hervorgehoben, sonst führt er zum Projekt auf GitHub.</summary>
    public void ShowUpdate(string? error)
    {
        string? newer = _settings.Update.Newer;
        string tip = newer != null ? $"Neue Version {newer} verfügbar"
            : "Projekt auf GitHub öffnen" + (error != null ? $" (Update-Prüfung: {error})" : "");
        UpdateButton.ToolTip = tip;
        AutomationProperties.SetName(UpdateButton, tip);
        UpdateDot.Visibility = newer != null ? Visibility.Visible : Visibility.Collapsed;
        if (newer != null)
        {
            UpdateButton.SetResourceReference(ForegroundProperty, "bw-ink");
            UpdateButton.SetResourceReference(BorderBrushProperty, "bw-accent");
        }
        else
        {
            UpdateButton.ClearValue(ForegroundProperty);
            UpdateButton.ClearValue(BorderBrushProperty);
        }
    }

    private void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (_settings.Update.Newer != null) UpdateRequested?.Invoke();
        else Browser.Open(Updater.RepoUrl);
    }

    /// <summary>Baut die Liste der letzten Entwürfe neu auf.</summary>
    public void RefreshRecent()
    {
        RecentList.Children.Clear();
        foreach (string path in _settings.Recent.ToList()) RecentList.Children.Add(RecentRow(path));
        EmptyText.Visibility = _settings.Recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private UIElement RecentRow(string path)
    {
        string details;
        bool usable = true;
        var picture = new Image
        {
            Width = Thumbnail.Width,
            Height = Thumbnail.Height,
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        try
        {
            BoxSettings s = DesignFile.Read(path);
            details = string.Format(German, "{0} mm{1}, Material {2:0.##} mm", s.SizeText(German, " × "),
                s.Type == BoxType.Pegboard ? "" : s.Outside ? " außen" : " innen", s.Thickness);
            ShowPicture(picture, path, s);
            details = s.Type.Title() + "   ·   " + details + "   ·   " + File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm", German);
        }
        catch (DesignException e)
        {
            details = e.Message;
            usable = false;
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(path), FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap });
        var folder = new TextBlock { Text = Path.GetDirectoryName(path), TextTrimming = TextTrimming.CharacterEllipsis };
        folder.SetResourceReference(StyleProperty, "Note");
        folder.TextWrapping = TextWrapping.NoWrap;
        text.Children.Add(folder);

        var content = new DockPanel();
        DockPanel.SetDock(picture, Dock.Left);
        content.Children.Add(picture);
        content.Children.Add(text);

        var open = new Button
        {
            Content = content,
            IsEnabled = usable,
            MinWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            ToolTip = path,
        };
        open.SetResourceReference(StyleProperty, "CardButton");
        open.Click += (_, _) => RecentSelected?.Invoke(path);

        var forget = new Button { Content = "✕", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Aus der Liste entfernen, die Datei bleibt erhalten" };
        forget.SetResourceReference(StyleProperty, "IconButton");
        forget.Click += (_, _) =>
        {
            _design.Forget(path);
            RefreshRecent();
        };

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(forget, Dock.Right);
        row.Children.Add(forget);
        row.Children.Add(open);
        return row;
    }

    /// <summary>Trägt das 3D-Bild nach, sobald es fertig ist. Bis dahin bleibt sein Platz frei, damit nichts springt.</summary>
    private static async void ShowPicture(Image target, string path, BoxSettings box) => target.Source = await Thumbnail.Load(path, box);

    private void OnClosedBox(object sender, RoutedEventArgs e) => BoxSelected?.Invoke(BoxType.Closed);
    private void OnSlantedBox(object sender, RoutedEventArgs e) => BoxSelected?.Invoke(BoxType.Slanted);
    private void OnPegboard(object sender, RoutedEventArgs e) => BoxSelected?.Invoke(BoxType.Pegboard);
    private void OnPresets(object sender, RoutedEventArgs e) => PresetsRequested?.Invoke();
    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
}
