using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using BullBox.Core;

namespace BullBox.Assistant;

/// <summary>Aufteilung des Schubladen-Organizers: Claude nennt nur die gewünschten Schritte, gerechnet wird in DrawerLayout.</summary>
public static partial class BoxAssistant
{
    private static string Name(GridAxis axis) => axis == GridAxis.Columns ? "spalten" : "reihen";

    private static string ModeKey(SizeMode mode) => mode switch { SizeMode.Inner => "fix_innen", SizeMode.Outer => "fix_aussen", _ => "variabel" };

    /// <summary>Muss vor den Maßen kommen: Beim Umstellen kann BullBox ein Maß übernehmen, ausdrücklich genannte Werte gehen vor.</summary>
    private static void ApplySizeModes(JsonElement changes, BoxSettings box, List<string> log)
    {
        SizeMode? Read(string key) => TextOf(changes, key) switch { "fix_innen" => SizeMode.Inner, "fix_aussen" => SizeMode.Outer, "variabel" => SizeMode.Variable, _ => null };
        void Log(string name, SizeMode mode) => log.Add($"{name}: jetzt {(mode switch { SizeMode.Inner => "fix innen", SizeMode.Outer => "fix außen", _ => "variabel" })}");
        if (Read("breite_art") is { } width && width != box.WidthMode)
        {
            box.SetSizeMode(GridAxis.Columns, width);
            Log("Breite", width);
        }
        if (Read("tiefe_art") is { } depth && depth != box.DepthMode)
        {
            box.SetSizeMode(GridAxis.Rows, depth);
            Log("Tiefe", depth);
        }
        if (Read("hoehe_art") is { } height && height != box.HeightMode && height != SizeMode.Variable)
        {
            box.HeightMode = height;
            Log("Höhe", height);
        }
    }

    private static void DescribeLayout(StringBuilder sb, BoxSettings s)
    {
        DrawerLayout layout = s.Drawer;
        sb.AppendLine($"- breite_art = \"{ModeKey(s.WidthMode)}\", tiefe_art = \"{ModeKey(s.DepthMode)}\", hoehe_art = \"{ModeKey(s.HeightMode)}\" (wie das jeweilige Maß gemeint ist. " +
            "\"fix_innen\" und \"fix_aussen\": Das Innen- bzw. Außenmaß ist fest, freie Fächer teilen sich den Rest. " +
            "\"variabel\", nur für Breite und Tiefe: Das Maß ist ein Richtwert für die Summe der lichten Fachmaße und wirkt nur auf freie Fächer; die Wände kommen dazu, die Außengröße folgt den Fächern)");
        sb.AppendLine($"- Außengröße derzeit {s.SizeText(CultureInfo.InvariantCulture, " x ")} mm, Zwischenwände sind {Number(s.Thickness)} mm dick");
        foreach (GridAxis axis in new[] { GridAxis.Columns, GridAxis.Rows })
        {
            double[] now = layout.Resolve(axis, s.DrawerFrame);
            sb.AppendLine($"- {Name(axis)} von {(axis == GridAxis.Columns ? "links" : "hinten")} gezählt, lichte Weite in mm: " +
                string.Join(", ", now.Select((v, i) => $"Nr. {i + 1} = {Number(Math.Round(v, 2))}{(layout.Sizes(axis)[i] == null ? " (frei)" : "")}")));
        }
        var missing = layout.Missing.GroupBy(m => (m.Axis, m.Line)).Select(g => g.Key.Axis == GridAxis.Columns
            ? $"zwischen Spalte {g.Key.Line + 1} und {g.Key.Line + 2} in Reihe {string.Join(", ", g.Select(m => m.Cell + 1))}"
            : $"zwischen Reihe {g.Key.Line + 1} und {g.Key.Line + 2} in Spalte {string.Join(", ", g.Select(m => m.Cell + 1))}").ToList();
        sb.AppendLine("- keine Wand steht: " + (missing.Count == 0 ? "nirgends, alle Zwischenwände sind da" : string.Join("; ", missing)));
    }

