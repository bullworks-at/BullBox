using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace BullBox.Core;

/// <summary>Ergebnis der letzten Update-Prüfung, bleibt in den Einstellungen gespeichert.</summary>
public sealed class UpdateState
{
    public DateTime? Checked { get; set; }
    public string? Latest { get; set; }
    public string? SetupUrl { get; set; }
    public string? Sha256 { get; set; }

    /// <summary>Einzelne BullBox.exe, für ein BullBox ohne Setup.</summary>
    public string? ExeUrl { get; set; }
    public string? ExeSha256 { get; set; }

    /// <summary>Neuere Version samt passender Datei, sonst null.</summary>
    [JsonIgnore]
    public string? Newer =>
        Latest != null && Updater.File(this).Url != null && Updater.Compare(Latest, Updater.CurrentVersion) > 0 ? Latest : null;
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
}

/// <summary>
/// Sucht auf GitHub nach einer neueren Version und lädt sie. Installiertes BullBox aktualisiert das Setup, eine einzelne EXE ersetzt
/// sich selbst in ihrem Ordner. Wie bei BullDeck wird beim Start höchstens einmal pro Woche geprüft, sofort per Rechtsklick auf den Knopf.
/// </summary>
public static class Updater
{
    public const string RepoUrl = "https://github.com/bullworks-at/BullBox";
    private const string ApiUrl = "https://api.github.com/repos/bullworks-at/BullBox/releases/latest";
    private const string SetupName = "BullBox-Setup.exe", ExeName = "BullBox.exe", OldSuffix = ".alt";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    public static string CurrentVersion { get; } = Clean(
        typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0");

    /// <summary>Mit dem Setup installiert?</summary>
    public static bool IsInstalled => System.IO.File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>Die für dieses BullBox passende Datei des Release.</summary>
    internal static (string? Url, string? Sha256, string Name) File(UpdateState state) => IsInstalled
        ? (state.SetupUrl, state.Sha256, SetupName) : (state.ExeUrl, state.ExeSha256, ExeName);

    public static bool IsDue(UpdateState state) => File(state).Url == null ||
        state.Checked is not { } last || last > DateTime.Now || DateTime.Now - last >= Interval;

    /// <summary>Fragt den neuesten Release ab. Liefert eine Meldung, wenn das nicht geklappt hat, sonst null.</summary>
    public static async Task<string?> CheckAsync(UpdateState state)
    {
        try
        {
            using HttpClient http = CreateClient();
            http.Timeout = TimeSpan.FromSeconds(30);
            using HttpResponseMessage response = await http.GetAsync(ApiUrl);
            if (response.StatusCode == HttpStatusCode.NotFound) return "kein Release gefunden";
            response.EnsureSuccessStatusCode();
            Read(state, await response.Content.ReadAsStringAsync());
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return "GitHub nicht erreichbar";
        }
    }

    /// <summary>Übernimmt Version, Adressen und Prüfsummen aus der Antwort von GitHub.</summary>
    public static void Read(UpdateState state, string json)
    {
        JsonNode? release = JsonNode.Parse(json);
        (string? Url, string? Sha256) Asset(string name)
        {
            JsonNode? asset = (release?["assets"] as JsonArray)?.FirstOrDefault(a => (string?)a?["name"] == name);
            string? digest = (string?)asset?["digest"];
            return ((string?)asset?["browser_download_url"], digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? digest[7..] : null);
        }
        state.Latest = Clean((string?)release?["tag_name"] ?? "");
        (state.SetupUrl, state.Sha256) = Asset(SetupName);
        (state.ExeUrl, state.ExeSha256) = Asset(ExeName);
        // Fehlt die Datei noch (GitHub baut sie erst nach dem Veröffentlichen), beim nächsten Start wieder nachsehen, siehe IsDue
        state.Checked = DateTime.Now;
    }

    /// <summary>Lädt Setup oder EXE in den temporären Ordner und liefert dessen Pfad. Fortschritt in Prozent.</summary>
    public static async Task<string> DownloadAsync(UpdateState state, IProgress<double> progress, CancellationToken cancel)
    {
        var (address, sha256, name) = File(state);
        string url = address ?? throw new UpdateException("Es gibt keine neuere Version.");
        if (!url.StartsWith(RepoUrl + "/releases/download/", StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("Unerwartete Download-Adresse: " + url);

        string file = Path.Combine(Path.GetTempPath(), "BullBox-Update", name);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using HttpClient http = CreateClient();
            using HttpResponseMessage response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0, done = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancel))
            await using (FileStream target = System.IO.File.Create(file))
            {
                var buffer = new byte[81920];
                int count;
                while ((count = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, count), cancel);
                    hash.AppendData(buffer, 0, count);
                    done += count;
                    if (total > 0) progress.Report(100.0 * done / total);
                }
            }
            if (total > 0 && done != total) throw new UpdateException("Der Download ist unvollständig. Bitte noch einmal versuchen.");
            if (sha256 != null && !Convert.ToHexString(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("Die Prüfsumme des Downloads stimmt nicht. Bitte noch einmal versuchen.");
            return file;
        }
        catch (HttpRequestException)
        {
            throw new UpdateException("GitHub ist nicht erreichbar. Bitte die Internetverbindung prüfen.");
        }
        catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new UpdateException("GitHub antwortet nicht. Bitte später noch einmal versuchen.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("Das Update konnte nicht geladen werden: " + e.Message);
        }
    }

    /// <summary>
    /// Ersetzt eine laufende EXE. Windows lässt sie umbenennen, aber nicht überschreiben; die bisherige bleibt als „.alt“ liegen, bis
    /// die neue Version sie beim Start löscht. Geht etwas schief, bleibt alles, wie es war.
    /// </summary>
    public static void Replace(string exe, string update)
    {
        string old = exe + OldSuffix;
        try
        {
            System.IO.File.Delete(old);
            System.IO.File.Move(exe, old);
            try
            {
                System.IO.File.Copy(update, exe);
            }
            catch
            {
                System.IO.File.Move(old, exe, overwrite: true);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("BullBox konnte nicht ersetzt werden: " + e.Message);
        }
    }

    /// <summary>Räumt nach einem Update die alte EXE weg. Läuft sie gerade noch, klappt es beim nächsten Start.</summary>
    public static void DeleteOld()
    {
        try
        {
            if (Environment.ProcessPath is { } exe) System.IO.File.Delete(exe + OldSuffix);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // stört nicht
        }
    }

    /// <summary>„v1.2.3+abc“ → „1.2.3“.</summary>
    public static string Clean(string version) => version.Trim().TrimStart('v', 'V').Split('+')[0];

    /// <summary>Vergleicht Zahl für Zahl; eine Vorabversion („1.2.0-beta“) zählt weniger als die fertige.</summary>
    public static int Compare(string a, string b)
    {
        static (Version Number, bool Final) Parse(string text)
        {
            string[] parts = Clean(text).Split('-', 2);
            string[] numbers = parts[0].Split('.').Concat(new[] { "0", "0", "0" }).Take(3).ToArray();
            return (Version.TryParse(string.Join('.', numbers), out Version? v) ? v : new Version(0, 0, 0), parts.Length == 1);
        }
        return Parse(a).CompareTo(Parse(b));
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BullBox", CurrentVersion));
        return http;
    }
}
