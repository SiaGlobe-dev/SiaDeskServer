/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;

namespace SiaDeskServer;

/// <summary>Итог попытки открыть универсальный установщик SiaSetup.</summary>
internal sealed record SetupLaunchResult(bool Started, bool Missing, string? Error, string SetupPath);

/// <summary>
/// Единственный вход обновления SiaDeskServer и его службы: открыть универсальный
/// SiaSetup-CORE-SIADESK.exe из родительской папки комплекта без параметров.
/// SiaSetup сам проверит GitHub и Sia Store, покажет версии и обновит выбранное;
/// остановка и возврат службы с нужным UAC выполняются внутри него.
/// </summary>
internal static class SetupLauncher
{
    public const string SetupFileName = "SiaSetup-CORE-SIADESK.exe";

    /// <summary>
    /// Ожидаемый путь: <родитель папки SiaDeskServer>\SiaSetup-CORE-SIADESK.exe.
    /// Для этой установки — C:\SiaGlobe\CORE-SIADESK\SiaSetup-CORE-SIADESK.exe;
    /// в пользовательском комплекте D:\Harness\SiaDesk — файл рядом с SiaDeskServer.
    /// </summary>
    public static string SetupPath
    {
        get
        {
            var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Directory.GetParent(appDir)?.FullName ?? appDir;
            return Path.Combine(parent, SetupFileName);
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
