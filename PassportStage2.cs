/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace SiaDeskServer;

/// Этап 2 на стороне сервера: после вставки JSON-паспорта получатель запрашивает
/// реальные данные. Сервер умеет и отдавать свои исходники (Server → Client),
/// и принимать чужие проверенные ресурсы в точную целевую папку (Client → Server).
internal static class PassportStage2
{
    private sealed class Owned
    {
        public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, byte[]> Payloads { get; } = new(StringComparer.Ordinal);
        public long CreatedMs { get; } = Environment.TickCount64;
    }

    private sealed class WriteState
    {
        public int FilesTotal;
        public int FilesDone;
        public int FoldersPrepared;
        public int Renamed;
        public int Reused;
        public long BytesTotal;
        public long BytesDone;
        public int LastPercent = -1;
        public long LastReportMs;
    }

    private const int Chunk = 262144;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };
    private static readonly object Sync = new();
    private static readonly Dictionary<string, Owned> OwnedSources = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Receiving = new(StringComparer.Ordinal);
    private static int _polling;

    public static Action<string>? Log { get; set; }
    private static void Report(string text) { try { Log?.Invoke(text); } catch { } }

    private static string JsonText(JsonObject obj) => obj.ToJsonString(new JsonSerializerOptions
    {
        WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    });

    private static StringContent JsonBody(JsonObject obj) => new(JsonText(obj), Encoding.UTF8, "application/json");

    private static long N(JsonNode? node)
    {
        try { return node?.GetValue<long>() ?? 0; } catch { try { return node?.GetValue<int>() ?? 0; } catch { return 0; } }
    }

    private static void CollectResources(JsonArray? items, List<JsonObject> result, List<JsonObject> folders)
    {
        if (items is null) return;
        foreach (var node in items)
        {
            if (node is not JsonObject item) continue;
            var type = item["type"]?.ToString() ?? "";
            if (type == "folder")
            {
                folders.Add(item);
                CollectResources(item["children"] as JsonArray, result, folders);
            }
            else if (type is "file" or "text" or "image") result.Add(item);
        }
    }

    private static bool HasFilePayload(JsonObject passport)
    {
        var totals = passport["totals"] as JsonObject;
        return N(totals?["files"]) > 0 || N(totals?["folders"]) > 0;
    }

    public static bool IsNonFilePassport(JsonObject passport) => !HasFilePayload(passport);

    /// Сохранить в памяти только что отправленный паспорт и связь его ресурсов с
    /// исходниками. Байты не читаются при копировании: только при запросе после вставки.
    public static void RememberSources(string id, WindowsClipboard.Snapshot snapshot, JsonObject passport)
    {
        if (id.Length == 0) return;
        var owned = new Owned();
        try
        {
            var actual = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in snapshot.Files)
            {
                try
                {
                    if (File.Exists(root)) actual[Path.GetFileName(root)] = root;
                    else if (Directory.Exists(root))
                    {
                        var rootName = Path.GetFileName(root.TrimEnd('\\', '/'));
                        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                            actual[rootName + "\\" + Path.GetRelativePath(root, file).Replace('/', '\\')] = file;
                    }
                }
                catch { }
            }
            void Walk(JsonObject item)
            {
                var type = item["type"]?.ToString() ?? "";
                if (type == "file")
                {
                    var rel = item["path"]?.ToString() ?? "";
                    var res = item["res_id"]?.ToString() ?? "";
                    if (res.Length > 0 && actual.TryGetValue(rel, out var absolute)) owned.Files[res] = absolute;
                }
                else if (type == "folder" && item["children"] is JsonArray children)
                    foreach (var node in children) if (node is JsonObject child) Walk(child);
            }
            if (passport["items"] is JsonArray roots)
                foreach (var node in roots) if (node is JsonObject item) Walk(item);
            if (!string.IsNullOrEmpty(snapshot.Text)) owned.Payloads["text"] = Encoding.UTF8.GetBytes(snapshot.Text);
            if (snapshot.Png is { Length: > 0 } png) owned.Payloads["image"] = (byte[])png.Clone();
        }
        catch { }
        lock (Sync)
        {
            OwnedSources[id] = owned;
            while (OwnedSources.Count > 8)
            {
                var oldest = OwnedSources.OrderBy(p => p.Value.CreatedMs).Select(p => p.Key).FirstOrDefault();
                if (oldest is null) break;
                OwnedSources.Remove(oldest);
            }
        }
    }

    /// Вызывается фоновым циклом ClipAgent. Отправитель забирает просьбы получателя.
    public static async Task PollRequestsAsync()
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/stage2/requests?role=server&instance=" +
                                                   Uri.EscapeDataString(AppInfo.InstanceId));
            if (!reply.IsSuccessStatusCode) return;
            var answer = JsonNode.Parse(await reply.Content.ReadAsStringAsync()) as JsonObject;
            if (answer?["requests"] is not JsonArray requests) return;
            foreach (var node in requests)
            {
                if (node is not JsonObject request) continue;
                var id = request["passport_id"]?.ToString() ?? "";
                var manifest = request["manifest"] as JsonObject;
                if (id.Length == 0 || manifest is null) continue;
                Owned? owned;
                lock (Sync) OwnedSources.TryGetValue(id, out owned);
                if (owned is null)
                {
                    const string gone = "отправитель больше не хранит исходники этого паспорта — скопируйте файл или папку заново";
                    Report("этап2: ошибка по паспорту " + id + " — " + gone);
                    await FailAsync(id, gone);
                    continue;
                }
                await UploadOwnedAsync(id, manifest, owned);
            }
        }
        catch (Exception ex) { Report("этап2 отправитель — " + ex.Message); }
        finally { Interlocked.Exchange(ref _polling, 0); }
    }

    private static async Task UploadOwnedAsync(string id, JsonObject manifest, Owned owned)
    {
        var all = new List<JsonObject>();
        var folders = new List<JsonObject>();
        CollectResources(manifest["items"] as JsonArray, all, folders);
        var totalFiles = all.Count(r => r["type"]?.ToString() == "file");
        var totalBytes = all.Sum(r => N(r["size"]));
        var doneFiles = 0;
        long sentTotal = 0;
        var lastPercent = -1;
        try
        {
            Report($"этап2: отдаю по паспорту {id}: " + (totalFiles > 0 ? $"файлов 0 / {totalFiles}" : "текст/картинка") + " · источник читает исходники");
            var buffer = new byte[Chunk];
            foreach (var item in all)
            {
                var resId = item["res_id"]?.ToString() ?? "";
                var kind = item["type"]?.ToString() ?? "file";
                var name = item["name"]?.ToString() ?? resId;
                var size = N(item["size"]);
                if (resId.Length == 0) throw new InvalidOperationException("в паспорте нет res_id у " + name);
                Stream source;
                if (owned.Payloads.TryGetValue(resId, out var payload)) source = new MemoryStream(payload, false);
                else if (owned.Files.TryGetValue(resId, out var path) && File.Exists(path))
                    source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk, true);
                else throw new IOException("исходный файл больше недоступен: " + name);
                using (source)
                {
                    long sent = 0, index = 0;
                    while (true)
                    {
                        var read = await source.ReadAsync(buffer.AsMemory(0, Chunk));
                        if (read == 0 && !(size == 0 && index == 0)) break;
                        var slice = new byte[read];
                        if (read > 0) Array.Copy(buffer, slice, read);
                        using var content = new ByteArrayContent(slice);
                        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                        using var reply = await Http.PostAsync(ServerApi.Base + "/api/stage2/chunk?passport_id=" + Uri.EscapeDataString(id) +
                                                               "&res_id=" + Uri.EscapeDataString(resId) + "&index=" + index, content);
                        if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("кусок " + name + " не принят: " + await reply.Content.ReadAsStringAsync());
                        sent += read;
                        sentTotal += read;
                        index++;
                        if (read == 0) break;
                        var percent = totalBytes > 0 ? (int)Math.Clamp(sentTotal * 100 / totalBytes, 0, 100) : 100;
                        if (percent != lastPercent)
                        {
                            lastPercent = percent;
                            Report($"этап2: отправка по паспорту {id}: {(totalFiles > 0 ? $"файлов {doneFiles} / {totalFiles} ({percent}%)" : $"{percent}%")} · {name}");
                        }
                    }
                    if (sent != size) throw new InvalidOperationException($"исходник изменился: {name} — {sent} из {size} байт");
                }
                if (kind == "file") doneFiles++;
                var nowPercent = totalBytes > 0 ? (int)Math.Clamp(sentTotal * 100 / totalBytes, 0, 100) : 100;
                lastPercent = nowPercent;
                Report($"этап2: отправка по паспорту {id}: " + (totalFiles > 0 ? $"файлов {doneFiles} / {totalFiles} ({nowPercent}%)" : $"{nowPercent}%") + $" · {name} передан");
            }
            using var doneReply = await Http.PostAsync(ServerApi.Base + "/api/stage2/done", JsonBody(new JsonObject { ["passport_id"] = id }));
            var body = await doneReply.Content.ReadAsStringAsync();
            if (!doneReply.IsSuccessStatusCode) throw new InvalidOperationException("служба не подтвердила отправку: " + body);
            Report($"этап2: готово — SHA-256 OK · отправлено получателю {doneFiles} / {totalFiles} файл., {sentTotal} байт · паспорт {id}");
        }
        catch (Exception ex)
        {
            Report("этап2: отправка по паспорту " + id + " не удалась — " + ex.Message);
            await FailAsync(id, ex.Message);
        }
    }

    private static async Task FailAsync(string id, string error)
    {
        try
        {
            using var reply = await Http.PostAsync(ServerApi.Base + "/api/stage2/done",
                JsonBody(new JsonObject { ["passport_id"] = id, ["error"] = error }));
        }
        catch { }
    }

    /// Получатель-сервер: запросить реальные данные после вставки JSON в цель.
    public static async Task ReceiveAsync(string id, string passportJson, string target, bool autoContent)
    {
        var key = id + "|" + (autoContent ? "content" : target);
        lock (Sync) { if (!Receiving.Add(key)) return; }
        try
        {
            if (JsonNode.Parse(passportJson) is not JsonObject passport) throw new InvalidOperationException("JSON-паспорт повреждён");
            Report(autoContent
                ? $"этап2: восстановление содержимого из JSON-паспорта {id} в системный буфер Windows…"
                : $"этап2: целевая папка определена: {target} · JSON-паспорт {id}.json остаётся в цели");

            var request = new JsonObject
            {
                ["passport_id"] = id, ["passport"] = passport.DeepClone(),
                ["requester_role"] = "server", ["target"] = target
            };
            using (var reply = await Http.PostAsync(ServerApi.Base + "/api/stage2/request", JsonBody(request)))
            {
                var body = await reply.Content.ReadAsStringAsync();
                if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("служба не приняла запрос: " + body);
            }

            var clock = Stopwatch.StartNew();
            int lastPercent = -1, lastDone = -1;
            string lastStatus = "";
            while (true)
            {
                if (clock.Elapsed > TimeSpan.FromMinutes(20)) throw new TimeoutException("источник не отдал данные за 20 минут");
                using var reply = await Http.GetAsync(ServerApi.Base + "/api/stage2/status?passport_id=" + Uri.EscapeDataString(id));
                var body = await reply.Content.ReadAsStringAsync();
                if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("сессия передачи потеряна: " + body);
                if (JsonNode.Parse(body) is not JsonObject status) throw new InvalidOperationException("пустой статус передачи");
                var state = status["status"]?.ToString() ?? "";
                if (state == "failed") throw new InvalidOperationException(status["error"]?.ToString() ?? "отправитель сообщил ошибку");
                var totalFiles = (int)N(status["total_files"]);
                var doneFiles = (int)N(status["done_files"]);
                var totalResources = (int)N(status["total_resources"]);
                var doneResources = (int)N(status["done_resources"]);
                var totalBytes = N(status["total_bytes"]);
                var received = N(status["received_bytes"]);
                var percent = totalBytes > 0 ? (int)Math.Clamp(received * 100 / totalBytes, 0, 100)
                    : totalFiles > 0 ? doneFiles * 100 / Math.Max(1, totalFiles) : doneResources * 100 / Math.Max(1, totalResources);
                if (state == "ready") break;
                if (state != lastStatus || percent != lastPercent || doneFiles != lastDone)
                {
                    lastStatus = state; lastPercent = percent; lastDone = doneFiles;
                    var prefix = state == "requested" ? "ожидание отправителя по паспорту" : "передача файлов по паспорту";
                    Report(totalFiles > 0
                        ? $"этап2: {prefix} {id}: {doneFiles} / {totalFiles} ({percent}%) · {received} / {totalBytes} байт"
                        : $"этап2: {prefix} {id}: {percent}% · {received} / {totalBytes} байт");
                }
                await Task.Delay(200);
            }

            if (autoContent) await RestoreContentAsync(id, passport);
            else await MaterializeAsync(id, passport, target);
        }
        catch (Exception ex)
        {
            Report("этап2: получение по паспорту " + id + " не удалось — " + ex.Message);
        }
        finally { lock (Sync) Receiving.Remove(key); }
    }

    private static async Task<byte[]> DownloadBytesAsync(string id, string resId, long expected, string sha)
    {
        using var reply = await Http.GetAsync(ServerApi.Base + "/api/stage2/res?passport_id=" + Uri.EscapeDataString(id) +
                                              "&res_id=" + Uri.EscapeDataString(resId), HttpCompletionOption.ResponseHeadersRead);
        if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("ресурс не получен: " + await reply.Content.ReadAsStringAsync());
        using var output = new MemoryStream();
        await using var source = await reply.Content.ReadAsStreamAsync();
        var buffer = new byte[Chunk];
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read == 0) break;
            output.Write(buffer, 0, read);
            hasher.AppendData(buffer, 0, read);
        }
        var bytes = output.ToArray();
        if (bytes.LongLength != expected) throw new InvalidOperationException($"размер не совпал: {bytes.LongLength} из {expected}");
        var actual = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        if (actual != sha) throw new InvalidOperationException("SHA-256 не совпал");
        return bytes;
    }

    private static async Task RestoreContentAsync(string id, JsonObject passport)
    {
        var items = passport["items"] as JsonArray;
        if (items is null) throw new InvalidOperationException("в паспорте нет items");
        var content = items.OfType<JsonObject>().Where(i => i["type"]?.ToString() is "text" or "image").ToList();
        if (content.Count == 0) throw new InvalidOperationException("в паспорте нет текста или картинки");
        string? text = null;
        byte[]? png = null;
        var done = 0;
        foreach (var item in content)
        {
            var type = item["type"]?.ToString() ?? "";
            var resId = item["res_id"]?.ToString() ?? "";
            var bytes = await DownloadBytesAsync(id, resId, N(item["size"]), (item["sha256"]?.ToString() ?? "").ToLowerInvariant());
            if (type == "text") text = Encoding.UTF8.GetString(bytes);
            else if (type == "image") png = bytes;
            done++;
            Report($"этап2: восстановление содержимого по паспорту {id}: {done} / {content.Count} ({(int)Math.Clamp(done * 100L / content.Count, 0, 100)}%) · SHA-256 OK");
        }
        ClipboardHost.PutContent(text ?? "", png);
        var what = png is not null && text is not null ? "текст и картинка" : png is not null ? "картинка PNG" : "текст";
        Report($"этап2: готово — SHA-256 OK · {what} восстановлен(ы) в системном буфере Windows · паспорт {id}");
    }

    private static bool SafeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") return false;
        if (name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
        return Path.GetFileName(name) == name;
    }

    private static string AlternativeFile(string directory, string name)
    {
        var ext = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        for (var n = 2; n < 100000; n++)
        {
            var candidate = Path.Combine(directory, stem + " (" + n + ")" + ext);
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        throw new IOException("не удалось подобрать свободное имя для " + name);
    }

    private static string AlternativeDir(string parent, string name)
    {
        for (var n = 2; n < 100000; n++)
        {
            var candidate = Path.Combine(parent, name + " (" + n + ")");
            if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;
        }
        throw new IOException("не удалось подобрать свободное имя папки для " + name);
    }

    private static bool FileMatches(string path, long size, string sha)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != size) return false;
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant() == sha;
        }
        catch { return false; }
    }

    private static void ReportWrite(WriteState s, string id, string current, bool force = false)
    {
        var percent = s.BytesTotal > 0 ? (int)Math.Clamp(s.BytesDone * 100 / s.BytesTotal, 0, 100)
            : s.FilesTotal > 0 ? s.FilesDone * 100 / s.FilesTotal : 100;
        var now = Environment.TickCount64;
        if (!force && percent == s.LastPercent && now - s.LastReportMs < 180) return;
        s.LastPercent = percent;
        s.LastReportMs = now;
        Report($"этап2: приём по паспорту {id}: файлов {s.FilesDone} / {s.FilesTotal} ({percent}%) · {s.BytesDone} / {s.BytesTotal} байт{(current.Length > 0 ? " · " + current : "")}{(s.Renamed > 0 ? $" · конфликтов имён: {s.Renamed}" : "")}");
    }

    private static async Task MaterializeAsync(string id, JsonObject passport, string target)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("не определена целевая папка");
        target = Path.GetFullPath(target);
        Directory.CreateDirectory(target);
        var resources = new List<JsonObject>();
        var folders = new List<JsonObject>();
        CollectResources(passport["items"] as JsonArray, resources, folders);
        var state = new WriteState
        {
            FilesTotal = resources.Count(r => r["type"]?.ToString() == "file"),
            BytesTotal = resources.Where(r => r["type"]?.ToString() == "file").Sum(r => N(r["size"]))
        };
        ReportWrite(state, id, "начало раскладки", true);

        async Task ProcessItem(JsonObject item, string parentDir)
        {
            var name = item["name"]?.ToString() ?? "";
            if (!SafeName(name)) throw new InvalidOperationException("недопустимое имя в паспорте: " + name);
            var type = item["type"]?.ToString() ?? "";
            if (type == "folder")
            {
                var dir = Path.Combine(parentDir, name);
                if (File.Exists(dir))
                {
                    dir = AlternativeDir(parentDir, name);
                    state.Renamed++;
                    Report($"этап2: конфликт имени папки «{name}» — раскладываю в «{Path.GetFileName(dir)}»");
                }
                Directory.CreateDirectory(dir);
                state.FoldersPrepared++;
                if (item["children"] is JsonArray children)
                    foreach (var child in children.OfType<JsonObject>()) await ProcessItem(child, dir);
                return;
            }
            if (type != "file") return;

            var resId = item["res_id"]?.ToString() ?? "";
            var size = N(item["size"]);
            var sha = (item["sha256"]?.ToString() ?? "").ToLowerInvariant();
            if (resId.Length == 0 || sha.Length != 64) throw new InvalidOperationException("в паспорте нет ресурса для файла " + name);
            var dest = Path.Combine(parentDir, name);
            if (File.Exists(dest) && FileMatches(dest, size, sha))
            {
                state.Reused++;
                state.FilesDone++;
                state.BytesDone += size;
                ReportWrite(state, id, name + " уже на месте, SHA-256 OK", true);
                Report($"этап2: файл «{name}» уже в цели с тем же SHA-256 — повторно не качаю");
                return;
            }
            if (File.Exists(dest) || Directory.Exists(dest))
            {
                var alt = AlternativeFile(parentDir, name);
                Report($"этап2: конфликт имени файла «{name}» с другим содержимым — сохраняю как «{Path.GetFileName(alt)}»");
                dest = alt;
                state.Renamed++;
            }
            var temp = dest + ".siadesk-part-" + Guid.NewGuid().ToString("N");
            try
            {
                using var reply = await Http.GetAsync(ServerApi.Base + "/api/stage2/res?passport_id=" + Uri.EscapeDataString(id) +
                                                      "&res_id=" + Uri.EscapeDataString(resId), HttpCompletionOption.ResponseHeadersRead);
                if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("файл " + name + " не получен: " + await reply.Content.ReadAsStringAsync());
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long sent = 0;
                await using (var source = await reply.Content.ReadAsStreamAsync())
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, Chunk, true))
                {
                    var buffer = new byte[Chunk];
                    while (true)
                    {
                        var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length));
                        if (read == 0) break;
                        await output.WriteAsync(buffer.AsMemory(0, read));
                        hasher.AppendData(buffer, 0, read);
                        sent += read;
                        var livePercent = state.BytesTotal > 0 ? (int)Math.Clamp((state.BytesDone + sent) * 100 / state.BytesTotal, 0, 100)
                            : state.FilesTotal > 0 ? state.FilesDone * 100 / state.FilesTotal : 0;
                        if (livePercent != state.LastPercent && Environment.TickCount64 - state.LastReportMs >= 100)
                        {
                            state.LastPercent = livePercent;
                            state.LastReportMs = Environment.TickCount64;
                            Report($"этап2: приём по паспорту {id}: файлов {state.FilesDone} / {state.FilesTotal} ({livePercent}%) · {state.BytesDone + sent} / {state.BytesTotal} байт · {name}");
                        }
                    }
                }
                if (sent != size) throw new InvalidOperationException("размер не совпал у " + name + ": " + sent + " из " + size);
                var actual = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                if (actual != sha) throw new InvalidOperationException("SHA-256 не совпал у " + name);
                if (File.Exists(dest) || Directory.Exists(dest))
                {
                    var alt = AlternativeFile(parentDir, name);
                    state.Renamed++;
                    dest = alt;
                }
                File.Move(temp, dest);
                state.FilesDone++;
                state.BytesDone += size;
                ReportWrite(state, id, name, true);
                Report($"этап2: файл «{name}» записан в цель ({size} байт), SHA-256 OK");
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                throw;
            }
        }

        if (passport["items"] is JsonArray roots)
            foreach (var item in roots.OfType<JsonObject>()) await ProcessItem(item, target);

        var text = $"этап2: готово — SHA-256 OK · файлов {state.FilesDone} / {state.FilesTotal}, папок {state.FoldersPrepared}, {state.BytesDone} байт" +
                   (state.Reused > 0 ? $", уже было {state.Reused}" : "") +
                   (state.Renamed > 0 ? $", конфликтов имён {state.Renamed}" : "") +
                   $" · цель: {target} · JSON-паспорт {id}.json оставлен рядом";
        Report(text);
    }
}
