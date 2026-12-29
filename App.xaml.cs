using System.Threading;
using System.Windows;

namespace BullBox;

public partial class App : Application
{
    // Daran erkennt BullBox-Setup.exe, dass BullBox noch offen ist (gleicher Name in installer/BullBox-Setup.iss)
    private readonly Mutex _running = new(false, "BullBox-bullworks-at");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.ToString(), "BullBox – unerwarteter Fehler",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        base.OnStartup(e);
    }
}
