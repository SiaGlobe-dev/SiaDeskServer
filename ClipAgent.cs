/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaDeskServer;

/// Агент буфера у Хозяина: забирает пакеты у службы и раскладывает их на диск,
/// чтобы ClipboardHost мог отдать их в момент вставки. И наоборот — умеет
/// отправить то, что человек скопировал на этом ПК, в сторону клиента.
internal static class ClipAgent
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private static readonly HashSet<string> Handled = new();

    public static Action<string>? Line { get; set; }

    private static void Log(string text) => Line?.Invoke(text);

    private static long _lastSendTicks;
    private static int _sendingMy;
    private static volatile bool _autoSend = true;

    /// Диагностика локального контура: временно выключить автоотправку на этой стороне.
    public static bool SetAutoSend(bool on)
    {
        _autoSend = on;
        Log("буфер: автоотправка паспортов " + (on ? "включена" : "выключена"));
        return on;
    }

    /// Буфер хозяина поменялся — отправляем клиенту (авто-синхронизация в обе стороны).
    private static void OnClipboardChanged()
    {
        if (!_autoSend) return;
        // Своя вставка (метка SiaDesk) — не отправляем обратно (петля).
        if (WindowsClipboard.HasMarker()) return;

        // Одно копирование даёт несколько уведомлений подряд — берём первое.
        var now = Environment.TickCount64;
        if (now - _lastSendTicks < 600) return;
        _lastSendTicks = now;

        if (Interlocked.CompareExchange(ref _sendingMy, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await SendMyClipboardAsync();
                Log("буфер: отправлено клиенту — " + result);
            }
            catch (Exception ex)
            {
                Log("буфер: отправка клиенту — " + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _sendingMy, 0);
            }
        });
    }

    /// Папка, куда раскладываем полученное.
    /// Папка обмена: своя у пользователя, а не системный TEMP
    /// Папка обмена: рядом с программой. Так она одна и та же и у обычного
    /// запуска, и у запуска с правами администратора (там TEMP — C:\Windows\Temp).
    public static string Root
    {
        get
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Clip");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
    public static void Start()
    {
        ClipboardHost.Log = Log;
        PassportStage1.Log = Log;
        PassportStage2.Log = Log;

        // Подмены «в буфере паспорт, файлы потом» больше нет: в буфер попадают
        // НАСТОЯЩИЕ файлы, когда они уже скачаны. Вставка — обычная вставка
        // Windows: один файл вместо пакета больше не получится.
        ClipboardHost.Placeholder = _ => "";

        ClipboardHost.Start();

        ClipboardHost.ClipboardChanged += OnClipboardChanged;

        // Представляемся службе: роль «сервер» и номер узла. Без этого
        // в паспорте некому было бы подставить получателя.
        _ = Task.Run(AnnounceAsync);

        // Опрос — отдельным фоновым циклом, а не таймером окна: когда окно
        // спрятано в трей, таймер окна не тикает, и пакеты «зависают».
        _ = Task.Run(async () =>
        {
            while (true)
            {
                // Нет службы — обмениваться буфером не с кем и нечего опрашивать:
                // молчим и пишем в журнал ОДИН раз, а не каждые две секунды.
                if (!await ServerApi.PingAsync())
                {
                    if (!_offlineReported)
                    {
                        _offlineReported = true;
                        Log("буфер: служба не отвечает — опрос приостановлен до её запуска");
                    }

                    await Task.Delay(5000);
                    continue;
                }

                if (_offlineReported)
                {
                    _offlineReported = false;
                    Log("буфер: служба на связи — опрос возобновлён");
                }

                try { await PollAsync(); }
                catch (Exception ex)
                {
                    if (!_offlineReported)
                    {
                        _offlineReported = true;
                        Log("буфер: опрос — " + ex.Message + " (повторю, когда служба ответит)");
                    }
                }

                // Этап 2: отдать исходники по просьбе получателя после вставки.
                try { await PassportStage2.PollRequestsAsync(); }
                catch (Exception ex) { Log("этап2: опрос отправителя — " + ex.Message); }

                // Раз в минуту напоминаем, кто мы: служба могла перезапуститься.
                if (++_announceTicks % 30 == 0) await AnnounceAsync();

                await Task.Delay(2000);
            }
        });
    }

    /// «Я сервер, мой номер узла такой-то». По этой записи служба подставляет
    /// номер получателя в паспорт копирования.
    public static async Task AnnounceAsync()
    {
        try
        {
            using var reply = await Http.PostAsync(ServerApi.Base + "/api/node/announce",
                JsonBody(new JsonObject
                {
                    ["role"] = "server",
                    ["node"] = AppInfo.BookNumber,
                    ["pc"] = Environment.MachineName
                }));

            if (reply.IsSuccessStatusCode)
                Log("буфер: служба знает наш номер: " + AppInfo.BookNumber);
        }
        catch (Exception ex)
        {
            Log("буфер: представиться службе — " + ex.Message);
        }
    }

    /// Служба снова работает (её запустили кнопкой) — опрашиваем сразу,
    /// не дожидаясь пятисекундной паузы.
    public static void Resume()
    {
        _offlineReported = false;
        _ = Task.Run(PollAsync);
    }

    /// Этап 1: опросить единственный активный слот службы. Байты файлов не качаются.
    public static Task PollAsync() => PassportStage1.PollAsync();

    /// Один раз сказали «служба не отвечает» — дальше молчим до её появления.
    private static bool _offlineReported;

    /// Счётчик опросов: раз в минуту напоминаем службе свой номер узла.
    private static int _announceTicks;

    // ------------------------------ приём ------------------------------

    /// Проверить, не пришёл ли пакет от клиента.
    private static async Task PollLegacyAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/clipboard/pending?for=gui");
            if (!reply.IsSuccessStatusCode) return;

            var text = await reply.Content.ReadAsStringAsync();
            var node = JsonNode.Parse(text) as JsonObject;
            if (node?["packets"] is not JsonArray packets) return;

            foreach (var entry in packets)
            {
                if (entry is not JsonObject packet) continue;

                var id = packet["id"]?.ToString() ?? "";
                if (id.Length == 0 || Handled.Contains(id)) continue;

                var manifest = packet["manifest"] as JsonObject;
                if (manifest is null) continue;

                var state = packet["state"]?.ToString() ?? "";

                // Пакет только объявлен: пришёл ПАСПОРТ. Данных ещё нет — в буфер
                // ничего не кладём и вставку не предлагаем, иначе человек вставит
                // половину пакета. Ждём состояние ready.
                if (state == "declared")
                {
                    lock (_manifests) _manifests[id] = manifest;

                    if (_declared.Add(id))
                    {
                        // ЭТАП 1: получили паспорт — записали его файлом и молчим.
                        // Ничего не качаем и в буфер не кладём: это следующий этап.
                        var inFile = "";

                        try
                        {
                            var dir = Path.Combine(AppContext.BaseDirectory, "Clipboard", "in", id);
                            Directory.CreateDirectory(dir);

                            inFile = Path.Combine(dir, "passport.json");
                            var inText = manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions
                            {
                                WriteIndented = true,
                                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            });

                            File.WriteAllText(inFile, inText);
                            // PASSPORT.JSON в корне — последний ПРИНЯТЫЙ паспорт.
                            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "PASSPORT.JSON"), inText);
                        }
                        catch (Exception ex)
                        {
                            Log("буфер: паспорт не записан — " + ex.Message);
                        }

                        Log("буфер: паспорт получен — " + Describe(manifest) +
                            (inFile.Length > 0 ? " · " + inFile : ""));
                    }

                    continue;
                }

                if (state != "ready") continue;

                await AcceptAsync(id, manifest);
                Handled.Add(id);
            }
        }
        catch
        {
            // Тихо: об ошибке обмена пишет фоновый цикл — один раз на период
            // «служба не отвечает», а не каждые две секунды.
        }
    }

    /// Забрать пакет: скачать ресурсы, разложить по путям и предложить буферу.
    private static readonly HashSet<string> _declared = new();

    /// Кто кому копирует — одной строкой для журнала.
    private static string Describe(JsonObject manifest)
    {
        static string Side(JsonObject? side, string fallback)
        {
            if (side is null) return fallback;

            var role = side["role"]?.ToString() ?? fallback;
            var pc = side["pc"]?.ToString() ?? "";

            return pc.Length > 0 ? role + " «" + pc + "»" : role;
        }

        var files = manifest["data"]?["files"] as JsonObject;
        var count = Num(files?["total_files"]);
        var folders = Num(files?["total_folders"]);
        var bytes = Num(files?["total_bytes"]);

        return Side(manifest["from"] as JsonObject, "клиент") + " → " +
               Side(manifest["to"] as JsonObject, "сервер") +
               " · файлов " + count + ", папок " + folders + ", " + Mb(bytes);
    }

    private static string Mb(long bytes) => (bytes / 1024.0 / 1024.0).ToString("0.0") + " МБ";

    /// Счётчики обхода папки: сколько уже элементов, файлов, папок и байт.
    private readonly record struct PassportCounts(int Index, int Files, int Folders, long Bytes);

    /// Обход папки для паспорта: в items — файлы и ТОЛЬКО пустые папки.
    /// Все папки при этом считаются в total_folders: человеку нужен честный итог.
    /// Непустые папки отдельными элементами не идут — они возникают из путей файлов.
    private static PassportCounts WalkForPassport(string folder, string rel, JsonArray items,
        PassportCounts acc, Dictionary<string, string> sources)
    {
        string[] dirs;
        string[] here;

        try
        {
            dirs = Directory.GetDirectories(folder);
            here = Directory.GetFiles(folder);
        }
        catch
        {
            return acc;
        }

        acc = acc with { Folders = acc.Folders + dirs.Length };

        if (dirs.Length == 0 && here.Length == 0)
        {
            var emptyIndex = acc.Index + 1;

            items.Add(new JsonObject
            {
                ["res_id"] = "res_f_" + emptyIndex.ToString("000"),
                ["type"] = "folder",
                ["path"] = rel,
                ["name"] = Path.GetFileName(rel),
                ["size"] = 0,
                ["empty"] = true
            });

            return acc with { Index = emptyIndex };
        }

        foreach (var file in here)
        {
            FileInfo info;

            try { info = new FileInfo(file); }
            catch { continue; }

            var fileIndex = acc.Index + 1;
            var resId = "res_f_" + fileIndex.ToString("000");

            items.Add(new JsonObject
            {
                ["res_id"] = resId,
                ["type"] = "file",
                ["path"] = rel + "\\" + info.Name,
                ["name"] = info.Name,
                ["size"] = info.Length,
                ["sha256"] = Hash(file)
            });
            sources[resId] = file;

            acc = acc with { Index = fileIndex, Files = acc.Files + 1, Bytes = acc.Bytes + info.Length };
        }

        foreach (var dir in dirs)
            acc = WalkForPassport(dir, rel + "\\" + Path.GetFileName(dir), items, acc, sources);

        return acc;
    }

    /// Число из документа без падения на типе: в JSON «5» бывает и int, и long.
    /// GetValue<long>() на int бросает исключение — из-за этого пакет не читался.
    private static long Num(JsonNode? node)
    {
        try
        {
            if (node is not JsonValue value) return 0;

            if (value.TryGetValue<long>(out var big)) return big;
            if (value.TryGetValue<int>(out var small)) return small;
            if (value.TryGetValue<double>(out var real)) return (long)real;
        }
        catch
        {
            // Не числовое поле — считаем нулём.
        }

        return 0;
    }

    /// Объявленные пакеты, по которым ещё не просили данные.
    private static readonly Dictionary<string, JsonObject> _waiting = new();

    /// Человек собирается вставлять (правый клик) — просим клиента прислать данные.
    public static void OnPasteIntent()
    {
        List<(string Id, JsonObject Manifest)> list;

        lock (_waiting)
        {
            if (_waiting.Count == 0) return;

            list = _waiting.Select(pair => (pair.Key, pair.Value)).ToList();
        }

        foreach (var (id, manifest) in list)
        {
            Log("буфер: просим клиента прислать данные (пакет " + id + ")");
            _ = AskClientAsync(id, manifest);

            lock (_waiting) _waiting.Remove(id);
        }
    }

    /// Попросить клиента отдать элементы пакета.
    private static async Task AskClientAsync(string id, JsonObject manifest)
    {
        try
        {
            var items = manifest["data"]?["files"]?["items"] as JsonArray;
            if (items is null) return;

            foreach (var entry in items)
            {
                if (entry is not JsonObject item) continue;

                // Папки данных не имеют: их создаёт получатель по путям файлов.
                if (item["type"]?.ToString() == "folder") continue;

                var resId = item["res_id"]?.ToString() ?? "";
                if (resId.Length == 0) continue;

                using var reply = await Http.PostAsync(ServerApi.Base + "/api/clipboard/request",
                    new StringContent(new JsonObject { ["packet"] = id, ["res_id"] = resId }.ToJsonString(),
                        System.Text.Encoding.UTF8, "application/json"));

                if (!reply.IsSuccessStatusCode)
                    Log("буфер: просьба не ушла — " + await reply.Content.ReadAsStringAsync());
            }
        }
        catch (Exception ex)
        {
            Log("буфер: просьба клиенту — " + ex.Message);
        }
    }

    private static async Task AcceptAsync(string id, JsonObject manifest)
    {
        // Защита от петли: если пришёл наш же JSON (client прочитал буфер, который
        // положили мы), второй раз его не раскладываем и не кладём в буфер.
        var asText = "";
        if (manifest["data"]?["text"]?["variants"] is JsonArray loopVariants && loopVariants.Count > 0)
            asText = loopVariants[0]?["value"]?.ToString() ?? "";

        if (asText.Contains("sia.clipboard/1", StringComparison.Ordinal) && asText.Contains("\"data\"", StringComparison.Ordinal))
        {
            Log("буфер: пакет " + id + " содержит наш же JSON — пропускаем (петля)");
            await StateAsync(id, "failed", "наш же JSON");
            return;
        }

        var dir = Path.Combine(Root, id);
        Directory.CreateDirectory(dir);

        var files = new List<string>();
        var text = "";

        var data = manifest["data"] as JsonObject;

        // Текст берём прямо из манифеста.
        if (data?["text"] is JsonObject textNode)
        {
            var active = textNode["active_format"]?.ToString() ?? "text/plain";
            if (textNode["variants"] is JsonArray variants)
            {
                foreach (var variant in variants)
                {
                    if (variant is not JsonObject v) continue;
                    if (v["format"]?.ToString() == active) text = v["value"]?.ToString() ?? "";
                }
            }

            if (text.Length == 0 && textNode["value"] is not null) text = textNode["value"]!.ToString();
        }

        // Файлы и папки. В пакете плоский список: каждый файл со своим путём,
        // папка — отдельным элементом только если она пустая. Никаких ZIP.
        var got = 0;
        var bytes = 0L;
        var problems = new List<string>();

        // Верхние элементы для буфера: папка целиком или файл верхнего уровня.
        var top = new List<string>();

        if (data?["files"] is JsonObject filesNode && filesNode["items"] is JsonArray items)
        {
            foreach (var entry in items)
            {
                if (entry is not JsonObject item) continue;

                var type = item["type"]?.ToString() ?? "file";
                var name = item["name"]?.ToString() ?? "";
                var path = item["path"]?.ToString() ?? name;
                var resId = item["res_id"]?.ToString() ?? "";
                var size = Num(item["size"]);
                var sha = (item["sha256"]?.ToString() ?? "").ToLowerInvariant();

                var target = SafePath(dir, path);
                if (target is null)
                {
                    problems.Add("путь недопустим: " + path);
                    Log("буфер: путь недопустим: " + path);
                    continue;
                }

                // Пустая папка: данных нет — просто создаём её на месте.
                if (item["empty"] is JsonNode marker && marker.GetValue<bool>())
                {
                    Directory.CreateDirectory(target);
                    Log("буфер: создана пустая папка — " + name);
                    continue;
                }

                var payload = await DownloadAsync(id, resId);
                if (payload is null)
                {
                    problems.Add("не скачался: " + path);
                    Log("буфер: не скачался " + path);
                    continue;
                }

                if (type == "folder")
                {
                    // Пришёл архив папки — распаковываем рядом.
                    Directory.CreateDirectory(target);

                    var zip = target + ".zip";
                    await File.WriteAllBytesAsync(zip, payload);

                    try
                    {
                        System.IO.Compression.ZipFile.ExtractToDirectory(zip, Path.GetDirectoryName(target)!, true);
                    }
                    catch (Exception ex)
                    {
                        problems.Add(path + ": архив не распаковался (" + ex.Message + ")");
                        Log("буфер: " + path + " — архив не распаковался (" + ex.Message + ")");
                        continue;
                    }
                    finally
                    {
                        try { File.Delete(zip); } catch { }
                    }

                    TopAdd(top, dir, path);
                }
                else
                {
                    if (size > 0 && payload.LongLength != size)
                    {
                        problems.Add(path + ": размер не совпал");
                        Log("буфер: " + path + " — размер не совпал");
                        continue;
                    }

                    if (sha.Length == 64)
                    {
                        var real = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
                        if (real != sha)
                        {
                            problems.Add(path + ": хеш не совпал");
                            Log("буфер: " + path + " — хеш не совпал");
                            continue;
                        }
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await File.WriteAllBytesAsync(target, payload);

                    TopAdd(top, dir, path);
                }

                got++;
                bytes += payload.LongLength;
            }
        }
        // Картинку тоже забираем, но в буфер кладём как PNG.
        byte[]? png = null;
        if (data?["image"] is JsonObject image)
        {
            var resId = image["res_id"]?.ToString() ?? "";
            if (resId.Length > 0) png = await DownloadAsync(id, resId);
        }

        Log("буфер: принято файлов " + got + ", всего " + (bytes / 1024) + " КБ" +
            (problems.Count > 0 ? " · с ошибками: " + string.Join("; ", problems.Take(5)) : ""));

        if (problems.Count > 0)
            await StateAsync(id, "failed", string.Join("; ", problems.Take(5)));

        // ТЕКСТ: если в пакете только текст — кладём в буфер сам текст,
        // чтобы человек просто нажал Ctrl+V и вставил его.
        var formats = manifest["formats"] as JsonArray;

        if (text.Length > 0 && (formats is null || !formats.Any(f => f?.ToString() == "files")))
        {
            ClipboardHost.PutText(text);
            await StateAsync(id, "offered", "");

            Log("буфер: текст (" + text.Length + " знаков) положен в буфер");
            return;
        }
        // Паспорт пакета — файлом в папке обмена, чтобы его можно было открыть
        // глазами. В буфер он НЕ попадает: вставлять надо файлы, а не описание.
        var json = manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        try { File.WriteAllText(Path.Combine(dir, "passport.json"), json); }
        catch { }

        // В буфере — настоящие файлы, уже лежащие на диске: вставка обычная.
        ClipboardHost.Offer(id, top, "", png);
        await StateAsync(id, "offered", "");
        Log("буфер: " + Describe(manifest) + " · в буфере " + top.Count + " элем., можно вставлять");
    }

    /// Верхний элемент копирования (первый отрезок пути) — его и кладём в буфер,
    /// чтобы «Вставить» дало папку и файлы с настоящими именами.
    private static void TopAdd(List<string> top, string root, string relative)
    {
        try
        {
            var first = relative.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (first.Length == 0) return;

            var full = Path.Combine(root, first[0]);
            if (!top.Contains(full)) top.Add(full);
        }
        catch { }
    }

    private static async Task<byte[]?> DownloadAsync(string packet, string resId)
    {
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/clipboard/res?packet=" + Uri.EscapeDataString(packet) + "&res_id=" + Uri.EscapeDataString(resId));
            if (!reply.IsSuccessStatusCode) return null;

            return await reply.Content.ReadAsByteArrayAsync();
        }
        catch (Exception ex)
        {
            Log("буфер: скачивание — " + ex.Message);
            return null;
        }
    }

    /// Файл-паспорт для буфера: крошечный JSON рядом с программой.
    private static string WritePassportFile(string packetId)
    {
        try
        {
            var manifest = GetManifest(packetId);
            if (manifest is null) return "";

            var dir = Path.Combine(AppContext.BaseDirectory, "Clip");
            Directory.CreateDirectory(dir);

            var path = Path.Combine(dir, "SiaDesk_" + packetId + ".json");
            File.WriteAllText(path, manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));

            return path;
        }
        catch (Exception ex)
        {
            Log("паспорт для буфера: " + ex.Message);
            return "";
        }
    }

    private static JsonObject? GetManifest(string packetId)
    {
        lock (_manifests) return _manifests.TryGetValue(packetId, out var manifest) ? manifest : null;
    }

    private static readonly Dictionary<string, JsonObject> _manifests = new();

    /// Вставка случилась: просим данные у клиента и пишем прямо в папку-получатель.
    private static async Task OnPastedAsync(string id, IntPtr hwnd)
    {
        try
        {
            var target = WinTarget.TargetFor(hwnd);

            if (target is null)
            {
                Log("буфер: вставка не в папку — данные не переносим");
                return;
            }

            // Этот пакет дальше ведём мы: обычный путь к нему не прикасается,
            // иначе два обработчика дерутся за один архив.
            lock (Handled) Handled.Add(id);

            Log("буфер: пишем в " + target);

            // Паспорт больше не нужен — сразу убираем, чтобы не мусорить.
            try
            {
                var placeholder = Path.Combine(target, "SiaDesk_получение.json");

                for (var i = 0; i < 6 && File.Exists(placeholder); i++)
                {
                    try { File.Delete(placeholder); }
                    catch { System.Threading.Thread.Sleep(200); }
                }

                if (!File.Exists(placeholder)) Log("буфер: паспорт убран из папки");
            }
            catch { }

            var manifest = GetManifest(id);
            if (manifest is null)
            {
                Log("буфер: описание пакета потеряно");
                return;
            }

            await AskClientAsync(id, manifest);

            // Раскладываем данные прямо в папку, куда вставили.
            await WriteToFolderAsync(id, manifest, target);
        }
        catch (Exception ex)
        {
            Log("буфер: вставка — " + ex.Message);
        }
    }

    /// Дождаться данных от клиента и разложить их в папку, куда вставили.
    /// Для проверки руками: разложить пакет в указанную папку.
    public static async Task WriteForCheckAsync(string id, string dir)
    {
        var manifest = GetManifest(id);

        if (manifest is null)
        {
            // После перезапуска описания нет — берём у службы.
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/clipboard/pending?for=gui");
            if (reply.IsSuccessStatusCode)
            {
                var node = JsonNode.Parse(await reply.Content.ReadAsStringAsync()) as JsonObject;

                if (node?["packets"] is JsonArray packets)
                {
                    foreach (var entry in packets)
                    {
                        if (entry is not JsonObject packet) continue;
                        if (packet["id"]?.ToString() != id) continue;

                        manifest = packet["manifest"] as JsonObject;
                        break;
                    }
                }
            }
        }

        if (manifest is null) return;

        lock (Handled) Handled.Add(id);

        await WriteToFolderAsync(id, manifest, dir);
    }

    private static async Task WriteToFolderAsync(string id, JsonObject manifest, string target)
    {
        try
        {
            var items = manifest["data"]?["files"]?["items"] as JsonArray;
            if (items is null || items.Count == 0) return;

            var resIds = new List<string>();
            foreach (var entry in items)
            {
                if (entry is not JsonObject item) continue;

                var res = item["res_id"]?.ToString() ?? "";
                if (res.Length > 0) resIds.Add(res);
            }

            // Ждём готовности до минуты: клиент отдаёт данные по просьбе.
            for (var i = 0; i < 120; i++)
            {
                var state = await PacketStateAsync(id);
                if (state == "ready") break;

                await Task.Delay(1000);
            }

            Log("буфер: пишем файлы в " + target);

            // Плоский список: каждый файл со своим путём, пустые папки отдельными
            // элементами. Один сбой не отменяет остальные — считаем и докладываем.
            var written = 0;
            var failed = new List<string>();
            long bytes = 0;

            foreach (var entry in items)
            {
                if (entry is not JsonObject item) continue;

                var path = item["path"]?.ToString() ?? item["name"]?.ToString() ?? "";
                var resId = item["res_id"]?.ToString() ?? "";

                var targetPath = SafePath(target, path);
                if (targetPath is null)
                {
                    failed.Add(path + " — путь недопустим");
                    continue;
                }

                // Пустая папка: данных нет — просто создаём её на месте.
                if (item["empty"] is JsonNode marker && marker.GetValue<bool>())
                {
                    Directory.CreateDirectory(targetPath);
                    continue;
                }

                var data = await DownloadAsync(id, resId);
                if (data is null)
                {
                    failed.Add(path + " — не скачался");
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                await File.WriteAllBytesAsync(targetPath, data);

                written++;
                bytes += data.LongLength;
            }

            foreach (var problem in failed.Take(5)) Log("буфер: не записано — " + problem);

            Log("буфер: файлов на месте " + written + " из " + items.Count +
                ", " + (bytes / 1024) + " КБ (" + target + ")" +
                (failed.Count > 0 ? " · ошибок " + failed.Count : ""));

            // Отдаём буфер системе: пусть им пользуются другие программы (VNC, Word).
            ClipboardHost.ReleaseAfterPaste();

            await ReportPastedAsync(id);
        }
        catch (Exception ex)
        {
            Log("буфер: запись в папку — " + ex.Message);
        }
    }

    /// Состояние пакета у службы.
    private static async Task<string> PacketStateAsync(string id)
    {
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/clipboard/pending?for=gui");
            if (!reply.IsSuccessStatusCode) return "";

            var node = JsonNode.Parse(await reply.Content.ReadAsStringAsync()) as JsonObject;
            if (node?["packets"] is not JsonArray packets) return "";

            foreach (var entry in packets)
            {
                if (entry is not JsonObject packet) continue;
                if (packet["id"]?.ToString() != id) continue;

                return packet["state"]?.ToString() ?? "";
            }
        }
        catch { }

        return "";
    }

    private static async Task ReportPastedAsync(string id)
    {
        try
        {
            await Http.PostAsync(
                ServerApi.Base + "/api/clipboard/done",
                JsonBody(new JsonObject { ["packet"] = id, ["state"] = "pasted", ["target_path"] = "", ["error"] = "" }));

            Log("буфер: служба извещена — пакет " + id + " вставлен");
        }
        catch (Exception ex)
        {
            Log("буфер: известить службу — " + ex.Message);
        }
    }

    private static async Task StateAsync(string id, string state, string error)
    {
        try
        {
            await Http.PostAsync(
                ServerApi.Base + "/api/clipboard/state",
                JsonBody(new JsonObject { ["packet"] = id, ["state"] = state, ["target_path"] = "", ["error"] = error }));
        }
        catch (Exception ex)
        {
            Log("буфер: состояние — " + ex.Message);
        }
    }

    private static StringContent JsonBody(JsonObject body) =>
        new(body.ToJsonString(), Encoding.UTF8, "application/json");

    // ------------------------------ отправка ------------------------------

    /// Собрать то, что скопировано на этом ПК, и отправить в сторону клиента.
    /// Этап 1: отправить только лёгкий JSON-паспорт текущего буфера Windows.
    public static async Task<string> SendMyClipboardAsync()
    {
        if (WindowsClipboard.HasMarker())
            return "в буфере файл SiaDesk (уже обработан) — новый паспорт не нужен";
        return await PassportStage1.SendCurrentClipboardAsync();
    }

    private static async Task<string> SendMyClipboardLegacyAsync()
    {
        var snapshot = WindowsClipboard.Read();

        if (snapshot.Files.Count == 0 && snapshot.Text.Length == 0 && snapshot.Png is null)
            return "в буфере этого ПК ничего нет";

        // Имя пакета — уникальный номер ЭТОГО сервера и время: в папке clipboard
        // сразу видно, чей пакет, и никаких случайных имён.
        var id = AppInfo.BookNumber + "_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var items = new JsonArray();
        var totalBytes = 0L;
        var totalFiles = 0;
        var totalFolders = 0;
        var index = 0;
        var skipped = new List<string>();
        var sources = new Dictionary<string, string>();

        foreach (var path in snapshot.Files)
        {
            if (Directory.Exists(path))
            {
                // Манифест с размерами и SHA-256; байты уйдут следом кусками.
                var root = new DirectoryInfo(path);
                var counts = WalkForPassport(root.FullName, root.Name, items,
                    new PassportCounts(index, totalFiles, totalFolders, totalBytes), sources);

                index = counts.Index;
                totalFiles = counts.Files;
                totalFolders = counts.Folders;
                totalBytes = counts.Bytes;
            }
            else if (File.Exists(path))
            {
                var info = new FileInfo(path);
                var name = Path.GetFileName(path);

                index++;
                totalFiles++;
                totalBytes += info.Length;

                var resId = "res_f_" + index.ToString("000");
                items.Add(new JsonObject
                {
                    ["res_id"] = resId,
                    ["type"] = "file",
                    ["path"] = name,
                    ["name"] = name,
                    ["size"] = info.Length,
                    ["sha256"] = Hash(path)
                });
                sources[resId] = path;
            }
            else
            {
                // В буфере путь, которого нет на диске: молча пропускать нельзя,
                // иначе уходит пустой паспорт «файлов 0, папок 0» и человек
                // не понимает, почему ничего не пришло.
                skipped.Add(path);
            }
        }

        // Пустой паспорт не отправляем никогда: сначала объясняем причину.
        if (items.Count == 0 && snapshot.Png is not { Length: > 0 } && snapshot.Text.Length == 0)
        {
            var why = skipped.Count > 0
                ? "пути из буфера не найдены на диске: " + string.Join("; ", skipped.Take(3))
                : "в буфере нет ни файлов, ни папок, ни текста";

            Log("буфер: паспорт не отправлен — " + why);
            return "паспорт не отправлен — " + why;
        }

        JsonObject? image = null;
        if (snapshot.Png is { Length: > 0 })
        {
            index++;
            var resId = "res_img_" + index.ToString("000");
            image = new JsonObject
            {
                ["location"] = "stream",
                ["res_id"] = resId,
                ["mime"] = "image/png",
                ["size"] = snapshot.Png.Length,
                ["sha256"] = Convert.ToHexString(SHA256.HashData(snapshot.Png)).ToLowerInvariant()
            };

        }

        var formats = new JsonArray();
        if (items.Count > 0) formats.Add("files");
        if (snapshot.Text.Length > 0) formats.Add("text");
        if (image is not null) formats.Add("image");

        var manifest = new JsonObject
        {
            ["$schema"] = "sia.clipboard/3",
            ["id"] = id,
            ["direction"] = "server-to-client",
            ["state"] = "declared",
            ["created"] = DateTimeOffset.Now.ToString("o"),
            ["from"] = new JsonObject
            {
                ["role"] = "server",
                ["node"] = AppInfo.BookNumber,
                ["pc"] = Environment.MachineName,
                ["user"] = Environment.UserName,
                ["program"] = AppInfo.Name
            },
            ["to"] = new JsonObject { ["role"] = "client", ["node"] = "", ["pc"] = "" },
            ["kind"] = items.Count > 0 ? "files" : snapshot.Text.Length > 0 ? "text" : "image",
            ["stage"] = "stream",
            // Откуда копируют — для человека: полный путь.
            ["source"] = new JsonObject
            {
                ["path"] = snapshot.Files.Count > 0 ? snapshot.Files[0] : "",
                ["name"] = snapshot.Files.Count > 0 ? Path.GetFileName(snapshot.Files[0].TrimEnd('\\')) : ""
            },
            // Срок жизни пакета — как у клиента: служба всё равно держит свой,
            // но в документе он должен быть с обеих сторон.
            ["expires"] = DateTimeOffset.Now.AddMinutes(30).ToString("o"),
            ["formats"] = formats,
            ["data"] = new JsonObject(),
            ["target"] = new JsonObject { ["path"] = "" },
            ["result"] = new JsonObject
            {
                ["path"] = "",
                ["files"] = 0,
                ["folders"] = 0,
                ["bytes"] = 0,
                ["error"] = "",
                ["finished"] = null
            },
            ["chunk_size_bytes"] = 262144,
        };

        var dataNode = (JsonObject)manifest["data"]!;

        if (snapshot.Text.Length > 0)
        {
            dataNode["text"] = new JsonObject
            {
                ["location"] = "inline",
                ["active_format"] = "text/plain",
                ["variants"] = new JsonArray { new JsonObject { ["format"] = "text/plain", ["value"] = snapshot.Text } }
            };
        }

        if (image is not null) dataNode["image"] = image;

        if (items.Count > 0)
        {
            dataNode["files"] = new JsonObject
            {
                ["location"] = "stream",
                ["mode"] = "copy",
                ["on_conflict"] = "rename",
                ["total_bytes"] = totalBytes,
                ["total_files"] = totalFiles,
                ["total_folders"] = totalFolders,
                ["items"] = items
            };
        }

        using (var reply = await Http.PostAsync(ServerApi.Base + "/api/clipboard/prepare", JsonBody(manifest)))
        {
            if (!reply.IsSuccessStatusCode)
                return "служба не приняла пакет: " + await reply.Content.ReadAsStringAsync();

            // Служба вернула документ с заполненным получателем — сохраняем его,
            // чтобы у отправителя лежал тот же паспорт, что у получателя.
            try
            {
                var answer = JsonNode.Parse(await reply.Content.ReadAsStringAsync());
                if (answer?["manifest"] is JsonObject filled)
                    manifest = filled;
            }
            catch
            {
                // Не разобрали ответ — пишем свой документ, он верный.
            }
        }

        // Передаём байты файлов кусками по 256 КБ; после этого пакет готов.
        try
        {
            foreach (var item in items.OfType<JsonObject>())
            {
                if (item["type"]?.ToString() != "file") continue;
                var resId = item["res_id"]?.ToString() ?? "";
                if (!sources.TryGetValue(resId, out var source)) continue;
                await UploadFileAsync(id, resId, source);
            }
            await Http.PostAsync(ServerApi.Base + "/api/clipboard/state",
                JsonBody(new JsonObject
                {
                    ["packet"] = id, ["state"] = "ready", ["target_path"] = "", ["error"] = ""
                }));
        }
        catch (Exception ex)
        {
            Log("буфер: данные клиенту не отправлены — " + ex.Message);
            return "данные не отправлены: " + ex.Message;
        }

        // Паспорт и адреса файлов остаются на диске для разбора.
        var text = manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        var outPath = Path.Combine(AppContext.BaseDirectory, "Clipboard", "out");
        var outFile = Path.Combine(outPath, id + ".json");

        try
        {
            Directory.CreateDirectory(outPath);
            File.WriteAllText(outFile, text);

            // PASSPORT.JSON в корне программы — последний паспорт, удобно открыть.
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "PASSPORT.JSON"), text);
        }
        catch (Exception ex)
        {
            Log("буфер: паспорт не записан на диск — " + ex.Message);
        }

        Log("буфер: отправлено клиенту — " + Describe(manifest) + " · " + outFile);

        return "отправлено: файлов " + totalFiles + ", папок " + totalFolders +
               ", " + (totalBytes / 1024) + " КБ";
    }

    /// Демо-анимацию рисует САМА служба (Rust): шарики, квадратики, часы и тумблер.
    /// Здесь только включаем или выключаем её и возвращаем ответ службы.
    /// Картинку не генерируем и в поток не подкладываем — служба всё делает сама.
    public static async Task<string> DemoAsync(bool on)
    {
        try
        {
            var url = ServerApi.Base + (on ? "/api/demo/on" : "/api/demo/off");
            using var reply = await Http.PostAsync(url, null);
            var text = await reply.Content.ReadAsStringAsync();

            if (!reply.IsSuccessStatusCode) return "служба не приняла переключение: " + text;

            Log("демо: служба " + (on ? "включила анимацию" : "вернулась к экрану"));
            return on ? "служба рисует анимацию" : "служба снова снимает экран";
        }
        catch (Exception ex)
        {
            return "нет связи со службой: " + ex.Message;
        }
    }

    /// Состояние демо в службе: включено ли.
    public static async Task<bool?> DemoStatusAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/demo/status");
            if (!reply.IsSuccessStatusCode) return null;

            var node = JsonNode.Parse(await reply.Content.ReadAsStringAsync()) as JsonObject;
            return node?["demo"]?.GetValue<bool>();
        }
        catch
        {
            return null;
        }
    }

    /// Кадр демо из службы — ровно тот, что уходит клиенту в потоке.
    public static async Task<byte[]?> DemoFrameAsync()
    {
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/demo/frame.png");
            if (!reply.IsSuccessStatusCode) return null;

            return await reply.Content.ReadAsByteArrayAsync();
        }
        catch
        {
            return null;
        }
    }

    private static async Task UploadAsync(string packet, string resId, byte[] payload)    {
        const int chunk = 262144;
        var index = 0;

        for (var offset = 0; offset < payload.Length; offset += chunk, index++)
        {
            var length = Math.Min(chunk, payload.Length - offset);
            var part = new byte[length];
            Array.Copy(payload, offset, part, 0, length);

            var content = new ByteArrayContent(part);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var url = ServerApi.Base + "/api/clipboard/chunk?packet=" + Uri.EscapeDataString(packet) +
                      "&res_id=" + Uri.EscapeDataString(resId) + "&index=" + index;

            using var reply = await Http.PostAsync(url, content);
            if (!reply.IsSuccessStatusCode)
                throw new InvalidOperationException("кусок " + index + ": " + await reply.Content.ReadAsStringAsync());
        }
    }

    /// Отдать файл кусками потоком: файл не поднимается в память целиком,
    /// поэтому и 5 МБ, и 500 МБ уходят одинаково.
    private static async Task UploadFileAsync(string packet, string resId, string path)
    {
        const int chunk = 262144;
        var index = 0;
        var buffer = new byte[chunk];

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, chunk, true);

        while (true)
        {
            var length = await stream.ReadAsync(buffer.AsMemory(0, chunk));
            if (length == 0) break;

            var slice = new byte[length];
            Array.Copy(buffer, slice, length);

            using var content = new ByteArrayContent(slice);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var url = ServerApi.Base + "/api/clipboard/chunk?packet=" + Uri.EscapeDataString(packet) +
                      "&res_id=" + Uri.EscapeDataString(resId) + "&index=" + index;

            using var reply = await Http.PostAsync(url, content);
            if (!reply.IsSuccessStatusCode)
                throw new InvalidOperationException("кусок " + index + ": " + await reply.Content.ReadAsStringAsync());

            index++;
        }
    }

    private static string Hash(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    /// Путь из манифеста → безопасный путь внутри папки пакета.
    private static string? SafePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        if (relative.Contains("..", StringComparison.Ordinal)) return null;
        if (Path.IsPathRooted(relative)) return null;
        if (relative.IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0) return null;

        try
        {
            var clean = relative.Replace('/', '\\').TrimStart('\\');
            var full = Path.GetFullPath(Path.Combine(root, clean));
            var rootFull = Path.GetFullPath(root);

            return full.StartsWith(rootFull + "\\", StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch
        {
            return null;
        }
    }
}

/// Чтение того, что сейчас в буфере Windows (файлы, текст, PNG).
internal static class WindowsClipboard
{
    public readonly record struct Snapshot(List<string> Files, string Text, byte[]? Png);

    private const uint CF_HDROP = 15;
    private const uint CF_UNICODETEXT = 13;
    private const uint CF_DIB = 8;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string name);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr drop, uint index, StringBuilder? file, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern UIntPtr GlobalSize(IntPtr memory);

    /// Прочитать буфер. Буфер часто занят на несколько миллисекунд (Проводник,
    /// другая программа), и OpenClipboard отвечает отказом — получался ложный
    /// ответ «в буфере ничего нет». Поэтому несколько попыток подряд.
    public static Snapshot Read()
    {
        Snapshot last = new(new List<string>(), "", null);

        for (var attempt = 0; attempt < 6; attempt++)
        {
            last = ReadOnce();

            if (last.Files.Count > 0 || last.Text.Length > 0 || last.Png is not null)
                return last;

            System.Threading.Thread.Sleep(40);
        }

        return last;
    }

    private static Snapshot ReadOnce()
    {
        var files = new List<string>();
        var text = "";
        byte[]? png = null;

        if (!OpenClipboard(IntPtr.Zero))
            return new Snapshot(files, text, png);

        try
        {
            if (IsClipboardFormatAvailable(CF_HDROP))
            {
                var drop = GetClipboardData(CF_HDROP);
                if (drop != IntPtr.Zero)
                {
                    var count = DragQueryFileW(drop, 0xFFFFFFFF, null, 0);
                    for (uint i = 0; i < count; i++)
                    {
                        var size = DragQueryFileW(drop, i, null, 0) + 1;
                        var builder = new StringBuilder((int)size);
                        if (DragQueryFileW(drop, i, builder, size) > 0) files.Add(builder.ToString());
                    }
                }
            }

            if (IsClipboardFormatAvailable(CF_UNICODETEXT))
            {
                var handle = GetClipboardData(CF_UNICODETEXT);
                if (handle != IntPtr.Zero)
                {
                    var pointer = GlobalLock(handle);
                    if (pointer != IntPtr.Zero)
                    {
                        text = Marshal.PtrToStringUni(pointer) ?? "";
                        GlobalUnlock(handle);
                    }
                }
            }

            var pngFormat = RegisterClipboardFormatW("PNG");
            if (IsClipboardFormatAvailable(pngFormat))
            {
                var handle = GetClipboardData(pngFormat);
                if (handle != IntPtr.Zero)
                {
                    var size = (int)GlobalSize(handle);
                    var pointer = GlobalLock(handle);
                    if (pointer != IntPtr.Zero && size > 0)
                    {
                        png = new byte[size];
                        Marshal.Copy(pointer, png, 0, size);
                        GlobalUnlock(handle);
                    }
                }
            }

            // Если PNG нет — берём обычный CF_DIB (Paint, «Ножницы», Проводник)
            // и перекодируем в PNG, чтобы дальше всё ехало одним форматом.
            if (png is null && IsClipboardFormatAvailable(CF_DIB))
            {
                var handle = GetClipboardData(CF_DIB);
                if (handle != IntPtr.Zero)
                {
                    var size = (int)GlobalSize(handle);
                    var pointer = GlobalLock(handle);
                    if (pointer != IntPtr.Zero && size > 0)
                    {
                        var dib = new byte[size];
                        Marshal.Copy(pointer, dib, 0, size);
                        GlobalUnlock(handle);
                        png = DibToPng(dib);
                    }
                }
            }
        }
        finally
        {
            CloseClipboard();
        }

        return new Snapshot(files, text, png);
    }

    /// Стоит ли в буфере метка SiaDesk (значит, содержимое положила сама программа).
    public static bool HasMarker()
    {
        try
        {
            var format = RegisterClipboardFormatW("SiaDeskFileMarker");
            return format != 0 && IsClipboardFormatAvailable(format);
        }
        catch
        {
            return false;
        }
    }

    /// CF_DIB → PNG: приклеиваем заголовок файла BMP и просим Avalonia перекодировать.
    private static byte[]? DibToPng(byte[]? dib)
    {
        if (dib is null || dib.Length < 40) return null;

        try
        {
            var headerSize = BitConverter.ToInt32(dib, 0);
            var bits = BitConverter.ToUInt16(dib, 14);
            var compression = BitConverter.ToInt32(dib, 16);
            var palette = bits <= 8 ? (1 << bits) * 4 : 0;
            // WinForms «Clipboard.SetImage» кладёт CF_DIB с BITMAPINFOHEADER и
            // BI_BITFIELDS: три цветовые маски (12 байт) идут ПОСЛЕ заголовка,
            // до пикселей. Без их учёта bfOffBits указывал на середину масок,
            // Avalonia не открывала BMP, и картинка молча пропадала.
            var masks = headerSize == 40
                ? compression == 3 ? 12 : compression == 6 ? 16 : 0
                : 0;
            var offset = 14 + headerSize + masks + palette;
            if (offset > 14 + dib.Length) return null;

            var file = new byte[14 + dib.Length];
            file[0] = (byte)'B';
            file[1] = (byte)'M';
            BitConverter.GetBytes(file.Length).CopyTo(file, 2);
            BitConverter.GetBytes(offset).CopyTo(file, 10);
            Array.Copy(dib, 0, file, 14, dib.Length);

            using var input = new MemoryStream(file);
            using var bitmap = new Avalonia.Media.Imaging.Bitmap(input);
            using var output = new MemoryStream();
            bitmap.Save(output, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            return output.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
