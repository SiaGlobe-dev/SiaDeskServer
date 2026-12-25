/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

/// <summary>
/// Запуск обновления самого пульта SiaDeskServer через SiaUpdater.exe рядом с ним.
/// Не путать с ServerUpdate: тот обновляет службу SiaDeskService по кнопке на вкладке состояния.
/// </summary>
internal static class SelfUpdater
{
    /// <summary>Открыть SiaUpdater с проверкой и окном выбора обновления. null — запуск удался.</summary>
    public static string? Launch()
    {
        var loc = Localizer.Instance;
        try
        {
            var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var updater = Path.Combine(dir, "SiaUpdater.exe");
            if (!File.Exists(updater))
                return loc["server.update.missing_updater"];

            var exe = Path.GetFileName(Environment.ProcessPath ?? "SiaDeskServer.exe");
            var args = "--check --id " + AppInfo.Name +
                       " --dir \"" + dir + "\"" +
                       " --exe \"" + exe + "\"" +
                       " --pid " + Environment.ProcessId +
                       " --version " + AppInfo.Version +
                       " --mode " + AppInfo.Build +
                       " --name \"" + AppInfo.Name + "\"" +
                       " --kill \"" + exe + "\" --log --show";

            Program.Log("обновление пульта: SiaUpdater " + args);

            Process.Start(new ProcessStartInfo(updater, args)
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return null;
        }
        catch (Exception ex)
        {
            Program.Log("обновление пульта: " + ex.Message);
            return loc["server.update.launch_error"] + ": " + ex.Message;
        }
    }
}
