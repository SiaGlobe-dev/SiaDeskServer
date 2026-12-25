/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace SiaDeskServer;

/// Связь с сервером SiaDeskService: состояние, настройки, служба, журнал.
internal static class ServerApi
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static string Base => AppInfo.ServerUrl;

    /// Жив ли сервер.
    public static async Task<bool> PingAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(Base + "/api/health");
            return reply.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// Состояние: версия, порт, подключения, служба, владелец.
    public static async Task<JsonObject?> StatusAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(Base + "/api/status");
            if (!reply.IsSuccessStatusCode) return null;

            var text = await reply.Content.ReadAsStringAsync();
            var node = JsonNode.Parse(text) as JsonObject;

            var dir = node?["exe_dir"]?.ToString();
            if (!string.IsNullOrWhiteSpace(dir)) LastExeDir = dir;

            return node;
        }
        catch
        {
            return null;
        }
    }

    /// Папка сервера из последнего статуса (там лежит его exe и журнал).
    public static string? LastExeDir { get; private set; }

    /// Путь к SiaDeskService.exe: сначала соседняя папка, потом папка из статуса.
    public static string? ServerExePath()
    {
        try
        {
            // Служба, которую скачал сам «хозяин» (подпапка server рядом с программой).
            if (ServerPack.Ready) return ServerPack.Exe;

            var near = Path.GetFullPath(Path.Combine(AppInfo.BaseDir, "..", "SiaDeskService", "SiaDeskService.exe"));
            if (File.Exists(near)) return near;

            if (!string.IsNullOrWhiteSpace(LastExeDir))
            {
                var path = Path.Combine(LastExeDir!, "SiaDeskService.exe");
                if (File.Exists(path)) return path;
            }
        }
        catch { }

        return null;
    }

    /// Действие со службой с правами администратора (будет запрос UAC):
    /// запускаем сам сервер с ключом --service-action.
    public static async Task<string?> ServiceElevatedAsync(string action)
    {
        try
        {
            var exe = ServerExePath();
            if (exe is null) return "не найден SiaDeskService.exe";

            var start = new ProcessStartInfo(exe, "--service-action " + action)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppInfo.BaseDir
            };

            using var process = Process.Start(start);
            if (process is null) return "не удалось запустить сервер с правами администратора";

            await process.WaitForExitAsync();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Сохранить настройки. Возвращает текст ошибки или null.
    public static async Task<string?> SaveConfigAsync(JsonObject body)
    {
        try
        {
            using var reply = await Http.PostAsJsonAsync(Base + "/api/config", body);
            if (reply.IsSuccessStatusCode) return null;

            var text = await reply.Content.ReadAsStringAsync();
            return Short(text, "сервер не принял настройки");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Команда службе: install / uninstall / start / stop.
    /// Остановка — особый случай: служба гасит себя и рвёт связь, не успевая ответить.
    /// Это не ошибка; что она встала, проверяем делом (PingAsync).
    /// Для остальных команд молчание сервера — ОШИБКА, а не «ок»: иначе кнопка
    /// «Запустить службу» на ПК, где служба ещё не работает, ничего не делала и
    /// отчитывалась об успехе (а дальше шёл ложный запуск без прав администратора).
    public static async Task<string?> ServiceAsync(string action)
    {
        try
        {
            var body = new JsonObject { ["action"] = action };
            using var reply = await Http.PostAsJsonAsync(Base + "/api/manage/service", body);
            var text = await reply.Content.ReadAsStringAsync();

            if (reply.IsSuccessStatusCode) return null;
            return Short(text, "ошибка службы");
        }
        catch (HttpRequestException ex)
        {
            return action == "stop" ? null : "сервер службы не отвечает (" + Base + "): " + ex.Message;
        }
        catch (TaskCanceledException ex)
        {
            return action == "stop" ? null : "сервер службы не ответил вовремя (" + Base + "): " + ex.Message;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Сохранить логин/пароль владельца.
    public static async Task<string?> RegisterAsync(string login, string password, string password2, bool change)
    {
        try
        {
            var body = new JsonObject
            {
                ["login"] = login,
                ["password"] = password,
                ["password2"] = password2,
                ["change"] = change
            };

            using var reply = await Http.PostAsJsonAsync(Base + "/api/auth/register", body);
            var text = await reply.Content.ReadAsStringAsync();

            if (reply.IsSuccessStatusCode) return null;
            return Short(text, "не удалось сохранить");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Сбросить регистрацию владельца.
    public static async Task<string?> ResetAsync()
    {
        try
        {
            using var reply = await Http.PostAsync(Base + "/api/auth/reset", null);
            var text = await reply.Content.ReadAsStringAsync();

            if (reply.IsSuccessStatusCode) return null;
            return Short(text, "не удалось сбросить");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Список доверенных устройств (ключи устройств).
    public static async Task<JsonObject?> DevicesAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(Base + "/api/devices");
            if (!reply.IsSuccessStatusCode) return null;
            var text = await reply.Content.ReadAsStringAsync();
            return JsonNode.Parse(text) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    /// Создать ключ устройства. Возвращает (ошибка, ключ, имя).
    public static async Task<(string? Error, string? Key, string? Name)> CreateDeviceAsync(string name)
    {
        try
        {
            var body = new JsonObject { ["name"] = name };
            using var reply = await Http.PostAsJsonAsync(Base + "/api/devices", body);
            var text = await reply.Content.ReadAsStringAsync();
            var node = JsonNode.Parse(text) as JsonObject;
            if (!reply.IsSuccessStatusCode)
                return (Short(text, "не удалось создать ключ"), null, null);

            var key = node?["key"]?.ToString();
            var deviceName = node?["device"]?["name"]?.ToString();
            return (null, key, deviceName);
        }
        catch (Exception ex)
        {
            return (ex.Message, null, null);
        }
    }

    /// Отозвать устройство по DeviceId.
    public static async Task<string?> RevokeDeviceAsync(string id)
    {
        try
        {
            var body = new JsonObject { ["id"] = id };
            using var reply = await Http.PostAsJsonAsync(Base + "/api/devices/revoke", body);
            var text = await reply.Content.ReadAsStringAsync();
            if (reply.IsSuccessStatusCode) return null;
            return Short(text, "не удалось отозвать устройство");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Дополнительные клиенты доступа: логин, статус, разрешённый IP (без паролей).
    public static async Task<JsonObject?> ClientsAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(Base + "/api/auth/clients");
            if (!reply.IsSuccessStatusCode) return null;
            var text = await reply.Content.ReadAsStringAsync();
            return JsonNode.Parse(text) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    /// Добавить (originalLogin пуст) или изменить дополнительного клиента.
    public static async Task<string?> SaveClientAsync(string originalLogin, string login,
        string password, string allowedIp, bool? enabled = null)
    {
        try
        {
            var body = new JsonObject
            {
                ["original_login"] = originalLogin,
                ["login"] = login,
                ["password"] = password,
                ["allowed_ip"] = allowedIp
            };
            if (enabled is not null) body["enabled"] = enabled.Value;

            using var reply = await Http.PostAsJsonAsync(Base + "/api/auth/clients/save", body);
            var text = await reply.Content.ReadAsStringAsync();
            if (reply.IsSuccessStatusCode) return null;
            return Short(text, "не удалось сохранить клиента");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public static async Task<string?> DeleteClientAsync(string login)
    {
        try
        {
            using var reply = await Http.PostAsJsonAsync(Base + "/api/auth/clients/delete",
                new JsonObject { ["login"] = login });
            var text = await reply.Content.ReadAsStringAsync();
            if (reply.IsSuccessStatusCode) return null;
            return Short(text, "не удалось удалить клиента");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// Последние строки журнала сервера.
    public static async Task<string> LogAsync(int lines)
    {
        try
        {
            using var reply = await Http.GetAsync(Base + "/api/log?lines=" + lines);
            if (!reply.IsSuccessStatusCode) return "нет журнала: " + (int)reply.StatusCode;

            return await reply.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            return "нет связи с сервером: " + ex.Message;
        }
    }

    /// Остановить сервер (нужно, чтобы применить смену порта).
    public static async Task ShutdownAsync()
    {
        try { await Http.PostAsync(Base + "/api/manage/shutdown", null); }
        catch { }
    }

    /// Достать поле ошибки из ответа сервера.
    private static string Short(string json, string fallback)
    {
        try
        {
            var node = JsonNode.Parse(json);
            var error = node?["error"]?.ToString();
            if (!string.IsNullOrWhiteSpace(error)) return error;
        }
        catch { }

        return json.Length > 160 ? json[..160] : (string.IsNullOrWhiteSpace(json) ? fallback : json);
    }
}
