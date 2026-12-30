using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bullworks.Design;

namespace BullBox.Core;

public enum DimensionMode { Inner, Outer, Both }

public sealed class AppSettings
{
    /// <summary>Die gerade bearbeitete Box. Gespeichert wird sie nur als Entwurf, siehe DesignFile.</summary>
    [JsonIgnore] public BoxSettings Box { get; set; } = new();

    /// <summary>Voreinstellungen für neue Boxen.</summary>
    [JsonPropertyName("Box")] public BoxSettings Defaults { get; set; } = new();

    /// <summary>Zuletzt gespeicherte oder geöffnete Entwürfe, der neueste zuerst.</summary>
    public List<string> Recent { get; set; } = new();
    public string ClaudeModel { get; set; } = "";
    public AppTheme Theme { get; set; } = AppTheme.System;
    public double PanelWidth { get; set; } = 370;
    public ChatLayout Chat { get; set; } = new();
    public ChatLayout Details { get; set; } = DefaultDetails();

    public static ChatLayout DefaultDetails() => new() { Place = ChatPlace.Bottom, DockedHeight = 270 };

    public bool ShowDimensions { get; set; }
    public DimensionMode Dimensions { get; set; } = DimensionMode.Both;
    public UpdateState Update { get; set; } = new();
}

/// <summary>Voreinstellungen unter %AppData%\BullBox\settings.json. Zugangsdaten werden nicht gespeichert.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BullBox", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                if (loaded?.Defaults != null)
                {
                    if (loaded.Defaults.Validate() != null) loaded.Defaults = new BoxSettings();
                    loaded.Box = loaded.Defaults.Clone();
                    if (loaded.Chat?.IsValid() != true) loaded.Chat = new ChatLayout();
                    if (loaded.Details?.IsValid() != true) loaded.Details = AppSettings.DefaultDetails();
                    if (!(loaded.PanelWidth >= 370 && loaded.PanelWidth <= 480)) loaded.PanelWidth = 370;
                    loaded.Recent ??= new List<string>();
                    loaded.ClaudeModel ??= "";
                    loaded.Update ??= new UpdateState();
                    return loaded;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unlesbare Datei: mit Standardwerten weiterarbeiten
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Speichern ist nicht lebenswichtig
        }
    }
}
