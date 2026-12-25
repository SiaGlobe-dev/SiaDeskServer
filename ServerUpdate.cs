/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SiaDeskServer;

/// Обновление службы SiaDeskService силами «хозяина» (этой программы).
/// Служба не может подменить свой запущенный exe, поэтому порядок такой:
/// остановить службу → дать SiaUpdater подменить файлы → запустить службу снова.
internal static class ServerUpdate
{
    /// Обновить службу. Возвращает текст ошибки или null, если всё прошло.
    /// say — куда писать ход дела.
    public static async Task<string?> UpdateAsync(Action<string> say, bool restart = true)
    {
        var exe = ServerApi.ServerExePath();
        if (exe is null) return "не найден SiaDeskService.exe — служба не установлена";

        var dir = Path.GetDirectoryName(exe)!;
        var updater = Path.Combine(dir, "SiaUpdater.exe");
        if (!File.Exists(updater)) return "рядом со службой нет SiaUpdater.exe";

        var running = await ServerApi.PingAsync();
        var wasRunning = running;

        if (running)
        {
            say("останавливаем службу…");
            await ServerApi.ServiceAsync("stop");

            // Ответ мог не дойти: служба гаснет и рвёт связь. Верим делу, а не ответу —
            // ждём, пока закроется её порт (значит, процесс действительно вышел).
            var stopped = false;

            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(500);
                if (!await ServerApi.PingAsync()) { stopped = true; break; }
            }

            if (!stopped)
            {
                say("служба не встала сама — пробуем с правами администратора");
                var stop = await ServerApi.ServiceElevatedAsync("stop");
                if (stop is not null) say("служба не остановилась: " + stop);
            }
            else
            {
                say("служба остановлена");
            }
        }

        try
        {
            say("просим SiaUpdater обновить службу…");

            var start = new ProcessStartInfo(updater)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = dir
            };

            start.ArgumentList.Add("--dir"); start.ArgumentList.Add(dir);
            start.ArgumentList.Add("--exe"); start.ArgumentList.Add("SiaDeskService.exe");
            start.ArgumentList.Add("--id"); start.ArgumentList.Add(ServerPack.Id);
            start.ArgumentList.Add("--name"); start.ArgumentList.Add("SiaDeskService");
            start.ArgumentList.Add("--mode"); start.ArgumentList.Add(AppInfo.Build);
            start.ArgumentList.Add("--store"); start.ArgumentList.Add(AppInfo.Store);
            start.ArgumentList.Add("--log");
            start.ArgumentList.Add("--auto");
            start.ArgumentList.Add("--no-self");

            // Службу поднимаем сами: иначе SiaUpdater оставит рядом лишний процесс,
            // и он будет драться со службой за порт 48803.
            start.ArgumentList.Add("--no-run");

            // Службу держит Windows: апдейтер обязан её остановить, иначе файл занят
            // и копирование виснет. Имя передаём явно, чтобы не искать.
            start.ArgumentList.Add("--service");
            start.ArgumentList.Add("SiaDeskService");

            // Версия службы (у Rust её в exe может не быть) и время сборки файла:
            // по ним апдейтер понимает, есть ли новее, и не качает одно и то же по кругу.
            var version = VersionOf(exe);
            if (version.Length > 0)
            {
                start.ArgumentList.Add("--version");
                start.ArgumentList.Add(version);
            }

            start.ArgumentList.Add("--built");
            start.ArgumentList.Add(File.GetLastWriteTime(exe).ToString("dd.MM.yyyy HH:mm"));

            using var process = Process.Start(start);
            if (process is null) return "не удалось запустить SiaUpdater";

            await process.WaitForExitAsync();

            if (process.ExitCode != 0) return "SiaUpdater завершился с кодом " + process.ExitCode;
        }
        finally
        {
            if (wasRunning && restart)
            {
                say("запускаем службу…");
                await ServerApi.ServiceAsync("start");

                // Служба поднимается не мгновенно: ждём, пока ответит её порт.
                var up = false;

                for (var i = 0; i < 30; i++)
                {
                    await Task.Delay(500);
                    if (await ServerApi.PingAsync()) { up = true; break; }
                }

                if (!up)
                {
                    var start = await ServerApi.ServiceElevatedAsync("start");
                    if (start is not null) say("служба не поднялась: " + start);
                }
            }
        }

        return null;
    }

    /// Открыть SiaUpdater для службы — БЕЗ автозапуска.
    /// Апдейтер сам проверит магазин и покажет версии, а «Обновить» нажмёт человек,
    /// когда решит. Возвращает текст ошибки или null.
    public static string? Launch()
    {
        var exe = ServerApi.ServerExePath();
        if (exe is null) return "не найден SiaDeskService.exe — служба не установлена";

        var dir = Path.GetDirectoryName(exe)!;
        var updater = Path.Combine(dir, "SiaUpdater.exe");
        if (!File.Exists(updater)) return "рядом со службой нет SiaUpdater.exe";

        try
        {
            var start = new ProcessStartInfo(updater)
            {
                UseShellExecute = true,        // своё окно, в сессии человека
                WorkingDirectory = dir
            };

            start.ArgumentList.Add("--dir"); start.ArgumentList.Add(dir);
            start.ArgumentList.Add("--exe"); start.ArgumentList.Add("SiaDeskService.exe");
            start.ArgumentList.Add("--id"); start.ArgumentList.Add(ServerPack.Id);
            start.ArgumentList.Add("--name"); start.ArgumentList.Add("SiaDeskService");
            start.ArgumentList.Add("--mode"); start.ArgumentList.Add(AppInfo.Build);
            start.ArgumentList.Add("--store"); start.ArgumentList.Add(AppInfo.Store);
            start.ArgumentList.Add("--log");
            start.ArgumentList.Add("--no-self");

            // Окно показываем всегда — даже когда в магазине та же версия:
            // человек сам смотрит, что стоит и что предлагают.
            start.ArgumentList.Add("--show");

            // Службу держит Windows: апдейтер сам её остановит и поднимет.
            // Без --no-run он запустил бы ещё и копию в сессии — она дралась бы за порт.
            start.ArgumentList.Add("--no-run");
            start.ArgumentList.Add("--service");
            start.ArgumentList.Add("SiaDeskService");

            var version = VersionOf(exe);
            if (version.Length > 0)
            {
                start.ArgumentList.Add("--version");
                start.ArgumentList.Add(version);
            }

            start.ArgumentList.Add("--built");
            start.ArgumentList.Add(File.GetLastWriteTime(exe).ToString("dd.MM.yyyy HH:mm"));

            var process = Process.Start(start);
            return process is null ? "не удалось запустить SiaUpdater" : null;
        }
        catch (Exception e)
        {
            return "не удалось открыть SiaUpdater: " + e.Message;
        }
    }

    /// Версия из exe, без хвоста режима.
    private static string VersionOf(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var text = info.ProductVersion ?? info.FileVersion ?? "";
            var plus = text.IndexOf('+');
            return plus > 0 ? text.Substring(0, plus) : text;
        }
        catch
        {
            return "";
        }
    }
}
