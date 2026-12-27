using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace BullBox.Views;

/// <summary>
/// Beschriftetes Zahlenfeld. Nimmt Komma und Punkt an und meldet nur gültige Zahlen weiter.
/// Ohne Einheit wird es schmal, damit mehrere nebeneinander passen.
/// </summary>
public sealed class NumberField : StackPanel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");

    private readonly TextBox _box = new() { MinWidth = 40 };
    private readonly Func<double> _get;
    private bool _loading;

    public NumberField(string label, string? unit, string? hint, Func<double> get, Action<double> set, Action changed)
    {
        _get = get;
        Margin = unit == null ? new Thickness(0, 0, 8, 0) : new Thickness(0, 0, 0, 12);

        var row = new DockPanel();
        if (unit != null)
        {
            var unitText = new TextBlock { Text = unit, Width = 76, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(unitText, Dock.Right);
            row.Children.Add(unitText);
        }
        else
        {
            _box.Padding = new Thickness(5, 6, 3, 6);
        }
        row.Children.Add(_box);

        Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        Children.Add(row);
        if (hint != null)
        {
            var note = new TextBlock { Text = hint, Margin = new Thickness(0, 4, 0, 0) };
            note.SetResourceReference(StyleProperty, "Note");
            Children.Add(note);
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
                changed();
            }
            else
            {
                _box.SetResourceReference(Control.BorderBrushProperty, "bw-danger");
            }
        };
        // Ungültige Eingaben beim Verlassen durch den letzten gültigen Wert ersetzen
        _box.LostKeyboardFocus += (_, _) => Refresh();
    }

    public void Refresh()
    {
        _loading = true;
        _box.Text = _get().ToString("0.####", German);
        _box.ClearValue(Control.BorderBrushProperty);
        _loading = false;
    }
}
