/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace SiaDeskServer;

/// Этап 1 буфера для стороны Сервера: только лёгкий JSON-паспорт, один активный
/// слот в службе, никаких байтов файлов. Принятый паспорт пишется файлом
/// <UnixTime>-<GUID>.json и настоящий файл кладётся в буфер Windows.
internal static class PassportStage1
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly object Sync = new();
    private static int _polling;
    private static int _sending;
    private static long _revision;
    private static string _serviceInstanceId = "";
    private static string _activeJson = "";
    private static string _activeId = "";
    private static string _lastReceivedId = "";
    private static string? _trackedFile;
    private static string? _trackedId;
    private static long _trackedSince;
    private static long _lastPasteScan;
    private static readonly Dictionary<string, long> _seenTargets = new(StringComparer.OrdinalIgnoreCase);

    public static Action<string>? Log { get; set; }
    public static string ActiveJson { get { lock (Sync) return _activeJson; } }
    public static string ActivePassportId { get { lock (Sync) return _activeId; } }
    public static string ServiceInstanceId { get { lock (Sync) return _serviceInstanceId; } }

    private static void Report(string text) { try { Log?.Invoke(text); } catch { } }

    private static readonly Lazy<string> StageDirLazy = new(ResolveStageDir, LazyThreadSafetyMode.ExecutionAndPublication);

    /// Путь выбирается один раз, но сама папка проверяется и создаётся при каждом
    /// обращении. Её могут удалить во время работы (очистка, антивирус, пользователь):
    /// кэшировать только строку пути без CreateDirectory нельзя — приём навсегда
    /// начинал падать с «Could not find a part of the path».
    private static string StageDir
    {
        get
        {
            var dir = StageDirLazy.Value;
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// Папка единственного принятого JSON. SiaPublish запускает GUI в пользовательской
    /// сессии, но с окружением своей службы: SpecialFolder.LocalApplicationData тогда
    /// указывает на недоступный systemprofile. Поэтому сначала берём папку рядом с
    /// программой (она гарантированно доступна на запись — там же лежат рабочие файлы),
    /// а LocalApplicationData оставляем запасным вариантом для read-only установки.
    private static string ResolveStageDir()
    {
        var candidates = new List<string>();
        try { candidates.Add(Path.Combine(AppContext.BaseDirectory, "PassportActive")); } catch { }
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
                candidates.Add(Path.Combine(local, "SiaGlobe", "SiaDeskServer", "PassportActive"));
        }
        catch { }

        Exception? last = null;
        foreach (var dir in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return dir;
            }
            catch (Exception ex) { last = ex; }
        }
        throw new IOException("нет доступной для записи папки PassportActive", last);
    }

    private static string NewPassportId() => AppInfo.NewId();

    private static JsonObject Build(WindowsClipboard.Snapshot snapshot)
    {
        var items = new JsonArray();
        long totalBytes = 0;
        var files = 0;
        var folders = 0;
        var texts = 0;
        var images = 0;

        if (snapshot.Files.Count > 0)
        {
            foreach (var path in snapshot.Files)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        var file = new FileInfo(path);
                        items.Add(BuildFile(file, file.Name));
                        files++;
                        totalBytes += file.Length;
                    }
                    else if (Directory.Exists(path))
                    {
                        var dir = new DirectoryInfo(path);
                        var item = BuildFolder(dir, dir.Name);
                        items.Add(item);
                        folders += 1 + Int(item["folders"]);
                        files += Int(item["files"]);
                        totalBytes += Long(item["size"]);
                    }
                }
                catch { }
            }
        }
        else
        {
            if (!string.IsNullOrEmpty(snapshot.Text))
            {
                var bytes = Encoding.UTF8.GetBytes(snapshot.Text);
                var preview = snapshot.Text.Length > 180 ? snapshot.Text.Substring(0, 180) + "…" : snapshot.Text;
                items.Add(new JsonObject
                {
                    ["name"] = "clipboard-text",
                    ["type"] = "text",
                    ["res_id"] = "text",
                    ["path"] = "",
                    ["size"] = bytes.LongLength,
                    ["sha256"] = Hex(SHA256.HashData(bytes)),
                    ["mime"] = "text/plain; charset=utf-8",
                    ["preview"] = preview
                });
                texts++;
                totalBytes += bytes.LongLength;
            }
            if (snapshot.Png is { Length: > 0 } png)
            {
                items.Add(new JsonObject
                {
                    ["name"] = "clipboard-image.png",
                    ["type"] = "image",
                    ["res_id"] = "image",
                    ["path"] = "",
                    ["size"] = png.LongLength,
                    ["sha256"] = Hex(SHA256.HashData(png)),
                    ["mime"] = "image/png"
                });
                images++;
                totalBytes += png.LongLength;
            }
        }

        return new JsonObject
        {
            ["$schema"] = "sia.passport/1",
            ["stage"] = 1,
            ["passport_id"] = NewPassportId(),
            ["created"] = DateTimeOffset.Now.ToString("o"),
            ["sender_instance_id"] = AppInfo.InstanceId,
            ["sender"] = new JsonObject
            {
                ["role"] = "server",
                ["instance_id"] = AppInfo.InstanceId,
                ["pc"] = Environment.MachineName,
                ["user"] = Environment.UserName,
                ["program"] = "SiaDeskServer " + AppInfo.Version
            },
            ["recipient"] = new JsonObject { ["role"] = "client" },
            ["direction"] = "server-to-client",
            ["transport"] = "metadata-only",
            ["items"] = items,
            ["totals"] = new JsonObject
            {
                ["items"] = items.Count,
                ["files"] = files,
                ["folders"] = folders,
                ["texts"] = texts,
                ["images"] = images,
                ["bytes"] = totalBytes
            },
            ["note"] = "Stage 1: only this JSON passport travels; file bytes stay on sender."
        };
    }

    private static JsonObject BuildFile(FileInfo file, string relative)
    {
        var sha = "";
        try
        {
            using var stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            sha = Hex(SHA256.HashData(stream));
        }
        catch { }
        return new JsonObject
        {
            ["name"] = file.Name,
            ["type"] = "file",
            ["res_id"] = ResourceId(relative),
            ["path"] = relative,
            ["size"] = file.Length,
            ["sha256"] = sha
        };
    }

    /// Стабильный идентификатор ресурса этапа 2 по относительному пути паспорта.
    private static string ResourceId(string relative) =>
        "f" + Hex(SHA256.HashData(Encoding.UTF8.GetBytes(relative.Replace('/', '\\')))).Substring(0, 32);

    private static JsonObject BuildFolder(DirectoryInfo dir, string relative)
    {
        var dirs = new List<DirectoryInfo>();
        var files = new List<FileInfo>();
        try
        {
            dirs = dir.GetDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
            files = dir.GetFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch { }

        var children = new JsonArray();
        long size = 0;
        var fileCount = 0;
        var folderCount = 0;
        using var aggregate = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var sub in dirs)
        {
            var child = BuildFolder(sub, relative + "\\" + sub.Name);
            children.Add(child);
            size += Long(child["size"]);
            fileCount += Int(child["files"]);
            folderCount += 1 + Int(child["folders"]);
            aggregate.AppendData(Encoding.UTF8.GetBytes("D|" + sub.Name + "|" + (child["sha256"]?.ToString() ?? "") + "\n"));
        }
        foreach (var file in files)
        {
            var child = BuildFile(file, relative + "\\" + file.Name);
            children.Add(child);
            size += file.Length;
            fileCount++;
            aggregate.AppendData(Encoding.UTF8.GetBytes("F|" + file.Name + "|" + file.Length + "|" + (child["sha256"]?.ToString() ?? "") + "\n"));
        }

        var sha = children.Count == 0
            ? Hex(SHA256.HashData(Encoding.UTF8.GetBytes("folder|" + relative.Replace('\\', '/') + "\n")))
            : Hex(aggregate.GetHashAndReset());

        return new JsonObject
        {
            ["name"] = dir.Name,
            ["type"] = "folder",
            ["path"] = relative,
            ["size"] = size,
            ["sha256"] = sha,
            ["empty"] = children.Count == 0,
            ["files"] = fileCount,
            ["folders"] = folderCount,
            ["children"] = children
        };
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
    private static int Int(JsonNode? node) { try { return node?.GetValue<int>() ?? 0; } catch { return 0; } }
    private static long Long(JsonNode? node) { try { return node?.GetValue<long>() ?? 0; } catch { return 0; } }

    private static string Pretty(JsonObject json) => json.ToJsonString(new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    });

    private static string Summary(JsonObject passport)
    {
        var totals = passport["totals"] as JsonObject;
        long N(string k) => Long(totals?[k]);
        return "файлов " + N("files") + ", папок " + N("folders") +
               (N("texts") + N("images") > 0 ? ", текст/картинка" : "") + ", " + N("bytes") + " байт";
    }

    private static string Describe(WindowsClipboard.Snapshot snapshot)
    {
        if (snapshot.Files.Count > 0)
        {
            var names = snapshot.Files.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Take(3);
            return "файлы/папки (" + snapshot.Files.Count + "): " + string.Join(", ", names);
        }
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(snapshot.Text)) parts.Add("текст " + snapshot.Text.Length + " знаков");
        if (snapshot.Png is { Length: > 0 } png) parts.Add("картинка PNG " + png.Length + " байт");
        return string.Join(", ", parts);
    }

    /// Локальное копирование в буфере Windows -> один JSON-паспорт -> служба.
    public static async Task<string> SendCurrentClipboardAsync()
    {
        var snapshot = WindowsClipboard.Read();
        var described = Describe(snapshot);
        if (described.Length == 0) return "в буфере этого ПК ничего нет";
        if (Interlocked.Exchange(ref _sending, 1) != 0) return "паспорт уже отправляется";

        try
        {
            // Новый исходящий паспорт заменяет прежний активный — старый
            // принятый staging-файл удаляем, чтобы не копить JSON на диске.
            lock (Sync) { _trackedFile = null; _trackedId = null; }
            try
            {
                foreach (var old in Directory.GetFiles(StageDir)) { try { File.Delete(old); } catch { } }
            }
            catch { }
            Report("буфер Windows: " + described + " — формирую лёгкий JSON-паспорт (байты не отправляются)");
            var passport = Build(snapshot);
            var id = passport["passport_id"]?.ToString() ?? "";
            var pretty = Pretty(passport);
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "PASSPORT.JSON"), pretty, new UTF8Encoding(false)); } catch { }

            using var content = new StringContent(passport.ToJsonString(), Encoding.UTF8, "application/json");
            using var reply = await Http.PostAsync(ServerApi.Base + "/api/passport/publish", content);
            var body = await reply.Content.ReadAsStringAsync();
            if (!reply.IsSuccessStatusCode) return "служба не приняла паспорт: " + body;

            var answer = JsonNode.Parse(body) as JsonObject;
            var revision = answer?["revision"]?.GetValue<long>() ?? 0;
            var serviceId = answer?["service_instance_id"]?.ToString() ?? "";
            lock (Sync)
            {
                if (_serviceInstanceId.Length > 0 && serviceId.Length > 0 && _serviceInstanceId != serviceId) _revision = 0;
                if (serviceId.Length > 0) _serviceInstanceId = serviceId;
                if (revision > _revision) _revision = revision;
                _activeJson = pretty;
                _activeId = id;
            }
            // Исходники этапа 2 остаются в памяти до запроса после вставки.
            // При копировании байты по-прежнему не передаются.
            PassportStage2.RememberSources(id, snapshot, passport);
            var text = "JSON-паспорт " + id + " сформирован и отправлен клиенту · " + Summary(passport) +
                       " · " + pretty.Length + " символов · ревизия " + revision;
            Report(text);
            return text;
        }
        catch (Exception ex)
        {
            return "отправка JSON-паспорта: " + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _sending, 0);
        }
    }

    /// Один активный слот службы -> при новом входящем положить JSON-файл в буфер.
    public static async Task PollAsync()
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            using var reply = await Http.GetAsync(ServerApi.Base + "/api/passport/current?role=server&instance=" +
                                                   Uri.EscapeDataString(AppInfo.InstanceId));
            if (!reply.IsSuccessStatusCode) return;
            var answer = JsonNode.Parse(await reply.Content.ReadAsStringAsync()) as JsonObject;
            if (answer is null) return;

            var serviceId = answer["service_instance_id"]?.ToString() ?? "";
            var revision = answer["revision"]?.GetValue<long>() ?? 0;
            var active = answer["active"]?.GetValue<bool>() ?? false;
            var passport = answer["passport"] as JsonObject;
            JsonObject? incoming = null;
            string incomingId = "";

            lock (Sync)
            {
                if (_serviceInstanceId.Length > 0 && serviceId.Length > 0 && _serviceInstanceId != serviceId) _revision = 0;
                if (serviceId.Length > 0) _serviceInstanceId = serviceId;
                if (active && passport is not null && revision > _revision)
                {
                    _revision = revision;
                    var sender = passport["sender_instance_id"]?.ToString() ?? "";
                    var recipient = passport["recipient"]?["role"]?.ToString() ?? "";
                    var id = passport["passport_id"]?.ToString() ?? "";
                    if (recipient == "server" && sender != AppInfo.InstanceId && IsSafeId(id) && id != _lastReceivedId)
                    {
                        _lastReceivedId = id;
                        incoming = passport;
                        incomingId = id;
                    }
                }
            }

            if (incoming is not null) Receive(incoming, incomingId);
            TrackPaste();
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private static bool IsSafeId(string id) =>
        id.Length is > 0 and <= 80 && id.All(c => c == '-' || char.IsAsciiLetterOrDigit(c));

    private static void Receive(JsonObject passport, string id)
    {
        try
        {
            var pretty = Pretty(passport);
            var dir = StageDir;
            var path = Path.Combine(dir, id + ".json");
            foreach (var old in Directory.GetFiles(dir))
            {
                try { if (!old.Equals(path, StringComparison.OrdinalIgnoreCase)) File.Delete(old); } catch { }
            }
            File.WriteAllText(path, pretty, new UTF8Encoding(false));
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "PASSPORT.JSON"), pretty, new UTF8Encoding(false)); } catch { }

            lock (Sync)
            {
                _activeJson = pretty;
                _activeId = id;
                _trackedFile = path;
                _trackedId = id;
                _trackedSince = Environment.TickCount64;
                _lastPasteScan = 0;
                _seenTargets.Clear();
            }

            // Настоящий файл в буфере Windows. Ctrl+V / «Вставить» выполнит Проводник.
            ClipboardHost.PutFile(path);
            var from = passport["sender"]?["pc"]?.ToString() ?? "клиент";
            Report("JSON-паспорт " + id + " получен от клиента «" + from + "» · " + Summary(passport) +
                   " · сохранён: " + path + " · файл " + id + ".json подготовлен для вставки в буфер Windows");
            if (PassportStage2.IsNonFilePassport(passport))
            {
                // Текст/картинка: сразу запросить реальные байты у клиента и
                // восстановить их в системном буфере Windows, без ожидания папки.
                lock (Sync) { _trackedFile = null; _trackedId = null; }
                _ = Task.Run(() => PassportStage2.ReceiveAsync(id, pretty, "", true));
            }
            else
            {
                Report("этап2: ожидание вставки JSON-паспорта " + id + ".json в целевую папку…");
            }
        }
        catch (Exception ex)
        {
            Report("буфер: приём JSON-паспорта — " + ex.Message);
        }
    }

    /// Логируем целевую папку только когда файл реально появился (после вставки).
    private static void TrackPaste()
    {
        string? file;
        string? id;
        lock (Sync) { file = _trackedFile; id = _trackedId; }
        if (file is null || id is null) return;

        var now = Environment.TickCount64;
        if (now - _trackedSince > 1_800_000)
        {
            lock (Sync) { _trackedFile = null; _trackedId = null; }
            return;
        }
        if (now - _lastPasteScan < 450) return;
        _lastPasteScan = now;

        var fileName = Path.GetFileName(file);
        var stageRoot = Path.GetFullPath(StageDir).TrimEnd('\\');
        byte[] expected;
        try { expected = File.ReadAllBytes(file); } catch { return; }

        foreach (var folder in OpenFolders())
        {
            try
            {
                var full = Path.GetFullPath(folder).TrimEnd('\\');
                if (full.Equals(stageRoot, StringComparison.OrdinalIgnoreCase)) continue;
                var candidate = Path.Combine(folder, fileName);
                if (!File.Exists(candidate)) continue;
                var signature = File.GetLastWriteTimeUtc(candidate).Ticks ^ File.GetCreationTimeUtc(candidate).Ticks;
                lock (Sync)
                {
                    if (_trackedId != id) return;
                    if (_seenTargets.TryGetValue(candidate, out var previous) && previous == signature) continue;
                }
                var bytes = File.ReadAllBytes(candidate);
                if (!bytes.AsSpan().SequenceEqual(expected)) continue;

                lock (Sync)
                {
                    if (_trackedId != id) return;
                    // JSON-паспорт не удаляем из цели и не сбрасываем слежение:
                    // новую вставку в другую папку нужно заметить и обработать.
                    _seenTargets[candidate] = signature;
                }
                Report("JSON-файл " + fileName + " вставлен в целевую папку: " + folder);
                string activeJson;
                lock (Sync) activeJson = _activeJson;
                _ = Task.Run(() => PassportStage2.ReceiveAsync(id, activeJson, folder, false));
                return;
            }
            catch { }
        }
    }

    private static IEnumerable<string> OpenFolders()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (desktop.Length > 0 && Directory.Exists(desktop)) result.Add(desktop);
        }
        catch { }

        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            shell = type is null ? null : Activator.CreateInstance(type);
            if (shell is null) return result;
            dynamic dynamicShell = shell;
            foreach (var window in dynamicShell.Windows())
            {
                try
                {
                    dynamic w = window;
                    string? path = w.Document?.Folder?.Self?.Path;
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) result.Add(path);
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (shell is not null) try { Marshal.FinalReleaseComObject(shell); } catch { }
        }
        return result;
    }
}