    private static void DescribeLayoutCommands(StringBuilder sb, BoxSettings s)
    {
        string min = Number(DrawerLayout.MinSize(s.Thickness));
        sb.AppendLine("Spalten, Reihen und Zwischenwände änderst du mit \"aufteilung\" in \"aenderungen\": einer Liste von Schritten, die nacheinander ausgeführt werden. Jeder Schritt sieht die Nummern nach den vorigen Schritten. Regeln:");
        sb.AppendLine("- Maße sind immer die lichte Weite der Fächer ohne Wände, mindestens " + min + ". Die Wandstärken rechnet BullBox dazu, du musst nichts addieren.");
        sb.AppendLine("- \"Wand\", \"Steg\", \"Trennwand\" und \"Zwischenwand\" bedeuten dasselbe. Spalten zählen von links, Reihen von hinten.");
        sb.AppendLine("- Wand mit Abstand zu einer Seite, auch für \"erstelle einen Bereich von links weg, 50 mm\": {\"art\":\"bereich\",\"von\":\"links\",\"mm\":50}. von: links, rechts, hinten, vorne. " +
            "Ohne \"nur\" geht die Wand über die ganze Länge.");
        sb.AppendLine("- Mit \"nur\" steht eine Wand nur in bestimmten Feldern der anderen Richtung. \"Von hinten weg 50 mm ein Steg nur in der ersten und zweiten Spalte\": {\"art\":\"bereich\",\"von\":\"hinten\",\"mm\":50,\"nur\":[1,2]}. Bei links und rechts zählt \"nur\" Reihen.");
        sb.AppendLine("- Neues Raster statt der bisherigen Aufteilung: {\"art\":\"raster\",\"von_spalten\":\"links\",\"spalten\":[60,60,60,60],\"von_reihen\":\"hinten\",\"reihen\":[40,40,40,40,40]}. Das ist \"von links weg 4 Spalten mit 60 mm und 5 Reihen mit 40 mm\". " +
            "Fehlt spalten oder reihen, bleibt diese Richtung samt ihren Maßen. Gleich große Fächer ohne Maß: \"spalten\":4. Bei fixer Größe ergänzt BullBox den Rest als eigene Spalte oder Reihe, bei variabler Größe ist die Kiste genau so groß wie die Fächer.");
        sb.AppendLine("- Eine einzelne Spalte oder Reihe unterteilen, der Rest der Aufteilung bleibt: {\"art\":\"teilen\",\"richtung\":\"spalten\",\"feld\":2,\"masse\":[60,60],\"von\":\"links\",\"nur\":[1]} oder in gleiche Teile mit \"anzahl\":3 statt \"masse\". \"nur\" kann fehlen. " +
            "Hat der Benutzer vorher eigene Bereiche angelegt und will Spalten oder Reihen dazu, teile das freie Feld, statt mit \"raster\" alles zu ersetzen. Im Zweifel frag nach.");
        sb.AppendLine("- Wand entfernen: \"Entferne in der 3. Reihe die Wand zwischen der 2. und 3. Spalte\" = {\"art\":\"wand_weg\",\"zwischen\":\"spalten\",\"nach\":2,\"nur\":[3]}. Ohne \"nur\" verschwindet sie ganz und die beiden Felder werden eines. Wieder einsetzen: \"art\":\"wand_her\".");
        sb.AppendLine("- Maß ändern: {\"art\":\"mass\",\"richtung\":\"reihen\",\"feld\":1,\"mm\":70} oder \"mm\":\"frei\". Bei fixer Größe gibt ein freies Feld nach.");
        sb.AppendLine("- Eine Spalte oder Reihe am Rand weglassen, die Kiste wird kleiner, nur bei variabler Größe: {\"art\":\"weglassen\",\"richtung\":\"spalten\",\"feld\":4}.");
        sb.AppendLine("- Passt eine Aufteilung bei fixer Größe nicht, ändere nicht von dir aus auf variabel, sondern erkläre es in \"antwort\" und schlage es vor.");
        sb.AppendLine();
    }

