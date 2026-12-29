using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using BullBox.Core;
using BullBox.Views;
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
        _start = new StartView(_settings, _design);
        _editor = new EditorView(_settings, _design);

        _start.BoxSelected += type =>
        {
            _design.New(type);
            ShowEditor();
        };
        _start.RecentSelected += Open;
        _start.OpenRequested += AskAndOpen;
        _start.PresetsRequested += () => ShowPresets(forDesign: false);
        _editor.BackRequested += () =>
        {
            if (ConfirmLeave()) ShowStart();
        };
        _editor.PresetsRequested += () => ShowPresets(forDesign: true);
        _editor.DesignChanged += UpdateTitle;

        Closing += (_, e) =>
        {
            if (!ConfirmLeave()) e.Cancel = true;
            else SettingsStore.Save(_settings);
        };
        _start.UpdateRequested += () => new UpdateWindow(_settings.Update, InstallUpdate) { Owner = this }.ShowDialog();
        _editor.ViewChanged += UpdateNavigation;
        Loaded += (_, _) => _navigation.Connect();
        Loaded += async (_, _) =>
        {
            if (!Updater.IsDue(_settings.Update)) return;
            string? error = await Updater.CheckAsync(_settings.Update);
            _start.ShowUpdate(error);
        };
        ShowStart();
    }

    /// <summary>Startet das geladene Setup und beendet BullBox. Das Setup wartet darauf und startet danach die neue Version.</summary>
    private bool InstallUpdate(string setup)
    {
        if (!ConfirmLeave()) return false;
        try
        {
            Process.Start(new ProcessStartInfo(setup, "/SILENT /NORESTART") { UseShellExecute = true });
        }
        catch (Win32Exception e)
        {
            throw new UpdateException("Das Setup ließ sich nicht starten: " + e.Message);
        }
        Close();
        return true;
    }

    private void UpdateNavigation() =>
        _navigation.ActiveView = ReferenceEquals(Host.Content, _editor) ? _editor.ActiveView : null;

    private void ShowStart()
    {
        _start.RefreshRecent();
        Host.Content = _start;
        UpdateTitle();
    }

    private void ShowEditor()
    {
        _editor.ShowDesign();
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
