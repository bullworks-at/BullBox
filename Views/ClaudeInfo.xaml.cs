using System;
using System.Windows;
using System.Windows.Controls;

namespace BullBox.Views;

/// <summary>Info-Symbol mit der Anleitung zum Einrichten von Claude.</summary>
public partial class ClaudeInfo : UserControl
{
    public ClaudeInfo() => InitializeComponent();

    private void OnInfo(object sender, RoutedEventArgs e) => InfoPopup.IsOpen = true;

    // Solange die Anleitung offen ist, soll ein Klick auf das Symbol sie nur schließen
    private void OnOpened(object? sender, EventArgs e) => InfoButton.IsHitTestVisible = false;
    private void OnClosed(object? sender, EventArgs e) => InfoButton.IsHitTestVisible = true;
}
