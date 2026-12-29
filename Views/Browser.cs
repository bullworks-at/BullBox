using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace BullBox.Views;

/// <summary>Öffnet eine Adresse im Standardbrowser.</summary>
public static class Browser
{
    public static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            MessageBox.Show("Der Browser ließ sich nicht öffnen. Die Adresse lautet:\n\n" + url, "BullBox",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
