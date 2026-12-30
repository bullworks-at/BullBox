using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BullBox.Assistant;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Chat mit Claude. Verschieben, Andocken und Größe meldet er an den Editor, der ihn platziert.</summary>
public partial class ChatPanel : UserControl, IDockPanel
{
    private readonly AppSettings _settings;
    private readonly Action<BoxSettings> _apply;
    private readonly List<string> _history = new();
    private IReadOnlyList<Selection> _selection = Array.Empty<Selection>();
    private CancellationTokenSource? _running;
    private Point _grab;
    private bool _dragging;

    /// <summary>Das Fenster wird gezogen; dazu der Punkt, an dem es angefasst wurde.</summary>
    public event Action<MouseEventArgs, Point>? Dragged;
    public event Action<MouseEventArgs, Point>? Dropped;
    public event Action? DragCancelled;
    public event Action? CornerStarted;
    /// <summary>Ecke gezogen: links? und oben?; wie weit, misst der Editor an der Maus.</summary>
    public event Action<bool, bool>? CornerDragged;
    public event Action<ChatPlace>? PlaceChosen;
    /// <summary>Eine angeklickte Stelle soll nicht mehr gelten.</summary>
    public event Action<Selection>? Unselected;

    public ChatPanel(AppSettings settings, Action<BoxSettings> apply)
    {
        _settings = settings;
        _apply = apply;
        InitializeComponent();
    }

    /// <summary>Im linken Bereich gibt es keine Größe zum Ziehen.</summary>
    public bool InPanel
    {
        set => Corners.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        // Klicks in der aufgeklappten Anleitung kommen ebenfalls hier an, sollen aber nichts verschieben
        if (e.OriginalSource is not Visual source || (source != Header && !Header.IsAncestorOf(source))) return;
        _grab = e.GetPosition(this);
        _dragging = false;
        Header.CaptureMouse();
        e.Handled = true;
    }

    private void OnHeaderMove(object sender, MouseEventArgs e)
    {
        if (!Header.IsMouseCaptured) return;
        if (!_dragging && (e.GetPosition(this) - _grab).Length < 5) return;
        _dragging = true;
        Dragged?.Invoke(e, _grab);
    }

    private void OnHeaderUp(object sender, MouseButtonEventArgs e)
    {
        if (!Header.IsMouseCaptured) return;
        bool dropped = _dragging;
        _dragging = false;
        Header.ReleaseMouseCapture();
        if (dropped) Dropped?.Invoke(e, _grab);
    }

    private void OnHeaderLost(object sender, MouseEventArgs e)
    {
        _dragging = false;
        DragCancelled?.Invoke();
    }

    private void OnCornerStart(object sender, DragStartedEventArgs e) => CornerStarted?.Invoke();

    private void OnCorner(object sender, DragDeltaEventArgs e)
    {
        string corner = (string)((FrameworkElement)sender).Tag;
        CornerDragged?.Invoke(corner[0] == 'L', corner[1] == 'T');
    }

