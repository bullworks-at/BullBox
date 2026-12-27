using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BullBox.Views;

/// <summary>Kleines Info-Symbol. Ein Klick zeigt die Beschreibung, ein weiterer Klick oder Esc schließt sie.</summary>
public sealed class InfoIcon : Grid
{
    private readonly Button _button;
    private readonly Popup _popup;
    private readonly TextBlock _title = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };

    public InfoIcon()
    {
        VerticalAlignment = VerticalAlignment.Center;
        _button = new Button
        {
            Width = 24,
            Height = 24,
            Content = new TextBlock
            {
                Text = "\uE946",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 14,
            },
        };
        _button.SetResourceReference(StyleProperty, "PlainIconButton");
        _title.SetResourceReference(StyleProperty, "H3");

        var content = new StackPanel();
        content.Children.Add(_title);
        content.Children.Add(_text);
        var frame = new Border
        {
            Width = 320,
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 4, 0, 0),
            BorderThickness = new Thickness(1),
            Child = content,
        };
        frame.SetResourceReference(Border.BackgroundProperty, "bw-panel");
        frame.SetResourceReference(Border.BorderBrushProperty, "bw-line");
        frame.SetResourceReference(Border.CornerRadiusProperty, "bw-radius-large");

        _popup = new Popup
        {
            PlacementTarget = _button,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = frame,
        };
        // Solange die Beschreibung offen ist, soll ein Klick auf das Symbol sie nur schließen
        _popup.Opened += (_, _) => _button.IsHitTestVisible = false;
        _popup.Closed += (_, _) => _button.IsHitTestVisible = true;
        _button.Click += (_, _) => _popup.IsOpen = !_popup.IsOpen;
        _button.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !_popup.IsOpen) return;
            _popup.IsOpen = false;
            e.Handled = true;
        };

        Children.Add(_button);
        Children.Add(_popup);
    }

    public string Title
    {
        get => _title.Text;
        set
        {
            _title.Text = value;
            AutomationProperties.SetName(_button, "Info zu " + value);
        }
    }

    public string Text
    {
        get => _text.Text;
        set
        {
            _text.Text = value;
            AutomationProperties.SetHelpText(_button, value);
        }
    }
}
