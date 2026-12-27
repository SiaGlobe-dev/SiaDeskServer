/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaDeskServer.Ui;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Settings;

namespace SiaDeskServer;

/// <summary>
/// Одноразовый перенос прикладных legacy-настроек SiaDeskServer в единое состояние ядра.
/// Канонический владелец — ui.json (sia.ui.state/1); config.json остаётся доменным конфигом.
/// </summary>
internal static class UiMigration
{
    public static bool IsCanonicalState(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty("schema", out var schema)
                   && schema.ValueKind == JsonValueKind.String
                   && schema.GetString() == SiaUiState.CurrentSchema;
        }
        catch
        {
            return false;
        }
    }

    public static void Apply(SiaUiRuntime runtime, bool wasCanonical)
    {
        // Prefixed-ключи config.json не понимает SiaUiStateStore.ReadLegacy().
        // Поэтому старые выборы темы/языка переносим сами и только при первичной миграции.
        if (!wasCanonical)
        {
            string theme = UiPreferences.ReadString("ui_theme", "").Trim();
            if (theme.Length > 0 && runtime.Descriptor.Themes.Ordered.Contains(theme, StringComparer.Ordinal))
                runtime.SetTheme(theme);

            string language = UiPreferences.ReadString("ui_language", "").Trim().ToLowerInvariant();
            if (language.Length > 0 && runtime.Descriptor.Languages.Ordered.Contains(language, StringComparer.Ordinal))
                runtime.SetLanguage(language);
        }

        // Опцию ядро не берёт из show_instance_id: строка "false" старого config.json
        // должна стать bool-опцией даже тогда, когда ядро уже перезаписало ui.json.
        if (!runtime.State.Options.TryGetPropertyValue("showInstanceId", out var existing) || existing is null)
        {
            string legacy = UiPreferences.ReadString("show_instance_id", "true").Trim();
            bool visible = !legacy.Equals("false", StringComparison.OrdinalIgnoreCase);
            runtime.SetOptionValue("showInstanceId", JsonValue.Create(visible));
        }
    }
}
