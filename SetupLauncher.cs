/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;

namespace SiaDeskServer;

/// <summary>Итог попытки открыть универсальный установщик SiaSetup.</summary>
internal sealed record SetupLaunchResult(bool Started, bool Missing, string? Error, string SetupPath);

/// <summary>
/// Единственный вход обновления SiaDeskServer и его службы: открыть универсальный
/// Единственный SiaSetup.exe: сначала папка комплекта, затем все папки выше до корня диска.
/// SiaSetup сам проверит GitHub и Sia Store, покажет версии и обновит выбранное;
/// остановка и возврат службы с нужным UAC выполняются внутри него.
/// </summary>
internal static class SetupLauncher
{
    public const string SetupFileName = "SiaSetup.exe";

    /// <summary>
    /// Найденный путь к единственному универсальному установщику. Для штатной установки
    /// C:\SiaGlobe\CORE-SIADESK\SiaDeskServer\ это C:\SiaGlobe\SiaSetup.exe: папка
    /// CORE-SIADESK установщика не содержит, поэтому поиск поднимается вверх.
    /// </summary>
    public static string SetupPath
    {
        get
        {
            var appDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            var package = Directory.GetParent(appDir);
            for (var folder = package; folder is not null; folder = folder.Parent)
            {
                var candidate = Path.Combine(folder.FullName, SetupFileName);
                if (File.Exists(candidate)) return candidate;
            }
            return Path.Combine(package?.FullName ?? appDir, SetupFileName);
        }
    }

    public static SetupLaunchResult Launch()
    {
        var path = SetupPath;
        if (!File.Exists(path))
        {
            Program.Log("обновление: не найден универсальный установщик " + path);
            return new SetupLaunchResult(false, true, null, path);
        }

        try
        {
            var folder = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory;
            // Без --check и без SiaUpdater: человек видит обычное окно SiaSetup,
            // сам отмечает нужные программы и запускает установку.
            using var process = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = folder
            });
            if (process is null)
                return new SetupLaunchResult(false, false, "процесс установщика не создан", path);

            Program.Log("обновление: открыт универсальный SiaSetup " + path + " (без параметров, PID " + process.Id + ")");
            return new SetupLaunchResult(true, false, null, path);
        }
        catch (Exception ex)
        {
            Program.Log("обновление: не удалось открыть SiaSetup " + path + ": " + ex.Message);
            return new SetupLaunchResult(false, false, ex.Message, path);
        }
    }
}
