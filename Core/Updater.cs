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

    /// <summary>Neuere Version samt Setup, sonst null.</summary>
    [JsonIgnore]
    public string? Newer =>
        Latest != null && SetupUrl != null && Updater.Compare(Latest, Updater.CurrentVersion) > 0 ? Latest : null;
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
}

/// <summary>Sucht auf GitHub nach einer neueren Version und lädt deren BullBox-Setup.exe.</summary>
public static class Updater
{
    public const string RepoUrl = "https://github.com/bullworks-at/BullBox";
    private const string ApiUrl = "https://api.github.com/repos/bullworks-at/BullBox/releases/latest";
    private const string SetupName = "BullBox-Setup.exe";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    public static string CurrentVersion { get; } = Clean(
        typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0");

    /// <summary>Mit dem Setup installiert? Eine einzeln heruntergeladene EXE kann sich nicht selbst aktualisieren.</summary>
    public static bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public static bool IsDue(UpdateState state) =>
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

    /// <summary>Übernimmt Version, Setup-Adresse und Prüfsumme aus der Antwort von GitHub.</summary>
    public static void Read(UpdateState state, string json)
    {
        JsonNode? release = JsonNode.Parse(json);
        JsonNode? setup = (release?["assets"] as JsonArray)?.FirstOrDefault(a => (string?)a?["name"] == SetupName);
        string? digest = (string?)setup?["digest"];
        state.Latest = Clean((string?)release?["tag_name"] ?? "");
        state.SetupUrl = (string?)setup?["browser_download_url"];
        state.Sha256 = digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? digest[7..] : null;
        // Fehlt das Setup noch (GitHub baut es erst nach dem Veröffentlichen), beim nächsten Start wieder nachsehen
        state.Checked = setup != null ? DateTime.Now : null;
    }

    /// <summary>Lädt das Setup in den temporären Ordner und liefert dessen Pfad. Fortschritt in Prozent.</summary>
    public static async Task<string> DownloadAsync(UpdateState state, IProgress<double> progress, CancellationToken cancel)
    {
        string url = state.SetupUrl ?? throw new UpdateException("Es gibt keine neuere Version.");
        if (!url.StartsWith(RepoUrl + "/releases/download/", StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("Unerwartete Download-Adresse: " + url);

        string file = Path.Combine(Path.GetTempPath(), "BullBox-Update", SetupName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using HttpClient http = CreateClient();
            using HttpResponseMessage response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0, done = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancel))
            await using (FileStream target = File.Create(file))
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
            if (state.Sha256 != null && !Convert.ToHexString(hash.GetHashAndReset()).Equals(state.Sha256, StringComparison.OrdinalIgnoreCase))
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
