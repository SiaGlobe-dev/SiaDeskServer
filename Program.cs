/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Threading;
using Avalonia;

namespace SiaDeskServer;

/// Вход в программу.
internal static class Program
{
    /// Одна копия на ПК: настройка службы — не то, что нужно открывать дважды.
    private static Mutex? _one;

    [STAThread]
    public static void Main(string[] args)
    {
        // Служебный запуск без окна: поставить и запустить службу из папки рядом — и выйти.
        if (Array.IndexOf(args, "--enable-server") >= 0)
        {
            var error = MainWindow.EnableAsync().GetAwaiter().GetResult();
            Log(error is null ? "включение управления: готово" : "включение управления: ОШИБКА — " + error);
            Environment.ExitCode = error is null ? 0 : 1;
            return;
        }

        // Служебный запуск без окна: обновить службу через SiaUpdater и выйти.
        // Нужен, чтобы проверять обновление из командной строки и по расписанию.
        if (Array.IndexOf(args, "--update-server") >= 0)
        {
            var error = ServerUpdate.UpdateAsync(Log).GetAwaiter().GetResult();
            Log(error is null ? "обновление службы: готово" : "обновление службы: ОШИБКА — " + error);
            Environment.ExitCode = error is null ? 0 : 1;
            return;
        }

        _one = new Mutex(true, "SiaDeskServer_SingleInstance", out var first);
        if (!first)
        {
            // Программа уже открыта: просим её показать окно (а не молчим).
            Log("вторая копия — просим показать окно");
            ShowRunning();
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("ОШИБКА: " + e.ExceptionObject);

        // Номер сервера — уникальный код этой установки (UNIX-GUID). Проверяем ДО окна:
        // нет в конфиге или испорчен — создаём и записываем, чтобы он был всегда.
        try { AppInfo.EnsureBookNumber(); }
        catch (Exception ex) { Log("номер сервера: " + ex.Message); }

        // Настройки экосистемы читаем ДО окна: панель и форма стартуют с ними.
        try { SiaSettingsKit.SettingsKit.Load(AppContext.BaseDirectory); }
        catch (Exception ex) { Log("настройки: " + ex.Message); }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log("СТАРТ: " + ex);
            throw;
        }
    }

    /// Просьба к уже запущенной копии: поднять окно.
    private static void ShowRunning()
    {
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            http.GetAsync("http://127.0.0.1:" + AppInfo.Port + "/api/show").GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Log("показать окно: " + ex.Message);
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    public static void Log(string message)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "siadesk_server_gui.log"),
                "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
        }
        catch { }
    }
}
