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
    private const string ClosedBoxType = "GeschlosseneKiste", SlantedBoxType = "KisteMitSchraege", PegboardType = "Lochplatte", DrawerType = "SchubladenOrganizer";

    private sealed class Content
    {
        public int Format { get; set; }
        public string? Type { get; set; }
        public double Width { get; set; }
        public double Depth { get; set; }
        public double Height { get; set; }
        public double? FrontHeight { get; set; }
        public double? TopDepth { get; set; }
        public bool? SandFingers { get; set; }
        public double? Columns { get; set; }
        public double? Rows { get; set; }
        public double? CornerRadius { get; set; }
        public double? TopMargin { get; set; }
        public double? BottomMargin { get; set; }
        public double? LeftMargin { get; set; }
        public double? RightMargin { get; set; }
        public bool? Approximate { get; set; } // nur in Entwürfen vom ersten Tag des Organizers
        public SizeMode? WidthMode { get; set; }
        public SizeMode? DepthMode { get; set; }
        public SizeMode? HeightMode { get; set; }
        public List<double?>? ColumnWidths { get; set; }
        public List<double?>? RowDepths { get; set; }
        public List<MissingWall>? MissingWalls { get; set; }
        public bool Outside { get; set; }
        public List<Cutout>? Cutouts { get; set; }
        public BoxSettings? Settings { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(BoxSettings box) => JsonSerializer.Serialize(new Content
    {
        Format = CurrentFormat,
        Type = box.Type switch { BoxType.Slanted => SlantedBoxType, BoxType.Pegboard => PegboardType, BoxType.Drawer => DrawerType, _ => ClosedBoxType },
        Width = box.Width,
        Depth = box.Depth,
        Height = box.Height,
        FrontHeight = box.Type == BoxType.Slanted ? box.FrontHeight : null,
        TopDepth = box.Type == BoxType.Slanted ? box.TopDepth : null,
        SandFingers = box.Type == BoxType.Pegboard ? null : box.SandFingers,
        Columns = box.Type == BoxType.Pegboard ? box.Columns : null,
        Rows = box.Type == BoxType.Pegboard ? box.Rows : null,
        CornerRadius = box.Type == BoxType.Pegboard ? box.CornerRadius : null,
        TopMargin = box.Type == BoxType.Pegboard ? box.TopMargin : null,
        BottomMargin = box.Type == BoxType.Pegboard ? box.BottomMargin : null,
        LeftMargin = box.Type == BoxType.Pegboard ? box.LeftMargin : null,
        RightMargin = box.Type == BoxType.Pegboard ? box.RightMargin : null,
        WidthMode = box.Type == BoxType.Drawer ? box.WidthMode : null,
        DepthMode = box.Type == BoxType.Drawer ? box.DepthMode : null,
        HeightMode = box.Type == BoxType.Drawer ? box.HeightMode : null,
        ColumnWidths = box.Type == BoxType.Drawer ? box.Drawer.Columns.ToList() : null,
        RowDepths = box.Type == BoxType.Drawer ? box.Drawer.Rows.ToList() : null,
        MissingWalls = box.Type == BoxType.Drawer ? box.Drawer.Missing.ToList() : null,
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
        if (content.Format > CurrentFormat || content.Type is not (ClosedBoxType or SlantedBoxType or PegboardType or DrawerType))
            throw new DesignException("Der Entwurf stammt aus einer neueren BullBox-Version.");

        BoxSettings box = content.Settings;
        if (content.Type == SlantedBoxType)
        {
            if (content.FrontHeight is not double front || content.TopDepth is not double top)
                throw new DesignException("Dem Entwurf fehlen die Maße der Schräge.");
            (box.Type, box.FrontHeight, box.TopDepth) = (BoxType.Slanted, front, top);
        }
        if (content.Type == PegboardType)
        {
            if (content.Columns is not double columns || content.Rows is not double rows)
                throw new DesignException("Dem Entwurf fehlen die Reihen und Spalten der Lochplatte.");
            // Die erste Fassung kannte gerade Zahlen und überall 20 mm Rand
            (box.Type, box.Columns, box.Rows) = (BoxType.Pegboard, Pegboard.NextOdd(columns), Pegboard.NextOdd(rows));
            (box.CornerRadius, box.TopMargin) = (content.CornerRadius ?? 0, content.TopMargin ?? Pegboard.Pitch);
            (box.BottomMargin, box.LeftMargin, box.RightMargin) =
                (content.BottomMargin ?? Pegboard.Pitch, content.LeftMargin ?? Pegboard.Pitch, content.RightMargin ?? Pegboard.Pitch);
        }
        if (content.Type == DrawerType)
        {
            if (content.ColumnWidths == null || content.RowDepths == null) throw new DesignException("Dem Entwurf fehlen die Spalten und Reihen.");
            try
            {
                box.Drawer = new DrawerLayout(content.ColumnWidths, content.RowDepths, content.MissingWalls);
            }
            catch (LayoutException e)
            {
                throw new DesignException("Der Entwurf enthält ungültige Werte: " + e.Message);
            }
            // Früher galt „Maße sind Außenmaße“ für alles, und Breite und Tiefe waren gemeinsam ein Richtwert
            SizeMode height = content.Outside ? SizeMode.Outer : SizeMode.Inner, other = content.Approximate == true ? SizeMode.Variable : height;
            (box.Type, box.WidthMode, box.DepthMode, box.HeightMode) =
                (BoxType.Drawer, content.WidthMode ?? other, content.DepthMode ?? other, content.HeightMode ?? height);
            if (box.HeightMode == SizeMode.Variable || !Enum.IsDefined(box.WidthMode) || !Enum.IsDefined(box.DepthMode) || !Enum.IsDefined(box.HeightMode))
                throw new DesignException("Der Entwurf enthält eine ungültige Angabe zur Größe.");
        }
        box.Width = content.Width;
        box.Depth = content.Depth;
        box.Height = content.Height;
        box.Outside = content.Outside && box.Type != BoxType.Drawer;
        box.SandFingers = content.SandFingers ?? box.Type == BoxType.Slanted;
        box.Cutouts = content.Cutouts ?? new List<Cutout>();
        if (box.Cutouts.Any(c => c == null || !box.PartNames.Contains(c.Part)))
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

    public void New(BoxType type = BoxType.Closed)
    {
        _settings.Box = _settings.Defaults.NewBox(type);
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
