using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace BullBox.Views;

/// <summary>
/// Gedrückte Leertaste über einer Ansicht: Ziehen mit der linken Maustaste verschiebt dann.
/// Gilt nicht beim Tippen oder auf Knöpfen, wie ZoomArea in der Designvorlage.
/// </summary>
public sealed class SpaceKey
{
    private readonly FrameworkElement _view;
    private Window? _window;

    public SpaceKey(FrameworkElement view)
    {
        _view = view;
        view.Loaded += (_, _) => Attach(Window.GetWindow(view));
        view.Unloaded += (_, _) => Attach(null);
    }

    public bool IsDown { get; private set; }

    private void Attach(Window? window)
    {
        if (_window == window) return;
        if (_window != null)
        {
            _window.PreviewKeyDown -= OnKeyDown;
            _window.PreviewKeyUp -= OnKeyUp;
            _window.Deactivated -= OnDeactivated;
        }
        Set(false);
        _window = window;
        if (_window == null) return;
        _window.PreviewKeyDown += OnKeyDown;
        _window.PreviewKeyUp += OnKeyUp;
        _window.Deactivated += OnDeactivated;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !(IsDown || _view.IsMouseOver)) return;
        if (Keyboard.FocusedElement is TextBoxBase or PasswordBox or ButtonBase or Selector or ComboBoxItem or ListBoxItem) return;
        Set(true);
        e.Handled = true;
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !IsDown) return;
        Set(false);
        e.Handled = true;
    }

    private void OnDeactivated(object? sender, EventArgs e) => Set(false);

    // OverrideCursor statt Cursor: Der eigene Mauszeiger der Ansicht (Messen) bleibt erhalten
    private void Set(bool down)
    {
        if (IsDown == down) return;
        IsDown = down;
        Mouse.OverrideCursor = down ? Cursors.SizeAll : null;
    }
}
