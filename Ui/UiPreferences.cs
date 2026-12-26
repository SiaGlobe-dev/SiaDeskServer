/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaDeskServer.Ui;

/// <summary>
/// Безопасное дополнение существующего config.json настройками стандартной оболочки.
/// Старые поля SiaDeskClient (подключения, квадраты, плитки, порт) сохраняются как есть.
/// </summary>
internal static class UiPreferences
{
    private static readonly object Gate = new();
    public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "config.json");
    public static event Action? ShowInstanceIdChanged;

    /// <summary>Показывать ли тонкую полосу с ID экземпляра под шапкой. По умолчанию да.</summary>
    public static bool ShowInstanceId =>
        !string.Equals(ReadString("show_instance_id", "true"), "false", StringComparison.OrdinalIgnoreCase);

    public static void SetShowInstanceId(bool show)
    {
        Save("show_instance_id", show ? "true" : "false");
        ShowInstanceIdChanged?.Invoke();
    }

    public static string ReadString(string key, string fallback)
    {
        try
        {
            lock (Gate)
            {
                if (!File.Exists(ConfigPath)) return fallback;
                using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath, Encoding.UTF8));
                return doc.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? fallback : fallback;
            }
        }
        catch { return fallback; }
    }

    public static void Save(string key, string value)
    {
        try
        {
            lock (Gate)
            {
                JsonObject root;
                try
                {
                    root = File.Exists(ConfigPath)
                        && JsonNode.Parse(File.ReadAllText(ConfigPath, Encoding.UTF8)) is JsonObject existing
                        ? existing : new JsonObject();
                }
                catch { root = new JsonObject(); }
                root[key] = value;
                File.WriteAllText(ConfigPath, root.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }), new UTF8Encoding(false));
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"config.json: {key} не сохранён: {error.Message}");
        }
    }
}