    private void OnPlaceMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = PlaceButton, Placement = PlacementMode.Bottom };
        foreach (var (text, place) in new[]
                 {
                     ("Frei schwebend", ChatPlace.Floating), ("Oben, ganze Breite", ChatPlace.Top), ("Unten, ganze Breite", ChatPlace.Bottom),
                     ("Links, ganze Höhe", ChatPlace.Left), ("Rechts, ganze Höhe", ChatPlace.Right), ("Im linken Bereich unter Messen", ChatPlace.Panel),
                 })
        {
            var item = new MenuItem { Header = text, IsChecked = _settings.Chat.Place == place && (_settings.Chat.Stretch || place is ChatPlace.Floating or ChatPlace.Panel) };
            item.Click += (_, _) => PlaceChosen?.Invoke(place);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Beginnt für einen anderen Entwurf ein neues Gespräch.</summary>
    public void Reset()
    {
        _running?.Cancel();
        _history.Clear();
        InputBox.Clear();
        Messages.Children.Clear();
        Messages.Children.Add(Hint);
        Hint.Visibility = Visibility.Visible;
    }

    /// <summary>Zeigt über dem Eingabefeld, worauf sich die nächste Nachricht bezieht.</summary>
    public void ShowSelection(IReadOnlyList<Selection> selection)
    {
        _selection = selection;
        Picked.Children.Clear();
        for (int i = 0; i < selection.Count; i++)
        {
            Selection item = selection[i];
            var chip = new Button
            {
                Content = (selection.Count > 1 ? $"{i + 1}. " : "") + item.Title + "  ✕",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 6, 4),
                ToolTip = item.Details + "\n\nKlick entfernt die Auswahl.",
            };
            AutomationProperties.SetName(chip, item.Title + " entfernen");
            chip.Click += (_, _) => Unselected?.Invoke(item);
            Picked.Children.Add(chip);
        }
        PickedArea.Visibility = selection.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        // Vor dem Textfeld abfangen: Enter sendet, mit Umschalt fügt das Textfeld selbst eine neue Zeile ein
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        OnSend(sender, e);
    }

    private void OnDictate(object sender, RoutedEventArgs e)
    {
        InputBox.Focus();
        InputBox.CaretIndex = InputBox.Text.Length;
        // Erst wenn der Cursor wirklich im Feld ist, sonst schreibt Windows ins Leere
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (!Dictation.Toggle()) AddMessage("Das Diktieren ließ sich nicht starten. Drück im Eingabefeld Windows+H.");
        });
    }

    private async void OnSend(object sender, RoutedEventArgs e)
    {
        string text = InputBox.Text.Trim();
        if (text.Length == 0 || _running != null) return;
        InputBox.Clear();
        InputBox.Focus();

        // Festhalten, was jetzt gilt; die Auswahl kann sich ändern, während Claude antwortet
        string titles = string.Join("; ", _selection.Select(x => x.Title));
        AddMessage("Du: " + text + (titles.Length > 0 ? "\n↳ " + titles : ""));
        TextBox status = AddMessage("Claude denkt nach …");
        string prompt = BoxAssistant.BuildPrompt(text, _settings.Box, _history.TakeLast(8), _selection.Select(x => x.Details).ToList());
        _running = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            CancellationToken token = _running.Token;
            string raw = await new ClaudeClient(_settings.ClaudeModel).AskAsync(prompt, token);
            token.ThrowIfCancellationRequested();
            Messages.Children.Remove(status);
            ShowAnswer(titles.Length > 0 ? $"{text} (angeklickt: {titles})" : text, raw);
        }
        catch (OperationCanceledException)
        {
            status.Text = "Abgebrochen.";
        }
        catch (AssistantException ex)
        {
            status.Text = ex.Message;
        }
        finally
        {
            _running.Dispose();
            _running = null;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        SendButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _running?.Cancel();

    private void ShowAnswer(string question, string raw)
    {
        BoxSettings before = _settings.Box;
        AssistantResult result = BoxAssistant.Interpret(raw, before);
        _history.Add("Benutzer: " + question);
        _history.Add("Claude: " + result.Reply);

        AddMessage("Claude: " + result.Reply);
        if (result.Updated == null) return;

        AddMessage(string.Join("\n", result.Changes));
        _apply(result.Updated);

        var undo = new Button
        {
            // E7A7 = Pfeil zurück aus der Symbolschrift von Windows
            Content = new TextBlock { Text = "\uE7A7", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 },
            ToolTip = "Rückgängig",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 8),
        };
        undo.SetResourceReference(StyleProperty, "IconButton");
        AutomationProperties.SetName(undo, "Änderung rückgängig machen");
        undo.Click += (_, _) =>
        {
            undo.IsEnabled = false;
            _apply(before);
            _history.Add("Benutzer: Ich habe die letzte Änderung rückgängig gemacht.");
        };
        Messages.Children.Add(undo);
        if (result.AskFingers.Count > 0) AskFingers(result.AskFingers);
        Scroller.ScrollToEnd();
    }

    /// <summary>Fragt nach, was an einer Öffnung bis zum Rand mit den Zinken der Nachbarplatten geschehen soll.</summary>
    private void AskFingers(IReadOnlyList<Cutout> cutouts)
    {
        const string question = "Die Öffnung reicht bis an den Rand. Was soll mit den Zinken der angrenzenden Wände geschehen? " +
                                "Derzeit sind sie aufgefüllt.";
        AddMessage(question);
        _history.Add("BullBox: " + question);

        var fill = new Button { Content = "Auffüllen", Margin = new Thickness(0, 0, 8, 0) };
        var trim = new Button { Content = "Abschneiden" };
        void Choose(bool cut)
        {
            fill.SetResourceReference(StyleProperty, cut ? typeof(Button) : "PrimaryButton");
            trim.SetResourceReference(StyleProperty, cut ? "PrimaryButton" : typeof(Button));
        }
        void Apply(bool cut)
        {
            BoxSettings box = _settings.Box.Clone();
            box.Cutouts = box.Cutouts.Select(c => cutouts.Contains(c with { TrimFingers = false }) ? c with { TrimFingers = cut } : c).ToList();
            _apply(box);
            Choose(cut);
            _history.Add("Benutzer: Zinken " + (cut ? "abschneiden." : "auffüllen."));
        }
        fill.Click += (_, _) => Apply(false);
        trim.Click += (_, _) => Apply(true);
        Choose(false);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(fill);
        row.Children.Add(trim);
        Messages.Children.Add(row);
    }

    /// <summary>Nachricht als schreibgeschütztes Textfeld, damit man Teile markieren und kopieren kann.</summary>
    private TextBox AddMessage(string text)
    {
        Hint.Visibility = Visibility.Collapsed;
        var block = new TextBox { Text = text, Margin = new Thickness(0, 0, 0, 6) };
        block.SetResourceReference(StyleProperty, "SelectableText");
        Messages.Children.Add(block);
        Scroller.ScrollToEnd();
        return block;
    }
}
