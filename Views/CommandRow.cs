using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace BullBox.Views;

/// <summary>Zeigt einen Befehl an und übernimmt ihn auf Knopfdruck in die Zwischenablage.</summary>
public sealed class CommandRow : DockPanel
{
    private readonly TextBox _text = new()
    {
        IsReadOnly = true,
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    private readonly Button _copy = new() { Content = "Kopieren", MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
    private readonly DispatcherTimer _reset = new() { Interval = TimeSpan.FromSeconds(2) };

    public CommandRow()
    {
        Margin = new Thickness(0, 4, 0, 12);
        SetDock(_copy, Dock.Right);
        Children.Add(_copy);
        Children.Add(_text);

        _text.SetResourceReference(Control.FontFamilyProperty, "bw-font-mono");
        _copy.Click += OnCopy;
        _reset.Tick += (_, _) =>
        {
            _reset.Stop();
            _copy.Content = "Kopieren";
        };
    }

    public string Command
    {
        get => _text.Text;
        set => _text.Text = value;
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Command);
            _copy.Content = "Kopiert ✓";
        }
        catch (ExternalException)
        {
            // Die Zwischenablage ist kurz von einem anderen Programm belegt
            _copy.Content = "Noch einmal";
        }
        _reset.Stop();
        _reset.Start();
    }
}
