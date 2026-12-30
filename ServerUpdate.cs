/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Threading.Tasks;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

/// Обновление службы SiaDeskService через тот же универсальный SiaSetup, что и
/// остальные программы комплекта: он сам остановит службу, заменит файлы,
/// запросит нужный UAC и вернёт службу в работу, если она работала до обновления.
/// Отдельного SiaUpdater и ручной остановки службы из пульта больше нет.
internal static class ServerUpdate
{
    /// Служебный запуск --update-server: открыть SiaSetup и дождаться факта запуска окна.
    /// Сама установка идёт только после выбора и подтверждения человеком в SiaSetup.
    public static Task<string?> UpdateAsync(Action<string> say)
    {
        say("открываем универсальный SiaSetup…");
        var error = ErrorText(SetupLauncher.Launch());
        if (error is not null) say(error);
        return Task.FromResult(error);
    }

    /// Кнопка обновления службы: открыть SiaSetup без параметров. Он покажет версии
    /// всего комплекта, а установку человек запускает сам. null — окно открыто.
    public static string? Launch()
    {
        return ErrorText(SetupLauncher.Launch());
    }

    private static string? ErrorText(SetupLaunchResult result)
    {
        var loc = Localizer.Instance;
        if (result.Missing) return loc.Format("settings.sia_setup_missing", result.SetupPath);
        if (!result.Started) return loc.Format("settings.sia_setup_failed", result.SetupPath, result.Error ?? "неизвестная ошибка");
        return null;
    }
}
