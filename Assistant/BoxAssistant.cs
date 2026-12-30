using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using BullBox.Core;

namespace BullBox.Assistant;

/// <param name="AskFingers">Neue Öffnungen bis zum Rand, bei denen offen ist, was mit den Nachbarzinken geschieht.</param>
public sealed record AssistantResult(string Reply, BoxSettings? Updated, IReadOnlyList<string> Changes, IReadOnlyList<Cutout> AskFingers);

/// <summary>Baut die Anfrage an Claude und übersetzt die Antwort in neue Box-Werte.</summary>
public static partial class BoxAssistant
{
    private sealed record Field(string Key, string Label, string Description,
        Func<BoxSettings, double> Get, Action<BoxSettings, double> Set);

    private static readonly Field[] Numbers =
    {
        new("breite", "Breite", "Breite in mm", s => s.Width, (s, v) => s.Width = v),
        new("tiefe", "Tiefe", "Tiefe in mm", s => s.Depth, (s, v) => s.Depth = v),
        new("hoehe", "Höhe", "Höhe in mm", s => s.Height, (s, v) => s.Height = v),
        new("materialstaerke", "Materialstärke", "Materialstärke in mm", s => s.Thickness, (s, v) => s.Thickness = v),
        new("abbrand", "Abbrand", "Abbrand des Lasers in mm", s => s.Burn, (s, v) => s.Burn = v),
        new("zinkenbreite", "Zinkenbreite", "Vielfaches der Materialstärke", s => s.Finger, (s, v) => s.Finger = v),
        new("zinkenabstand", "Zinkenabstand", "Vielfaches der Materialstärke", s => s.Space, (s, v) => s.Space = v),
        new("randabstand", "Randabstand", "Vielfaches des Zinkenabstands", s => s.SurroundingSpaces, (s, v) => s.SurroundingSpaces = v),
        new("spiel", "Spiel", "Vielfaches der Materialstärke", s => s.Play, (s, v) => s.Play = v),
    };

    private static readonly Field[] SlopeNumbers =
    {
        new("hoehe_vorne", "Höhe vorne", "Höhe der senkrechten Vorderwand in mm, darüber beginnt die Schräge", s => s.FrontHeight, (s, v) => s.FrontHeight = v),
        new("tiefe_oben", "Tiefe oben", "Tiefe des waagrechten Deckels in mm, von der Rückwand bis zur Schräge", s => s.TopDepth, (s, v) => s.TopDepth = v),
    };

    private static readonly Field[] BoardNumbers =
    {
        new("spalten", "Spalten", "Zahl der Lochspalten, ungerade, Plattenbreite = (spalten - 1) * 20 mm + rand_links + rand_rechts", s => s.Columns, (s, v) => s.Columns = v),
        new("reihen", "Reihen", "Zahl der Lochreihen, ungerade, Plattenhöhe = (reihen - 1) * 20 mm + rand_oben + rand_unten", s => s.Rows, (s, v) => s.Rows = v),
        new("rand_oben", "Rand oben", "von der Mitte der äußersten Löcher bis zur Kante oben in mm, 15 bis 100, Standard 30", s => s.TopMargin, (s, v) => s.TopMargin = v),
        new("rand_unten", "Rand unten", "von der Mitte der äußersten Löcher bis zur Kante unten in mm, 15 bis 100, Standard 20", s => s.BottomMargin, (s, v) => s.BottomMargin = v),
        new("rand_links", "Rand links", "von der Mitte der äußersten Löcher bis zur Kante links in mm, 15 bis 100, Standard 20", s => s.LeftMargin, (s, v) => s.LeftMargin = v),
        new("rand_rechts", "Rand rechts", "von der Mitte der äußersten Löcher bis zur Kante rechts in mm, 15 bis 100, Standard 20", s => s.RightMargin, (s, v) => s.RightMargin = v),
        new("eckenradius", "Eckenradius", "Rundung der Plattenecken in mm, 0 bis 20", s => s.CornerRadius, (s, v) => s.CornerRadius = v),
    };

