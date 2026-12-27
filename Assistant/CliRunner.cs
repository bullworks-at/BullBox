using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BullBox.Assistant;

/// <summary>
/// Startet ein KI-Kommandozeilenprogramm unsichtbar in einem leeren Ordner.
/// Die Anfrage geht über die Standardeingabe, damit Sonderzeichen nie als Befehl gelesen werden.
/// </summary>
public static class CliRunner
{
    public static async Task<string> RunAsync(string exe, string args, string prompt, string name,
        IEnumerable<string> hiddenVariables, CancellationToken ct)
    {
        string workDir = Path.Combine(Path.GetTempPath(), "BullBox-KI");
        Directory.CreateDirectory(workDir);

        bool batch = !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo
        {
            FileName = batch ? "cmd.exe" : exe,
            Arguments = batch ? $"/d /s /c \"\"{exe}\" {args}\"" : args,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string variable in hiddenVariables) info.Environment.Remove(variable);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new AssistantException(name + " ließ sich nicht starten: " + e.Message);
        }

        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.StandardInput.WriteAsync(prompt);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Das Programm hat sich vorzeitig beendet; der Grund steht in der Ausgabe.
            }
            await process.WaitForExitAsync(timeout.Token);

            string text = (await output).Trim(), problem = (await error).Trim();
            if (process.ExitCode != 0 || text.Length == 0)
                throw new AssistantException(name + " meldet: " +
                    (problem.Length > 0 ? problem : text.Length > 0 ? text : "keine Antwort"));
            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AssistantException(name + " hat nach drei Minuten nicht geantwortet.");
        }
        finally
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
    }

    /// <summary>Sucht "name" als .exe, .cmd oder .bat, zuerst in den bevorzugten Ordnern, dann im PATH.</summary>
    public static string? Find(string name, IEnumerable<string> preferred, Func<string, bool>? skip = null)
    {
        var folders = new List<string>(preferred);
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            folders.Add(entry.Trim().Trim('"'));

        foreach (string folder in folders)
        {
            if (!Path.IsPathFullyQualified(folder) || skip?.Invoke(folder) == true) continue;
            foreach (string extension in new[] { ".exe", ".cmd", ".bat" })
            {
                string candidate = Path.Combine(folder, name + extension);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }
}
