/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaGlobe.UI.Kit;

namespace SiaDeskServer.Ui;

/// <summary>
/// Совместимый фасад старой настройки showInstanceId. Каноническое значение теперь
/// живёт в State.Options ядра (ui.json), а строковый ключ config.json остаётся только
/// fallback-зеркалом для прежних версий и для чтения при первичной миграции.
/// </summary>
internal static class UiPreferences
{
    private static readonly object Gate = new();
    private static SiaUiRuntime? _runtime;
    public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "config.json");

    // Оставлено для совместимости внешних подписчиков; ID-полоса ядра слушает runtime.Changed.
    public static event Action? ShowInstanceIdChanged;

    public static void Bind(SiaUiRuntime runtime)
    {
        if (ReferenceEquals(_runtime, runtime)) return;
        if (_runtime is not null) _runtime.Changed -= OnRuntimeChanged;
        _runtime = runtime;
        _runtime.Changed += OnRuntimeChanged;
        MirrorLegacyValue();
    }

    private static void OnRuntimeChanged()
    {
        MirrorLegacyValue();
        ShowInstanceIdChanged?.Invoke();
    }

    /// <summary>Старое строковое зеркало обновляется и при смене галочки из ядрового окна.</summary>
    private static void MirrorLegacyValue()
    {
        var runtime = _runtime;
        if (runtime?.GetOptionValue("showInstanceId") is not JsonValue value
            || !value.TryGetValue<bool>(out bool saved)) return;
        string text = saved ? "true" : "false";
        if (!string.Equals(ReadString("show_instance_id", ""), text, StringComparison.OrdinalIgnoreCase))
            Save("show_instance_id", text);
    }

    /// <summary>Показывать ли тонкую полосу ID экземпляра. Default — true, как в манифесте.</summary>
    public static bool ShowInstanceId
    {
        get
        {
            var runtime = _runtime ?? SiaUiBootstrap.Current;
            if (runtime is not null
                && runtime.GetOptionValue("showInstanceId") is JsonValue value
                && value.TryGetValue<bool>(out bool saved))
                return saved;

            return !string.Equals(ReadString("show_instance_id", "true"), "false", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void SetShowInstanceId(bool show)
    {
        var runtime = _runtime ?? SiaUiBootstrap.Current;
        if (runtime is not null)
        {
            runtime.SetOptionValue("showInstanceId", JsonValue.Create(show));
            // Совместимость со старыми сборками/API, которые ещё читают config.json.
            Save("show_instance_id", show ? "true" : "false");
        }
        else
        {
            Save("show_instance_id", show ? "true" : "false");
            ShowInstanceIdChanged?.Invoke();
        }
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
