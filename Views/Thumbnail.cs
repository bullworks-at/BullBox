using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Kleine 3D-Bilder der gespeicherten Entwürfe für die Startseite.</summary>
public static class Thumbnail
{
    public const double Width = 104, Height = 88;

    // Ohne Kantenglättung beim Zeichnen ins Bild; größer gezeichnet und verkleinert angezeigt werden die Kanten glatt
    private const int Oversampling = 3;

    // Je Datei nur das Bild ihres aktuellen Stands
    private static readonly Dictionary<string, (DateTime Saved, ImageSource Image)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Liefert das Bild eines gespeicherten Entwurfs, null bei einem Fehler. Berechnet wird im Hintergrund, gezeichnet erst,
    /// wenn die Oberfläche nichts anderes zu tun hat; die Startseite ist dadurch sofort da.
    /// </summary>
    public static async Task<ImageSource?> Load(string path, BoxSettings box)
    {
        try
        {
            DateTime saved = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(path, out var known) && known.Saved == saved) return known.Image;

            BoxSettings shown = box.Clone();
            shown.Labels = false; // in dieser Größe nicht lesbar
            List<Part> parts = await Task.Run(() => BoxTypes.Build(shown));
            ImageSource image = await Dispatcher.CurrentDispatcher.InvokeAsync(() => Draw(parts, shown), DispatcherPriority.ContextIdle);
            Cache[path] = (saved, image);
            return image;
        }
        catch (Exception)
        {
            return null; // das Bild ist nur Beiwerk, der Entwurf lässt sich trotzdem öffnen
        }
    }

    private static ImageSource Draw(IReadOnlyList<Part> parts, BoxSettings box)
    {
        var view = new Box3DView { Width = Width, Height = Height };
        var size = new Size(Width, Height);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        view.Show(parts, box, dimensions: null); // erst jetzt, die Kamera richtet sich nach der Größe
        view.UpdateLayout();

        var bitmap = new RenderTargetBitmap((int)Width * Oversampling, (int)Height * Oversampling,
            96 * Oversampling, 96 * Oversampling, PixelFormats.Pbgra32);
        bitmap.Render(view);
        bitmap.Freeze();
        return bitmap;
    }
}
