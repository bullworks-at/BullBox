using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Einstiegsseite mit den Boxentypen und den letzten Entwürfen. Weitere Typen kommen als zusätzliche Kacheln dazu.</summary>
public partial class StartView : UserControl
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");
    private readonly AppSettings _settings;
    private readonly DesignSession _design;

    public event Action? BoxSelected;
    public event Action? PresetsRequested;
    public event Action? OpenRequested;
    public event Action<string>? RecentSelected;

    public StartView(AppSettings settings, DesignSession design)
    {
        _settings = settings;
        _design = design;
        InitializeComponent();
        RefreshRecent();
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
        try
        {
            BoxSettings s = DesignFile.Read(path);
            details = string.Format(German, "{0:0.##} × {1:0.##} × {2:0.##} mm {3}, Material {4:0.##} mm",
                s.Width, s.Depth, s.Height, s.Outside ? "außen" : "innen", s.Thickness);
            details += "   ·   " + File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm", German);
        }
        catch (DesignException e)
        {
            details = e.Message;
            usable = false;
        }

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(path), FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap });
        var folder = new TextBlock { Text = Path.GetDirectoryName(path), TextTrimming = TextTrimming.CharacterEllipsis };
        folder.SetResourceReference(StyleProperty, "Note");
        folder.TextWrapping = TextWrapping.NoWrap;
        text.Children.Add(folder);

        var open = new Button
        {
            Content = text,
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

    private void OnClosedBox(object sender, RoutedEventArgs e) => BoxSelected?.Invoke();
    private void OnPresets(object sender, RoutedEventArgs e) => PresetsRequested?.Invoke();
    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
}