    // Breite und Tiefe haben beim Organizer je nach Art der Größe eine andere Bedeutung, siehe BuildPrompt
    private static readonly Field[] DrawerNumbers = Numbers.Select(f => f.Key switch
    {
        "breite" => f with { Description = "links nach rechts in mm" },
        "tiefe" => f with { Description = "hinten nach vorne in mm" },
        _ => f,
    }).ToArray();

    private static IEnumerable<Field> FieldsOf(BoxSettings s) => s.Type switch
    {
        BoxType.Slanted => Numbers.Concat(SlopeNumbers),
        BoxType.Drawer => DrawerNumbers,
        BoxType.Pegboard => BoardNumbers.Concat(Numbers.Where(f => f.Key is "materialstaerke" or "abbrand")),
        _ => Numbers,
    };

    /// <summary>Plattenname in der Anfrage: klein und ohne Umlaut.</summary>
    private static string Key(string part) => part.ToLowerInvariant().Replace("ä", "ae");

    /// <param name="selected">Beschreibungen der Stellen, die der Benutzer in der 3D-Ansicht angeklickt hat.</param>
    public static string BuildPrompt(string question, BoxSettings s, IEnumerable<string> history, IReadOnlyList<string>? selected = null)
    {
        var sb = new StringBuilder();
        bool board = s.Type == BoxType.Pegboard, drawer = s.Type == BoxType.Drawer;
        sb.AppendLine(board
            ? "Du hilfst in der Windows-Anwendung BullBox beim Anpassen einer gelaserten Lochplatte im Raster von IKEA SKÅDIS: Langlöcher 5 × 15 mm, " +
              "in jeder Reihe 40 mm auseinander, jede zweite Reihe um 20 mm versetzt, Reihen alle 20 mm. Dieses Raster ist fest. " +
              $"Reihen und Spalten müssen immer ungerade sein, von 1 bis {Pegboard.MaxCount}. Wünscht der Benutzer eine gerade Zahl, nimm die nächsthöhere ungerade und sag es ihm. " +
              "Nennt er eine Plattengröße, rechne sie in ungerade Zahlen um; den Rest gleichen die Ränder aus, möglichst je 20 und nicht unter 15."
            : drawer ? "Du hilfst in der Windows-Anwendung BullBox beim Anpassen eines gelaserten Schubladen-Organizers mit Fingerzinken: eine oben offene Kiste " +
              "aus den Platten vorne, hinten, links, rechts und unten mit Zwischenwänden, die sie in Spalten und Reihen teilen. Die Zinken, Schlitze und Kreuzverbindungen der Zwischenwände rechnet BullBox immer selbst."
            : "Du hilfst in der Windows-Anwendung BullBox beim Anpassen einer geschlossenen Laser-Kiste mit Fingerzinken.");
        if (s.Type == BoxType.Slanted)
            sb.AppendLine("Die Kiste hat vorne oben eine Schräge: Von der niedrigen Vorderwand steigt die Platte \"schraege\" zum Deckel nach hinten an. " +
                $"Die Neigung ergibt sich aus arctan((hoehe - hoehe_vorne) / (tiefe - tiefe_oben)), derzeit {Number(Math.Round(s.SlopeAngle * 180 / Math.PI, 1))} Grad, erlaubt sind 15 bis 75.");
        sb.AppendLine("Verwende keine Werkzeuge und keine Dateien. Antworte nur mit einem JSON-Objekt ohne weiteren Text, in dieser Form:");
        sb.AppendLine("{\"antwort\":\"kurzer deutscher Text\",\"aenderungen\":{\"" + (board ? "spalten\":17}}" : "breite\":120}}"));
        sb.AppendLine("In \"aenderungen\" stehen nur Werte, die sich ändern sollen. Bei reinen Fragen bleibt es leer: {}.");
        sb.AppendLine("Was mit diesen Werten nicht machbar ist, erklärst du in \"antwort\", ohne etwas zu ändern.");
        sb.AppendLine();
        sb.AppendLine("Aktuelle Werte:");
        foreach (Field f in FieldsOf(s))
            sb.AppendLine($"- {f.Key} = {f.Get(s).ToString("0.####", CultureInfo.InvariantCulture)} ({f.Description})");
        if (!board && !drawer) sb.AppendLine($"- aussenmasse = {(s.Outside ? "true" : "false")} (true: Maße sind außen gemessen, false: innen)");
        if (drawer) DescribeLayout(sb, s);
        if (!board)
            sb.AppendLine($"- zinken_abschleifen = {(s.SandFingers ? "true" : "false")} (true: alle Zinken sind 0,3 mm länger und werden nach dem Kleben bündig geschliffen; false: gleich bündig" +
                (s.Type == BoxType.Slanted ? ", an den Knickkanten der Schräge bleibt dann außen ein schmaler Spalt)" : ")") + "");
        sb.AppendLine($"- beschriftung = {(s.Labels ? "true" : "false")}");
        sb.AppendLine("- ausschnitte = " + CutoutsToJson(s));
        sb.AppendLine();
        if (drawer) DescribeLayoutCommands(sb, s);
        sb.AppendLine("Ausschnitte sind Öffnungen in den Platten (Fenster, Türen, Schlitze, Kabellöcher). Regeln:");
        sb.AppendLine("- \"ausschnitte\" ist immer die vollständige neue Liste. Vorhandene, die bleiben sollen, wieder anführen; [] entfernt alle.");
        if (board)
        {
            sb.AppendLine("- Die einzige Platte heißt \"platte\". Ausschnitte kommen zusätzlich zum Lochraster, Rasterlöcher im Weg entfallen von selbst. Die ganze Platte kann nicht entfallen.");
        }
        sb.AppendLine("- Rechteck: {\"platte\":\"" + (board ? "platte" : "vorne") + "\",\"form\":\"rechteck\",\"links\":10,\"unten\":0,\"breite\":50,\"hoehe\":38}");
        sb.AppendLine("- Rechtecke können mit \"radius\" abgerundete Ecken haben, höchstens die halbe Schmalseite. Langloch 30 × 80 mm: \"breite\":30,\"hoehe\":80,\"radius\":15.");
        sb.AppendLine("- Reicht ein Rechteck bis an den Rand, hat es dort zwei Außenecken in der Platte. \"randecken\" rundet sie einzeln, Radius in mm: " +
            "{\"randecken\":{\"oben_links\":5,\"oben_rechts\":5}}. Möglich sind nur Ecken des Rechtecks, bei denen genau eine der beiden Seiten am Plattenrand liegt: " +
            "geht die Öffnung oben hinaus, sind es oben_links und oben_rechts. \"radius\" gilt dagegen nur für die Ecken im Inneren der Platte. Fehlende Randecken sind scharf, vorhandene also wieder anführen.");
        if (!board) sb.AppendLine("- Reicht ein Rechteck bis an den Rand, werden die Zinken der Nachbarplatten dort aufgefüllt (\"zinken\":\"auffuellen\", Standard) oder abgeschnitten (\"zinken\":\"abschneiden\"). Gib \"zinken\" bei neuen Ausschnitten nur an, wenn der Benutzer es gesagt hat, sonst fragt BullBox selbst nach. Bei vorhandenen Ausschnitten übernimm den Wert.");
        sb.AppendLine("- Fehlt die Position, setze die Öffnung mittig auf die Platte. " + (board ? "" : "Fehlt die Platte, frage in \"antwort\" nach und ändere nichts."));
        sb.AppendLine("- Kreis: {\"platte\":\"" + (board ? "platte" : "hinten") + "\",\"form\":\"kreis\",\"mitte_x\":20,\"mitte_y\":30,\"durchmesser\":8}");
        sb.AppendLine("- platte: " + string.Join(", ", s.PartNames.Select(Key)) + ". Alles in mm, von außen auf die Platte gesehen, ab den " + (board ? "Kanten der Platte." : "Innenkanten der Box."));
        if (drawer) sb.AppendLine("- Bei \"unten\" ist die Unterkante hinten. Oben ist immer offen, eine Platte \"oben\" gibt es nicht. In Zwischenwände sind keine Ausschnitte möglich.");
        else if (!board) sb.AppendLine("- Bei \"oben\" ist die Unterkante vorne, bei \"unten\" ist die Unterkante hinten.");
        sb.AppendLine("- Über die ganze Breite oder Höhe: \"breite\":\"voll\" bzw. \"hoehe\":\"voll\".");
        if (!board) sb.AppendLine("- Offene Seite ohne Platte (zum Beispiel " + (drawer ? "vorne offen): {\"platte\":\"vorne\"" : "oben offen, ohne Deckel): {\"platte\":\"oben\"") + ",\"form\":\"offen\"}. Die Zinken der Nachbarplatten passt BullBox selbst an, die Maße dafür nicht ändern.");
        sb.AppendLine($"- Abstand zum Rand ist entweder 0 (Öffnung geht durch den Rand) oder mindestens {Number(s.Thickness)}. Kreise dürfen den Rand nicht berühren.");
        if (s.Type == BoxType.Slanted)
        {
            sb.AppendLine("- Bei \"schraege\" ist die Unterkante vorne an der Vorderwand, die Höhe wird entlang der Schräge gemessen.");
            sb.AppendLine("- An den beiden Knickkanten reichen die Zinken tief in die Platten. Abstand dort entweder 0 oder mindestens: " +
                $"vorne oben und schraege unten {Number(Math.Ceiling((s.FrontJointDepth + s.Thickness) * 10) / 10)}, schraege oben und oben unten {Number(Math.Ceiling((s.TopJointDepth + s.Thickness) * 10) / 10)}.");
            sb.AppendLine($"- Die Platten links und rechts sind fünfeckig. Ausschnitte müssen dort rundum mindestens {Number(s.Thickness)} mm innerhalb liegen, auch von der Schräge. Möglich ist sonst nur \"offen\".");
        }
        foreach (string part in s.PartNames)
            sb.AppendLine($"- Platte {Key(part)}: {Number(s.PartSize(part).Width)} breit, {Number(s.PartSize(part).Height)} hoch");

        var lines = history.ToList();
        if (lines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Bisheriges Gespräch:");
            foreach (string line in lines) sb.AppendLine(line);
        }
        if (selected is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("Der Benutzer hat in der 3D-Ansicht diese Stellen angeklickt. \"Hier\", \"diese Kante\", \"die Fläche\", \"die Rundung\" und Ähnliches meinen sie:");
            for (int i = 0; i < selected.Count; i++) sb.AppendLine($"{i + 1}. {selected[i]}");
            sb.AppendLine("Positionen sind wie bei den Ausschnitten gemessen, auch bei Innenseiten von außen auf die Platte gesehen. " +
                "Nennt die Nachricht keine Platte oder Position, gelten die der angeklickten Stelle, dann nicht nachfragen und nicht mittig setzen. " +
                "Nennt sie ausdrücklich etwas anderes, gilt die Nachricht.");
        }
        sb.AppendLine();
        sb.AppendLine("Neue Nachricht: " + question);
        return sb.ToString();
    }

    public static AssistantResult Interpret(string raw, BoxSettings current)
    {
        int start = raw.IndexOf('{'), end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return NoChange(raw.Trim());

        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw.Substring(start, end - start + 1));
            JsonElement root = doc.RootElement;
            string reply = root.TryGetProperty("antwort", out JsonElement a) && a.ValueKind == JsonValueKind.String
                ? a.GetString()! : "";
            if (!root.TryGetProperty("aenderungen", out JsonElement changes) || changes.ValueKind != JsonValueKind.Object)
                return NoChange(reply.Length > 0 ? reply : raw.Trim());

            BoxSettings next = current.Clone();
            var log = new List<string>();
            var ask = new List<Cutout>();
            var de = CultureInfo.GetCultureInfo("de-AT");
            if (current.Type == BoxType.Drawer) ApplySizeModes(changes, next, log);
            foreach (Field f in FieldsOf(current))
            {
                if (!changes.TryGetProperty(f.Key, out JsonElement v) || v.ValueKind != JsonValueKind.Number) continue;
                double old = f.Get(next), value = v.GetDouble();
                if (Math.Abs(old - value) < 1e-9) continue;
                f.Set(next, value);
                log.Add(string.Format(de, "{0}: {1:0.####} → {2:0.####}", f.Label, old, value));
            }
            if (next.Type != BoxType.Drawer && TryBool(changes, "aussenmasse", out bool outside) && outside != next.Outside)
            {
                next.Outside = outside;
                log.Add(outside ? "Maße gelten jetzt außen" : "Maße gelten jetzt innen");
            }
            if (TryBool(changes, "beschriftung", out bool labels) && labels != next.Labels)
            {
                next.Labels = labels;
                log.Add(labels ? "Beschriftung ein" : "Beschriftung aus");
            }
            if (next.Type != BoxType.Pegboard && TryBool(changes, "zinken_abschleifen", out bool sand) && sand != next.SandFingers)
            {
                next.SandFingers = sand;
                log.Add(sand ? "Zinken zum Abschleifen (0,3 mm länger)" : "Zinken bündig");
            }
            if (current.Type == BoxType.Drawer && changes.TryGetProperty("aufteilung", out JsonElement commands))
            {
                try
                {
                    ApplyLayout(commands, next, log);
                }
                catch (LayoutException e)
                {
                    return NoChange(reply + "\nDer Vorschlag wurde nicht übernommen: " + e.Message);
                }
            }
            if (changes.TryGetProperty("ausschnitte", out JsonElement cutouts))
            {
                List<Cutout>? list = ParseCutouts(cutouts, current.PartNames, out List<Cutout> unspecified);
                if (list == null)
                    return NoChange(reply + "\nDer Vorschlag wurde nicht übernommen: Die Angaben zu den Ausschnitten waren unvollständig.");
                log.AddRange(next.Cutouts.Except(list).Select(c => "Ausschnitt entfernt – " + c.Describe()));
                log.AddRange(list.Except(next.Cutouts).Select(c => "Ausschnitt neu – " + c.Describe()));
                next.Cutouts = list;
                foreach (Cutout c in unspecified)
                {
                    if (next.AffectsNeighbours(c)) ask.Add(c);
                }
            }

            if (log.Count == 0) return NoChange(reply.Length > 0 ? reply : "Keine Änderung.");
            string? error = next.Validate();
            if (error == null) log.AddRange(SmallerCorners(next));
            if (error == null && next.Type == BoxType.Drawer && next.SizeText(de, " × ") != current.SizeText(de, " × "))
                log.Add($"Außengröße: {next.SizeText(de, " × ")} mm");
            return error == null
                ? new AssistantResult(reply, next, log, ask)
                : NoChange(reply + "\nDer Vorschlag wurde nicht übernommen: " + error);
        }
        catch (JsonException)
        {
            return NoChange(raw.Trim());
        }
    }

    /// <summary>Neben Zinken ist für die Rundung einer Außenecke manchmal weniger Platz als gewünscht.</summary>
    private static IEnumerable<string> SmallerCorners(BoxSettings s)
    {
        if (!s.Cutouts.Any(c => Enumerable.Range(0, 4).Any(i => c.EdgeRadius(i) > 0))) yield break;
        foreach (EdgeCorner corner in BoxTypes.Build(s).SelectMany(p => p.EdgeCorners))
        {
            double wanted = s.Cutouts[corner.Cutout].EdgeRadius(corner.Corner);
            if (wanted - corner.Round.Radius > 0.01)
                yield return string.Format(CultureInfo.GetCultureInfo("de-AT"), "Hinweis: An der Außenecke {0} ({1}) ist nur Platz für {2:0.##} mm Radius, daneben endet die Kante.",
                    Cutout.CornerNames[corner.Corner], s.Cutouts[corner.Cutout].Part, corner.Round.Radius);
        }
    }

    private static string Number(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static string CornerKey(int corner) => Cutout.CornerNames[corner].Replace(' ', '_');

    private static string CutoutsToJson(BoxSettings s)
    {
        string Fingers(Cutout c) =>
            !s.AffectsNeighbours(c) ? "" : c.TrimFingers ? ",\"zinken\":\"abschneiden\"" : ",\"zinken\":\"auffuellen\"";
        string EdgeCorners(Cutout c)
        {
            var list = Enumerable.Range(0, 4).Where(i => c.EdgeRadius(i) > 0).Select(i => $"\"{CornerKey(i)}\":{Number(c.EdgeRadius(i))}").ToList();
            return list.Count == 0 ? "" : ",\"randecken\":{" + string.Join(",", list) + "}";
        }
        string Size(double? v) => v == null ? "\"voll\"" : Number(v.Value);
        return "[" + string.Join(",", s.Cutouts.Select(c =>
        {
            string part = Key(c.Part);
            if (c.Shape == CutoutShape.Rectangle && c.Width == null && c.Height == null)
                return $"{{\"platte\":\"{part}\",\"form\":\"offen\"}}";
            return c.Shape == CutoutShape.Circle
                ? $"{{\"platte\":\"{part}\",\"form\":\"kreis\",\"mitte_x\":{Number(c.X)},\"mitte_y\":{Number(c.Y)},\"durchmesser\":{Size(c.Width)}}}"
                : $"{{\"platte\":\"{part}\",\"form\":\"rechteck\",\"links\":{Number(c.X)},\"unten\":{Number(c.Y)},\"breite\":{Size(c.Width)},\"hoehe\":{Size(c.Height)}{(c.Radius > 0 ? ",\"radius\":" + Number(c.Radius) : "")}{EdgeCorners(c)}{Fingers(c)}}}";
        })) + "]";
    }

    /// <summary>Liefert null, wenn ein Eintrag nicht eindeutig ist; dann wird gar nichts übernommen.</summary>
    private static List<Cutout>? ParseCutouts(JsonElement array, IReadOnlyList<string> parts, out List<Cutout> unspecified)
    {
        unspecified = new List<Cutout>();
        if (array.ValueKind != JsonValueKind.Array) return null;
        var result = new List<Cutout>();
        foreach (JsonElement e in array.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            string? name = TextOf(e, "platte"), shape = TextOf(e, "form");
            string? part = name == null ? null : parts.FirstOrDefault(p => Key(p) == Key(name));
            if (part == null) return null;

            if (shape == "offen")
            {
                result.Add(new Cutout(part, CutoutShape.Rectangle, 0, 0, null, null));
            }
            else if (shape == "kreis")
            {
                if (NumberOf(e, "mitte_x") is not double x || NumberOf(e, "mitte_y") is not double y ||
                    NumberOf(e, "durchmesser") is not double d) return null;
                result.Add(new Cutout(part, CutoutShape.Circle, x, y, d, d));
            }
            else if (shape == "rechteck")
            {
                bool fullWidth = TextOf(e, "breite") == "voll", fullHeight = TextOf(e, "hoehe") == "voll";
                double? width = NumberOf(e, "breite"), height = NumberOf(e, "hoehe");
                double? left = fullWidth ? 0 : NumberOf(e, "links"), bottom = fullHeight ? 0 : NumberOf(e, "unten");
                if (left == null || bottom == null || (width == null && !fullWidth) || (height == null && !fullHeight)) return null;
                string? fingers = TextOf(e, "zinken");
                var cutout = new Cutout(part, CutoutShape.Rectangle, left.Value, bottom.Value, width, height,
                    NumberOf(e, "radius") ?? 0, fingers == "abschneiden");
                if (e.TryGetProperty("randecken", out JsonElement corners))
                {
                    if (corners.ValueKind != JsonValueKind.Object) return null;
                    for (int i = 0; i < 4; i++) cutout = cutout.WithEdgeRadius(i, NumberOf(corners, CornerKey(i)) ?? 0);
                }
                result.Add(cutout);
                if (fingers is not ("abschneiden" or "auffuellen")) unspecified.Add(cutout);
            }
            else return null;
        }
        return result;
    }

    private static string? TextOf(JsonElement e, string key) =>
        e.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim().ToLowerInvariant() : null;

    private static double? NumberOf(JsonElement e, string key) =>
        e.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool TryBool(JsonElement parent, string key, out bool value)
    {
        value = false;
        if (!parent.TryGetProperty(key, out JsonElement e)) return false;
        value = e.ValueKind == JsonValueKind.True;
        return e.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    private static AssistantResult NoChange(string reply) => new(reply, null, Array.Empty<string>(), Array.Empty<Cutout>());
}
