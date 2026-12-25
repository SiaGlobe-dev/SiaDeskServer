/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace SiaDeskServer;

/// Правила брандмауэра Windows для SiaDeskService.
/// Нужны, чтобы к ПК можно было подключиться, даже когда сеть помечена как
/// «Не частная» (Public): открываем входящий порт и самой программе-службе
/// разрешаем входящий трафик для профилей public,private.
internal static class Firewall
{
    /// Открыть входящий TCP-порт для профилей public,private.
    public static async Task<string> AllowPortAsync(int port)
    {
        var name = "SiaDeskService порт " + port;
        await DeleteRuleAsync(name);

        var args =
            "advfirewall firewall add rule name=\"" + name + "\" dir=in action=allow protocol=TCP " +
            "localport=" + port + " profile=public,private";

        return await ApplyAsync(args, "Открыт порт " + port + " (Public + Private)");
    }

    /// Разрешить входящий трафик самой службе (любой порт).
    public static async Task<string> AllowExeAsync(string exe)
    {
        var name = "SiaDeskService программа";
        await DeleteRuleAsync(name);

        var args =
            "advfirewall firewall add rule name=\"" + name + "\" dir=in action=allow " +
            "program=\"" + exe + "\" profile=public,private";

        return await ApplyAsync(args, "Программа разрешена в брандмауэре (Public + Private)");
    }

    /// Пересоздаём правило, чтобы не было дублей и ошибки «уже есть».
    private static async Task DeleteRuleAsync(string name)
    {
        await RunAsync("advfirewall firewall delete rule name=\"" + name + "\"", elevate: false);
    }

    private static async Task<string> ApplyAsync(string args, string success)
    {
        var result = await RunAsync(args, elevate: false);

        // Интерфейс обычно работает не от администратора: тогда просим права
        // у Windows (появится запрос) и выполняем то же правило ещё раз.
        if (!result.Ok)
        {
            var elevated = await RunAsync(args, elevate: true);
            if (elevated.Ok) return success + ".";
            return "Не удалось изменить правила: " + elevated.Text;
        }

        return success + ".";
    }

    private static async Task<(bool Ok, string Text)> RunAsync(string args, bool elevate)
    {
        try
        {
            var start = new ProcessStartInfo("netsh.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = elevate,
                WorkingDirectory = AppContext.BaseDirectory
            };

            if (elevate) start.Verb = "runas";
            else
            {
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
            }

            using var process = Process.Start(start);
            if (process is null) return (false, "не удалось запустить netsh");

            var text = "";
            if (!elevate)
            {
                text = (await process.StandardError.ReadToEndAsync()).Trim();
                var output = (await process.StandardOutput.ReadToEndAsync()).Trim();
                if (text.Length == 0) text = output;
            }

            await process.WaitForExitAsync();

            if (process.ExitCode == 0) return (true, "");
            return (false, text.Length > 0 ? text : "netsh завершился с кодом " + process.ExitCode);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
