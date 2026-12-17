using System;
using System.IO;
using System.Text.Json;

namespace ProcMEN.Services;

public sealed class Settings
{
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 760;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public bool Maximized { get; set; }
    public int SelectedTab { get; set; }
    public bool OnlyBackground { get; set; }
    public bool LightTheme { get; set; }
    public string? StartupSort { get; set; }
    public bool StartupDescending { get; set; }
    public string? ProcessSort { get; set; }
    public bool ProcessDescending { get; set; } = true;
    public bool GroupAutostart { get; set; } = true;
    public int ProcessRefreshSeconds { get; set; } = 3;
}

public static class SettingsService
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ProcMEN");

    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static Settings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Settings();
            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<Settings>(json, Options) ?? new Settings();
        }
        catch
        {
            return new Settings();
        }
    }

    public static void Save(Settings s)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(s, Options));
        }
        catch (Exception ex) { Logger.Error("Сохранение настроек", ex); }
    }
}
