using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BullBox.Views;

/// <summary>
/// Beschriftetes Zahlenfeld. Nimmt Komma und Punkt an und meldet nur gültige Zahlen weiter.
/// Ohne Einheit wird es schmal, damit mehrere nebeneinander passen. Mit standard steht daneben ein Symbol zum Zurücksetzen.
/// </summary>
public sealed class NumberField : StackPanel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");

    private readonly TextBox _box = new() { MinWidth = 40 };
    private readonly Func<double> _get;
    private readonly double? _standard;
    private Button? _reset;
    private bool _loading;

    public NumberField(string label, string? unit, string? info, Func<double> get, Action<double> set, Action changed,
        Func<double, double>? correct = null, double? standard = null)
    {
        _get = get;
        _standard = standard;
        Margin = unit == null ? new Thickness(0, 0, 8, 0) : new Thickness(0, 0, 0, 10);

        // Mit Einheit steht die Beschriftung links wie in der Designvorlage, die schmalen Felder nebeneinander haben sie darüber
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(StyleProperty, "FieldLabel");
        InfoIcon? icon = info == null ? null : new InfoIcon { Title = label, Text = info, Margin = new Thickness(4, 0, 0, 0) };
        if (unit == null)
        {
            var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            title.Children.Add(text);
            if (icon != null) title.Children.Add(icon);
            Children.Add(title);
        }

        if (unit == null)
        {
            if (standard is double original)
            {
                _reset = ResetButton(label, original);
                _reset.Click += (_, _) =>
                {
                    set(original);
                    Refresh();
                    changed();
                };
                var line = new DockPanel();
                DockPanel.SetDock(_reset, Dock.Right);
                line.Children.Add(_reset);
                line.Children.Add(_box);
                Children.Add(line);
            }
            else Children.Add(_box);
        }
        else
        {
            text.Width = 104;
            _box.Width = 110;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(text);
            row.Children.Add(new Border { Width = 30, Child = icon });
            _box.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(_box);
            row.Children.Add(new TextBlock { Text = unit, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            Children.Add(row);
        }

        Refresh();
        _box.TextChanged += (_, _) =>
        {
            if (_loading) return;
            bool ok = double.TryParse(_box.Text.Trim().Replace(',', '.'),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value);
            if (ok)
            {
                _box.ClearValue(Control.BorderBrushProperty);
                set(value);
                UpdateReset();
                changed();
            }
            else
            {
                _box.SetResourceReference(Control.BorderBrushProperty, "bw-danger");
                if (_reset != null) _reset.IsEnabled = true;
            }
        };
        // Ungültige Eingaben beim Verlassen durch den letzten gültigen Wert ersetzen
        // correct macht aus einer Zahl, die hier nicht erlaubt ist, die nächste passende
        _box.LostKeyboardFocus += (_, _) =>
        {
            double value = _get();
            if (correct != null && correct(value) != value)
            {
                set(correct(value));
                changed();
            }
            Refresh();
        };
    }

    /// <summary>Setzt eine Auswahl zwischen Beschriftung und Eingabefeld; nur für die schmalen Felder ohne Einheit.</summary>
    public void InsertChoice(UIElement choice) => Children.Insert(1, choice);

    public void Refresh()
    {
        _loading = true;
        _box.Text = _get().ToString("0.####", German);
        _box.ClearValue(Control.BorderBrushProperty);
        _loading = false;
        UpdateReset();
    }

    /// <summary>Das Symbol ist nur aktiv, wenn es etwas zurückzusetzen gibt.</summary>
    private void UpdateReset()
    {
        if (_reset != null) _reset.IsEnabled = _get() != _standard;
    }

    private static Button ResetButton(string label, double standard)
    {
        string text = $"Auf {standard.ToString("0.####", German)} mm zurücksetzen";
        var button = new Button
        {
            Width = 26,
            Height = 26,
            Margin = new Thickness(2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = text,
            Content = new TextBlock { Text = "\uE777", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 },
        };
        button.SetResourceReference(StyleProperty, "PlainIconButton");
        AutomationProperties.SetName(button, $"{label}: {text}");
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }
}
