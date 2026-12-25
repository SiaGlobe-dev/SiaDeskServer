/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text.Json.Nodes;

namespace SiaDeskServer;

/// Сведения о программе и её настройках (config.json рядом с exe).
internal static class AppInfo
{
    public const string Name = "SiaDeskServer";

    /// Уникальный ID ЭТОГО запущенного экземпляра: <UnixTime>-<GUID>.
    /// Генерируется в памяти при старте процесса и не сохраняется между запусками.
    public static string InstanceId { get; } = NewId();

    public static string NewId() =>
        DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString() + "-" +
        Guid.NewGuid().ToString("D").ToLowerInvariant();

    private static JsonObject? _cfg;
    private static string _baseDir = AppContext.BaseDirectory;

    /// Папка программы (куда положили exe).
    public static string BaseDir => _baseDir;

    /// Порт собственного API этой программы (для проверок и снимков).
    public static int Port => Int("port", 48960);

    /// Порт сервера SiaDeskService, которым управляем.
    public static int ServerPort => Int("server_port", 48803);

    public static string ServerUrl => "http://127.0.0.1:" + ServerPort;

    /// Тип сборки: решает компилятор, а не config.json.
    public static string Build =>
#if DEBUG
        "debug";
#else
        "release";
#endif

    /// Версия из своего exe (ProductVersion), а не из config.json.
    /// Хвост «+Debug»/«+Release» отбрасываем: режим показываем отдельно.
    public static string Version
    {
        get
        {
            try
            {
                var exe = Path.Combine(_baseDir, "SiaDeskServer.exe");
                if (File.Exists(exe))
                {
                    var text = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
                    var plus = text.IndexOf('+');
                    if (plus > 0) text = text.Substring(0, plus);
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
            catch { }

            return Str("version", "0.0.0");
        }
    }

    /// Номер сервера — уникальный код этой установки: UNIX-время и GUID.
    /// Хранится в config.json в поле book_number и больше никогда не меняется.
    public static string BookNumber { get; private set; } = "";

    /// Проверить номер при запуске: нет или испорчен — создать и записать в config.json.
    /// Возвращает номер, который теперь лежит в конфиге.
    public static string EnsureBookNumber()
    {
        var existing = Str("book_number", "").Trim();

        if (IsBookNumber(existing))
        {
            BookNumber = existing;
            return BookNumber;
        }

        BookNumber = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString() + "-" +
                     Guid.NewGuid().ToString("D").ToLowerInvariant();

        var cfg = Cfg;
        cfg["book_number"] = BookNumber;

        try
        {
            var options = new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };

            File.WriteAllText(Path.Combine(_baseDir, "config.json"), cfg.ToJsonString(options));
        }
        catch { }

        Log("номер сервера: создан " + BookNumber);
        return BookNumber;
    }

    /// Похоже ли на настоящий номер: «число-GUID».
    private static bool IsBookNumber(string text)
    {
        if (text.Length < 12) return false;

        var dash = text.IndexOf('-');
        if (dash < 9) return false;

        for (var i = 0; i < dash; i++)
            if (!char.IsDigit(text[i])) return false;

        return text.Length - dash > 8;
    }

    /// Записать строку в журнал программы (template.log рядом с exe).
    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(_baseDir, "template.log"),
                "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
        }
        catch { }
    }

    /// Адрес магазина: из config.json, иначе по режиму сборки (debug — локальная сеть, release — сайт).
    public static string Store =>
        Str("store", Build == "debug" ? "http://192.168.100.128" : "https://siaplc.ru");

    /// Когда собран exe — по времени файла рядом с программой.
    public static string BuildTime
    {
        get
        {
            try
            {
                var exe = Path.Combine(_baseDir, "SiaDeskServer.exe");
                if (File.Exists(exe))
                    return File.GetLastWriteTime(exe).ToString("dd.MM.yyyy HH:mm");
            }
            catch { }

            return "—";
        }
    }

    private static JsonObject Cfg
    {
        get
        {
            if (_cfg is not null) return _cfg;

            try
            {
                var file = Path.Combine(_baseDir, "config.json");
                if (File.Exists(file))
                    _cfg = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            }
            catch { }

            return _cfg ??= new JsonObject();
        }
    }

    private static int Int(string key, int fallback)
    {
        try
        {
            var node = Cfg[key];
            if (node is not null && int.TryParse(node.ToString(), out var value) && value > 0)
                return value;
        }
        catch { }

        return fallback;
    }

    private static string Str(string key, string fallback)
    {
        try
        {
            var node = Cfg[key];
            if (node is not null && !string.IsNullOrWhiteSpace(node.ToString()))
                return node.ToString();
        }
        catch { }

        return fallback;
    }
}
