using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BullBox.Assistant;

/// <summary>
/// Claude über das installierte Claude Code. Angemeldet ist der Benutzer dort selbst, BullBox sieht keine Zugangsdaten.
/// Alle Werkzeuge sind abgeschaltet, Claude kann also nur antworten.
/// </summary>
public sealed class ClaudeClient
{
    private const string Args =
        "-p --output-format text --tools \"\" --strict-mcp-config --safe-mode --no-session-persistence " +
        "--system-prompt \"Du hilfst beim Anpassen einer Laser-Kiste. Antworte nur mit dem verlangten JSON-Objekt.\"";

    // Ein gesetzter API-Schlüssel hätte Vorrang vor dem Abo und würde nach Verbrauch abgerechnet.
    private static readonly string[] ApiVariables = { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN" };

    private readonly string _model;

    public ClaudeClient(string model) => _model = model.Trim();

    public async Task<string> AskAsync(string prompt, CancellationToken ct)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string exe = CliRunner.Find("claude", new[] { Path.Combine(home, ".local", "bin") }, IsDesktopApp)
            ?? throw new AssistantException(
                "Claude Code wurde nicht gefunden (Claude Desktop allein reicht nicht). Installiere es mit " +
                "\"winget install Anthropic.ClaudeCode\", melde dich mit \"claude auth login\" an und starte BullBox neu.");
        if (_model.Length > 0 && !Regex.IsMatch(_model, @"^[A-Za-z0-9._-]+$"))
            throw new AssistantException("Der Modellname in den Voreinstellungen enthält ungültige Zeichen.");

        string args = _model.Length > 0 ? Args + " --model " + _model : Args;
        try
        {
            return await CliRunner.RunAsync(exe, args, prompt, "Claude", ApiVariables, ct);
        }
        catch (AssistantException e) when (e.Message.Contains("/login", StringComparison.OrdinalIgnoreCase))
        {
            throw new AssistantException("Claude Code ist nicht angemeldet. Gib in einem Terminal \"claude auth login\" ein und sende noch einmal.");
        }
    }

    /// <summary>Claude Desktop heißt ebenfalls claude.exe, beantwortet aber keine Anfragen.</summary>
    private static bool IsDesktopApp(string folder) =>
        folder.Contains("AnthropicClaude", StringComparison.OrdinalIgnoreCase) ||
        folder.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase);
}
