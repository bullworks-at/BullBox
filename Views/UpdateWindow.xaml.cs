using System;
using System.Threading;
using System.Windows;
using BullBox.Core;

namespace BullBox.Views;

/// <summary>Dialog „Neue Version verfügbar“: lädt das Setup und startet es, oder führt zur Release-Seite auf GitHub.</summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateState _update;
    private readonly Func<string, bool> _install;
    private readonly CancellationTokenSource _cancel = new();

    /// <param name="install">Startet das geladene Setup und beendet BullBox; false, wenn der Benutzer doch bleiben will.</param>
    public UpdateWindow(UpdateState update, Func<string, bool> install)
    {
        _update = update;
        _install = install;
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ColorTitleBar(this);
        Closed += (_, _) => _cancel.Cancel();
        InstalledText.Text = Updater.CurrentVersion;
        LatestText.Text = update.Latest;
        RepoText.Text = Updater.RepoUrl.Replace("https://", "");
        InstallButton.Content = Updater.IsInstalled ? "Aktualisieren" : "Auf GitHub herunterladen";
    }

    private void OnRepo(object sender, RoutedEventArgs e) => Browser.Open(Updater.RepoUrl);

    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (!Updater.IsInstalled)
        {
            Browser.Open(Updater.RepoUrl + "/releases/latest");
            return;
        }
        InstallButton.IsEnabled = false;
        Bar.Value = 0;
        Bar.Visibility = Visibility.Visible;
        Say("Lade die neue Version herunter …", "bw-ink");
        try
        {
            string setup = await Updater.DownloadAsync(_update, new Progress<double>(p => Bar.Value = p), _cancel.Token);
            if (_cancel.IsCancellationRequested) return;
            Say("Das Setup wird gestartet, BullBox schließt sich …", "bw-ink");
            if (_install(setup)) return;
            Say("Das Update wurde nicht installiert.", "bw-ink");
        }
        catch (OperationCanceledException)
        {
            return; // Dialog wurde geschlossen
        }
        catch (UpdateException error)
        {
            Say(error.Message, "bw-danger");
        }
        Bar.Visibility = Visibility.Collapsed;
        InstallButton.IsEnabled = true;
    }

    private void Say(string text, string color)
    {
        MessageText.Text = text;
        MessageText.SetResourceReference(ForegroundProperty, color);
        MessageText.Visibility = Visibility.Visible;
    }
}