    /// <summary>Führt die Schritte aus. Bei einem unklaren oder unmöglichen Schritt wird nichts übernommen.</summary>
    private static void ApplyLayout(JsonElement commands, BoxSettings box, List<string> log)
    {
        if (commands.ValueKind != JsonValueKind.Array) throw Unclear();
        foreach (JsonElement e in commands.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) throw Unclear();
            GridFrame frame = box.DrawerFrame;
            DrawerLayout layout = box.Drawer;
            int[]? only = Only(e);
            switch (TextOf(e, "art"))
            {
                case "bereich":
                {
                    string from = TextOf(e, "von") ?? throw Unclear();
                    var (axis, end) = Side(from);
                    double distance = NumberOf(e, "mm") ?? throw Unclear();
                    box.Drawer = layout.AddWall(axis, distance, end, only, frame);
                    log.Add($"Wand {Text(distance)} mm von {from}{Where(axis, only)}");
                    break;
                }
                case "raster":
                {
                    foreach (GridAxis axis in new[] { GridAxis.Columns, GridAxis.Rows })
                        if (e.TryGetProperty(Name(axis), out JsonElement sizes)) box.Drawer = Raster(box.Drawer, axis, sizes, TextOf(e, "von_" + Name(axis)), frame);
                    if (ReferenceEquals(box.Drawer, layout)) throw Unclear();
                    log.Add($"Raster: {box.Drawer.Count(GridAxis.Columns)} Spalten, {box.Drawer.Count(GridAxis.Rows)} Reihen");
                    break;
                }
                case "teilen":
                {
                    GridAxis axis = Direction(e, "richtung");
                    int index = Index(e, "feld");
                    bool end = TextOf(e, "von") is { } from && Side(from) is var (side, atEnd) && (side == axis ? atEnd : throw Unclear());
                    box.Drawer = e.TryGetProperty("masse", out JsonElement sizes)
                        ? layout.Split(axis, index, Sizes(sizes), end, only, frame)
                        : layout.SplitEqually(axis, index, Index(e, "anzahl") + 1, only, frame);
                    log.Add($"{(axis == GridAxis.Columns ? "Spalte" : "Reihe")} {index + 1} geteilt{Where(axis, only)}");
                    break;
                }
                case "wand_weg" or "wand_her":
                {
                    GridAxis axis = Direction(e, "zwischen");
                    int line = Index(e, "nach");
                    bool present = TextOf(e, "art") == "wand_her";
                    box.Drawer = layout.SetWall(axis, line, only, present);
                    string one = axis == GridAxis.Columns ? "Spalte" : "Reihe";
                    log.Add($"Wand {(present ? "eingesetzt" : "entfernt")} – zwischen {one} {line + 1} und {line + 2}{Where(axis, only)}");
                    if (!present && only == null) box.Drawer = box.Drawer.Simplify(frame);
                    break;
                }
                case "mass":
                {
                    GridAxis axis = Direction(e, "richtung");
                    int index = Index(e, "feld");
                    double? size = TextOf(e, "mm") == "frei" ? null : NumberOf(e, "mm") ?? throw Unclear();
                    box.Drawer = layout.Resize(axis, index, size, frame);
                    log.Add($"{(axis == GridAxis.Columns ? "Spalte" : "Reihe")} {index + 1}: {(size is double v ? Text(v) + " mm" : "freies Maß")}");
                    break;
                }
                case "weglassen":
                {
                    GridAxis axis = Direction(e, "richtung");
                    int index = Index(e, "feld");
                    box.Drawer = layout.RemoveEdgeCell(axis, index, frame);
                    log.Add($"{(axis == GridAxis.Columns ? "Spalte" : "Reihe")} {index + 1} weggelassen");
                    break;
                }
                default: throw Unclear();
            }
        }
    }

    /// <summary>Ersetzt die Teilung einer Richtung; alle neuen Wände gehen durch.</summary>
    private static DrawerLayout Raster(DrawerLayout old, GridAxis axis, JsonElement sizes, string? from, GridFrame frame)
    {
        DrawerLayout Replace(IEnumerable<double?> list) => axis == GridAxis.Columns ? new DrawerLayout(list, old.Rows) : new DrawerLayout(old.Columns, list);
        if (sizes.ValueKind == JsonValueKind.Number)
            return sizes.TryGetInt32(out int count) && count is >= 1 and <= DrawerLayout.MaxCells
                ? Replace(Enumerable.Repeat<double?>(null, count)) : throw Unclear();

        bool end = from != null && Side(from) is var (side, atEnd) && (side == axis ? atEnd : throw Unclear());
        List<double> values = Sizes(sizes);
        if (frame.IsVariable(axis)) return Replace((end ? values.AsEnumerable().Reverse() : values).Select(v => (double?)v));
        return Replace(new double?[] { null }).Split(axis, 0, values, end, null, frame);
    }

    private static LayoutException Unclear() => new("Die Angaben zur Aufteilung waren unvollständig. Formuliere es bitte noch einmal etwas genauer.");

    private static (GridAxis Axis, bool End) Side(string name) => name switch
    {
        "links" => (GridAxis.Columns, false), "rechts" => (GridAxis.Columns, true),
        "hinten" => (GridAxis.Rows, false), "vorne" => (GridAxis.Rows, true), _ => throw Unclear(),
    };

    private static GridAxis Direction(JsonElement e, string key) => TextOf(e, key) switch
    {
        "spalten" => GridAxis.Columns, "reihen" => GridAxis.Rows, _ => throw Unclear(),
    };

    /// <summary>Nummer ab 1 in der Nachricht, ab 0 im Programm.</summary>
    private static int Index(JsonElement e, string key) =>
        e.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int number) ? number - 1 : throw Unclear();

    private static int[]? Only(JsonElement e)
    {
        if (!e.TryGetProperty("nur", out JsonElement list) || list.ValueKind == JsonValueKind.Null) return null;
        if (list.ValueKind != JsonValueKind.Array) throw Unclear();
        return list.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n - 1 : throw Unclear()).ToArray();
    }

    private static List<double> Sizes(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array) throw Unclear();
        return list.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : throw Unclear()).ToList();
    }

    private static string Where(GridAxis axis, int[]? only) => only == null ? ""
        : $", nur in {(axis == GridAxis.Columns ? "Reihe" : "Spalte")} {string.Join(", ", only.Select(i => i + 1))}";

    private static string Text(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("de-AT"));
}
