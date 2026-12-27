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
public static class BoxAssistant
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

    public static string BuildPrompt(string question, BoxSettings s, IEnumerable<string> history)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Du hilfst in der Windows-Anwendung BullBox beim Anpassen einer geschlossenen Laser-Kiste mit Fingerzinken.");
        sb.AppendLine("Verwende keine Werkzeuge und keine Dateien. Antworte nur mit einem JSON-Objekt ohne weiteren Text, in dieser Form:");
        sb.AppendLine("{\"antwort\":\"kurzer deutscher Text\",\"aenderungen\":{\"breite\":120}}");
        sb.AppendLine("In \"aenderungen\" stehen nur Werte, die sich ändern sollen. Bei reinen Fragen bleibt es leer: {}.");
        sb.AppendLine("Was mit diesen Werten nicht machbar ist, erklärst du in \"antwort\", ohne etwas zu ändern.");
        sb.AppendLine();
        sb.AppendLine("Aktuelle Werte:");
        foreach (Field f in Numbers)
            sb.AppendLine($"- {f.Key} = {f.Get(s).ToString("0.####", CultureInfo.InvariantCulture)} ({f.Description})");
        sb.AppendLine($"- aussenmasse = {(s.Outside ? "true" : "false")} (true: Maße sind außen gemessen, false: innen)");
        sb.AppendLine($"- beschriftung = {(s.Labels ? "true" : "false")}");
        sb.AppendLine("- ausschnitte = " + CutoutsToJson(s));
        sb.AppendLine();
        sb.AppendLine("Ausschnitte sind Öffnungen in den Platten (Fenster, Türen, Schlitze, Kabellöcher). Regeln:");
        sb.AppendLine("- \"ausschnitte\" ist immer die vollständige neue Liste. Vorhandene, die bleiben sollen, wieder anführen; [] entfernt alle.");
        sb.AppendLine("- Rechteck: {\"platte\":\"vorne\",\"form\":\"rechteck\",\"links\":10,\"unten\":0,\"breite\":50,\"hoehe\":38}");
        sb.AppendLine("- Rechtecke können mit \"radius\" abgerundete Ecken haben, höchstens die halbe Schmalseite. Langloch 30 × 80 mm: \"breite\":30,\"hoehe\":80,\"radius\":15.");
        sb.AppendLine("- Reicht ein Rechteck bis an den Rand, werden die Zinken der Nachbarplatten dort aufgefüllt (\"zinken\":\"auffuellen\", Standard) oder abgeschnitten (\"zinken\":\"abschneiden\"). Gib \"zinken\" bei neuen Ausschnitten nur an, wenn der Benutzer es gesagt hat, sonst fragt BullBox selbst nach. Bei vorhandenen Ausschnitten übernimm den Wert.");
        sb.AppendLine("- Fehlt die Position, setze die Öffnung mittig auf die Platte. Fehlt die Platte, frage in \"antwort\" nach und ändere nichts.");
        sb.AppendLine("- Kreis: {\"platte\":\"hinten\",\"form\":\"kreis\",\"mitte_x\":20,\"mitte_y\":30,\"durchmesser\":8}");
        sb.AppendLine("- platte: vorne, hinten, links, rechts, oben, unten. Alles in mm, von außen auf die Platte gesehen, ab den Innenkanten der Box.");
        sb.AppendLine("- Bei \"oben\" ist die Unterkante vorne, bei \"unten\" ist die Unterkante hinten.");
        sb.AppendLine("- Über die ganze Breite oder Höhe: \"breite\":\"voll\" bzw. \"hoehe\":\"voll\".");
        sb.AppendLine("- Offene Seite ohne Platte (zum Beispiel oben offen, ohne Deckel): {\"platte\":\"oben\",\"form\":\"offen\"}. Die Zinken der Nachbarplatten passt BullBox selbst an, die Maße dafür nicht ändern.");
        sb.AppendLine($"- Abstand zum Rand ist entweder 0 (Öffnung geht durch den Rand, die Zinken passt BullBox selbst an) oder mindestens {Number(s.Thickness)}. Kreise dürfen den Rand nicht berühren.");
        foreach (string part in Cutout.PartNames)
            sb.AppendLine($"- Platte {part.ToLowerInvariant()}: {Number(s.PartSize(part).Width)} breit, {Number(s.PartSize(part).Height)} hoch");

        var lines = history.ToList();
        if (lines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Bisheriges Gespräch:");
            foreach (string line in lines) sb.AppendLine(line);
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
            foreach (Field f in Numbers)
            {
                if (!changes.TryGetProperty(f.Key, out JsonElement v) || v.ValueKind != JsonValueKind.Number) continue;
                double old = f.Get(next), value = v.GetDouble();
                if (Math.Abs(old - value) < 1e-9) continue;
                f.Set(next, value);
                log.Add(string.Format(de, "{0}: {1:0.####} → {2:0.####}", f.Label, old, value));
            }
            if (TryBool(changes, "aussenmasse", out bool outside) && outside != next.Outside)
            {
                next.Outside = outside;
                log.Add(outside ? "Maße gelten jetzt außen" : "Maße gelten jetzt innen");
            }
            if (TryBool(changes, "beschriftung", out bool labels) && labels != next.Labels)
            {
                next.Labels = labels;
                log.Add(labels ? "Beschriftung ein" : "Beschriftung aus");
            }
            if (changes.TryGetProperty("ausschnitte", out JsonElement cutouts))
            {
                List<Cutout>? list = ParseCutouts(cutouts, out List<Cutout> unspecified);
                if (list == null)
                    return NoChange(reply + "\nDer Vorschlag wurde nicht übernommen: Die Angaben zu den Ausschnitten waren unvollständig.");
                log.AddRange(next.Cutouts.Except(list).Select(c => "Ausschnitt entfernt – " + c.Describe()));
                log.AddRange(list.Except(next.Cutouts).Select(c => "Ausschnitt neu – " + c.Describe()));
                next.Cutouts = list;
                foreach (Cutout c in unspecified)
                {
                    var (w, h) = next.PartSize(c.Part);
                    if (c.AffectsNeighbours(w, h)) ask.Add(c);
                }
            }

            if (log.Count == 0) return NoChange(reply.Length > 0 ? reply : "Keine Änderung.");
            string? error = next.Validate();
            return error == null
                ? new AssistantResult(reply, next, log, ask)
                : NoChange(reply + "\nDer Vorschlag wurde nicht übernommen: " + error);
        }
        catch (JsonException)
        {
            return NoChange(raw.Trim());
        }
    }

    private static string Number(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static string CutoutsToJson(BoxSettings s)
    {
        string Fingers(Cutout c)
        {
            var (w, h) = s.PartSize(c.Part);
            return !c.AffectsNeighbours(w, h) ? "" : c.TrimFingers ? ",\"zinken\":\"abschneiden\"" : ",\"zinken\":\"auffuellen\"";
        }
        string Size(double? v) => v == null ? "\"voll\"" : Number(v.Value);
        return "[" + string.Join(",", s.Cutouts.Select(c =>
        {
            string part = c.Part.ToLowerInvariant();
            if (c.Shape == CutoutShape.Rectangle && c.Width == null && c.Height == null)
                return $"{{\"platte\":\"{part}\",\"form\":\"offen\"}}";
            return c.Shape == CutoutShape.Circle
                ? $"{{\"platte\":\"{part}\",\"form\":\"kreis\",\"mitte_x\":{Number(c.X)},\"mitte_y\":{Number(c.Y)},\"durchmesser\":{Size(c.Width)}}}"
                : $"{{\"platte\":\"{part}\",\"form\":\"rechteck\",\"links\":{Number(c.X)},\"unten\":{Number(c.Y)},\"breite\":{Size(c.Width)},\"hoehe\":{Size(c.Height)}{(c.Radius > 0 ? ",\"radius\":" + Number(c.Radius) : "")}{Fingers(c)}}}";
        })) + "]";
    }

    /// <summary>Liefert null, wenn ein Eintrag nicht eindeutig ist; dann wird gar nichts übernommen.</summary>
    private static List<Cutout>? ParseCutouts(JsonElement array, out List<Cutout> unspecified)
    {
        unspecified = new List<Cutout>();
        if (array.ValueKind != JsonValueKind.Array) return null;
        var result = new List<Cutout>();
        foreach (JsonElement e in array.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            string? name = TextOf(e, "platte"), shape = TextOf(e, "form");
            string? part = Cutout.PartNames.FirstOrDefault(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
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
