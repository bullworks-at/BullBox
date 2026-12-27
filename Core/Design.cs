using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BullBox.Core;

/// <summary>Fehler beim Lesen oder Schreiben eines Entwurfs, mit einer Meldung für den Benutzer.</summary>
public sealed class DesignException : Exception
{
    public DesignException(string message) : base(message) { }
}

/// <summary>Liest und schreibt Entwürfe (*.bullbox). Eine Datei enthält alle Werte der Box samt Material und Zinken.</summary>
public static class DesignFile
{
    public const string Extension = ".bullbox";
    private const int CurrentFormat = 1;
    private const string ClosedBoxType = "GeschlosseneKiste";

    private sealed class Content
    {
        public int Format { get; set; }
        public string? Type { get; set; }
        public double Width { get; set; }
        public double Depth { get; set; }
        public double Height { get; set; }
        public bool Outside { get; set; }
        public List<Cutout>? Cutouts { get; set; }
        public BoxSettings? Settings { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(BoxSettings box) => JsonSerializer.Serialize(new Content
    {
        Format = CurrentFormat,
        Type = ClosedBoxType,
        Width = box.Width,
        Depth = box.Depth,
        Height = box.Height,
        Outside = box.Outside,
        Cutouts = box.Cutouts.ToList(),
        Settings = box,
    }, Options);

    public static BoxSettings Read(string path)
    {
        Content? content;
        try
        {
            content = JsonSerializer.Deserialize<Content>(File.ReadAllText(path), Options);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new DesignException("Die Datei wurde nicht gefunden.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new DesignException("Die Datei lässt sich nicht lesen: " + e.Message);
        }
        catch (JsonException)
        {
            throw new DesignException("Das ist kein gültiger BullBox-Entwurf.");
        }

        if (content?.Settings == null || content.Format < 1) throw new DesignException("Das ist kein gültiger BullBox-Entwurf.");
        if (content.Format > CurrentFormat || content.Type != ClosedBoxType)
            throw new DesignException("Der Entwurf stammt aus einer neueren BullBox-Version.");

        BoxSettings box = content.Settings;
        box.Width = content.Width;
        box.Depth = content.Depth;
        box.Height = content.Height;
        box.Outside = content.Outside;
        box.Cutouts = content.Cutouts ?? new List<Cutout>();
        if (box.Cutouts.Any(c => c == null || !Cutout.PartNames.Contains(c.Part)))
            throw new DesignException("Der Entwurf enthält einen unbekannten Ausschnitt.");
        string? error = box.Validate();
        if (error != null) throw new DesignException("Der Entwurf enthält ungültige Werte: " + error);
        return box;
    }

    /// <summary>Schreibt zuerst eine Hilfsdatei, damit ein Abbruch den alten Stand nicht zerstört.</summary>
    public static void Write(string path, BoxSettings box)
    {
        string temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, Serialize(box));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new DesignException("Speichern nicht möglich: " + e.Message);
        }
    }
}

/// <summary>Der gerade bearbeitete Entwurf: Datei, ungespeicherte Änderungen und die Liste der letzten Dateien.</summary>
public sealed class DesignSession
{
    private const int MaxRecent = 12;
    private readonly AppSettings _settings;
    private string _saved;

    public DesignSession(AppSettings settings)
    {
        _settings = settings;
        _saved = DesignFile.Serialize(settings.Box);
    }

    public string? FilePath { get; private set; }
    public string Name => FilePath == null ? "Unbenannt" : Path.GetFileNameWithoutExtension(FilePath);
    public bool IsDirty => DesignFile.Serialize(_settings.Box) != _saved;

    public void New()
    {
        _settings.Box = _settings.Defaults.Clone();
        FilePath = null;
        MarkSaved();
    }

    public void Open(string path)
    {
        _settings.Box = DesignFile.Read(path);
        FilePath = Path.GetFullPath(path);
        MarkSaved();
        Remember(FilePath);
    }

    public void Save(string path)
    {
        string? error = _settings.Box.Validate();
        if (error != null) throw new DesignException("Der Entwurf hat noch einen Fehler: " + error);
        DesignFile.Write(path, _settings.Box);
        FilePath = Path.GetFullPath(path);
        MarkSaved();
        Remember(FilePath);
    }

    /// <summary>Ungespeicherte Änderungen bewusst aufgeben.</summary>
    public void Discard() => MarkSaved();

    public void Forget(string path) =>
        _settings.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    private void MarkSaved() => _saved = DesignFile.Serialize(_settings.Box);

    private void Remember(string path)
    {
        Forget(path);
        _settings.Recent.Insert(0, path);
        if (_settings.Recent.Count > MaxRecent) _settings.Recent.RemoveRange(MaxRecent, _settings.Recent.Count - MaxRecent);
    }
}
