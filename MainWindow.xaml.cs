using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using BullBox.Core;
using BullBox.Views;
using Bullworks.Design;
using Microsoft.Win32;

namespace BullBox;

/// <summary>Hauptfenster: wechselt zwischen Startseite, Editor und Voreinstellungen und schützt vor Datenverlust.</summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings = SettingsStore.Load();
    private readonly DesignSession _design;
    private readonly Navigation3D _navigation = new(); // 3D-Maus
    private readonly StartView _start;
    private readonly EditorView _editor;

    public MainWindow()
    {
        ThemeManager.Apply(_settings.Theme); // vor dem Aufbau, damit alle Ressourcen da sind
        SourceInitialized += (_, _) => ThemeManager.ColorTitleBar(this);
        Closed += (_, _) => _navigation.Dispose();
        InitializeComponent();
        _design = new DesignSession(_settings);
        _start = new StartView(_settings, _design, DownloadAndInstall);
        _editor = new EditorView(_settings, _design);

        _start.BoxSelected += type =>
        {
            _design.New(type);
            ShowEditor();
        };
        _start.RecentSelected += Open;
        _start.OpenRequested += AskAndOpen;
        _start.UpdateCheckRequested += async () => await CheckForUpdate(report: true);
        _start.PresetsRequested += () => ShowPresets(forDesign: false);
        _editor.BackRequested += () =>
        {
            if (ConfirmLeave()) ShowStart();
        };
        _editor.PresetsRequested += () => ShowPresets(forDesign: true);
        _editor.DesignChanged += () =>
        {
            if (_design.IsDirty) Footer.Status(""); // „Gespeichert“ stimmt dann nicht mehr
            UpdateTitle();
        };
        _editor.Reported += text => Footer.Status(text);

        Closing += (_, e) =>
        {
            if (!ConfirmLeave()) e.Cancel = true;
            else SettingsStore.Save(_settings);
        };
        _editor.ViewChanged += UpdateNavigation;
        Loaded += (_, _) => _navigation.Connect();
        Loaded += async (_, _) =>
        {
            Updater.DeleteOld();
            if (Updater.IsDue(_settings.Update)) await CheckForUpdate(report: false);
        };
        ShowStart();
    }

    /// <param name="report">Auch melden, wenn es nichts Neues gibt; bei der Prüfung von Hand.</param>
    private async Task CheckForUpdate(bool report)
    {
        if (report) Footer.Status("Suche nach Updates …");
        string? error = await Updater.CheckAsync(_settings.Update);
        _start.ShowUpdate(error);
        SettingsStore.Save(_settings);
        if (error != null) Footer.Status("Update-Prüfung: " + error, error: true);
        else if (_settings.Update.Newer is { } newer) Footer.Status($"Neue Version {newer} verfügbar");
        else if (report) Footer.Status($"BullBox {Updater.CurrentVersion} ist aktuell");
    }

    /// <summary>Für den Update-Dialog der Designvorlage; liefert den Text, der danach dort steht.</summary>
    private async Task<string> DownloadAndInstall(IProgress<double> progress, CancellationToken cancel)
    {
        string file = await Updater.DownloadAsync(_settings.Update, progress, cancel);
        cancel.ThrowIfCancellationRequested();
        if (!ConfirmLeave()) return "Das Update wurde nicht installiert.";
        if (Updater.IsInstalled) StartFile(file, "/SILENT /NORESTART"); // wartet, bis BullBox zu ist, und startet die neue Version
        else
        {
            string exe = Environment.ProcessPath ?? throw new UpdateException("Der Ort von BullBox.exe ist unbekannt.");
            Updater.Replace(exe, file);
            Closed += (_, _) => StartFile(exe, ""); // erst dann sind die Einstellungen gespeichert
        }
        Close();
        return "BullBox wird neu gestartet …";
    }

    private static void StartFile(string file, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true });
        }
        catch (Win32Exception e)
        {
            throw new UpdateException($"{Path.GetFileName(file)} ließ sich nicht starten: {e.Message}");
        }
    }

    /// <summary>3D-Maus und Fußzeile bedienen immer die sichtbare Ansicht. Auf den anderen Seiten ist der Zoom gesperrt.</summary>
    private void UpdateNavigation()
    {
        INavigationView? view = ReferenceEquals(Host.Content, _editor) ? _editor.ActiveView : null;
        _navigation.ActiveView = view;
        if (!ReferenceEquals(Footer.Target, view)) Footer.Target = view as IZoomTarget;
    }

    private void ShowStart()
    {
        _start.RefreshRecent();
        Footer.Status("");
        Host.Content = _start;
        UpdateTitle();
    }

    private void ShowEditor()
    {
        _editor.ShowDesign();
        Footer.Status("");
        Host.Content = _editor;
        UpdateTitle();
    }

    private void ShowPresets(bool forDesign)
    {
        var view = new PresetsView(_settings, forDesign, _navigation.IsConnected);
        view.Done += () =>
        {
            SettingsStore.Save(_settings);
            if (forDesign)
            {
                _editor.Reload();
                Host.Content = _editor;
                UpdateNavigation();
            }
            else ShowStart();
        };
        Host.Content = view;
        UpdateNavigation();
    }

    private void UpdateTitle()
    {
        Title = ReferenceEquals(Host.Content, _start) ? "BullBox" : $"{_design.Name}{(_design.IsDirty ? "*" : "")} – BullBox";
        UpdateNavigation();
    }

    private void AskAndOpen()
    {
        string? folder = Path.GetDirectoryName(_settings.Recent.FirstOrDefault() ?? "");
        var dialog = new OpenFileDialog
        {
            Title = "Entwurf öffnen",
            Filter = "BullBox-Entwurf (*.bullbox)|*.bullbox",
            InitialDirectory = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) == true) Open(dialog.FileName);
    }

    private void Open(string path)
    {
        try
        {
            _design.Open(path);
        }
        catch (DesignException e)
        {
            MessageBox.Show(this, e.Message, "BullBox", MessageBoxButton.OK, MessageBoxImage.Warning);
            _start.RefreshRecent();
            return;
        }
        SettingsStore.Save(_settings);
        ShowEditor();
    }

    /// <summary>Fragt bei ungespeicherten Änderungen nach. Liefert false, wenn der Benutzer doch bleiben will.</summary>
    private bool ConfirmLeave()
    {
        if (!_design.IsDirty) return true;
        switch (MessageBox.Show(this, $"Änderungen an „{_design.Name}“ speichern?", "BullBox",
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question))
        {
            case MessageBoxResult.Yes:
                return _editor.Save();
            case MessageBoxResult.No:
                _design.Discard();
                return true;
            default:
                return false;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        bool control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (!control) return;
        if (e.Key == Key.S && ReferenceEquals(Host.Content, _editor))
        {
            e.Handled = true;
            if (shift) _editor.SaveAs();
            else _editor.Save();
        }
        else if (e.Key == Key.O && ReferenceEquals(Host.Content, _start))
        {
            e.Handled = true;
            AskAndOpen();
        }
    }
}
