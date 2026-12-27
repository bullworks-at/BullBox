using System;
using System.Windows;
using System.Windows.Controls;

namespace BullBox.Views;

/// <summary>
/// Ordnet zwei Elemente untereinander an: Das erste bekommt die Höhe, die es braucht, das zweite den Rest des
/// sichtbaren Bereichs. Die Höhe steht schon beim Messen fest; würde erst beim Anordnen noch einmal gemessen,
/// löste jede Berechnung die nächste aus und die ganze Oberfläche würde träge.
/// </summary>
public sealed class FillHost : Panel
{
    private const double Needed = 220;

    public static readonly DependencyProperty ViewportHeightProperty = DependencyProperty.Register(
        nameof(ViewportHeight), typeof(double), typeof(FillHost),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Sichtbare Höhe des umgebenden Bildlaufbereichs.</summary>
    public double ViewportHeight
    {
        get => (double)GetValue(ViewportHeightProperty);
        set => SetValue(ViewportHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        UIElement content = InternalChildren[0], filler = InternalChildren[1];
        content.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        if (filler.Visibility == Visibility.Collapsed) return content.DesiredSize;

        double rest = Rest(content);
        filler.Measure(new Size(availableSize.Width, rest));
        return new Size(Math.Max(content.DesiredSize.Width, filler.DesiredSize.Width), content.DesiredSize.Height + rest);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        UIElement content = InternalChildren[0], filler = InternalChildren[1];
        double top = content.DesiredSize.Height;
        content.Arrange(new Rect(0, 0, finalSize.Width, top));
        if (filler.Visibility != Visibility.Collapsed) filler.Arrange(new Rect(0, top, finalSize.Width, Rest(content)));
        return finalSize;
    }

    private double Rest(UIElement content) => Math.Max(Needed, Math.Floor(ViewportHeight - content.DesiredSize.Height - 1));
}
