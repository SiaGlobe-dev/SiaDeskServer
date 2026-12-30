/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using SiaDeskServer.Ui;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Contracts;

namespace SiaDeskServer;

/// <summary>
/// Прикладная часть SiaDeskServer для SiaGlobe.UI.Kit: метаданные установки,
/// локализация, счётчик локального API и штатный запуск универсального SiaSetup.
/// </summary>
public sealed class DeskProgramHost : ISiaProgramHost
{
    /// <summary>Ошибка запуска SiaSetup для видимого уведомления в главном окне.</summary>
    public event Action<string, string>? UpdateWarning;

    public string ApplicationId => AppInfo.Name;
    public string Version => AppInfo.Version;
    public string BuildMode => AppInfo.Build;
    public string BuildTime => AppInfo.BuildTime;
    public string BookNumber => Privacy.Hidden()
        ? MaskBook(AppInfo.BookNumber)
        : (AppInfo.BookNumber.Length > 0 ? AppInfo.BookNumber : "—");

    public string GetText(string key) => Localizer.Instance[key];
    public string FormatText(string key, params object[] args) => Localizer.Instance.Format(key, args);
    public void SetLanguage(string language) => Localizer.Instance.SetLanguage(language, persist: false);

    public string PipeName => "sia.deskserver";
    public int CommandCount => ApiServer.CommandCount;

    // Ядро читает CommandCount по своему таймеру; отдельного канала счётчика у DS нет.
    public event Action<int>? CommandCountChanged { add { } remove { } }

    /// <summary>Штатный вход обновления — иконка ICON-001 в шапке (команда updates.check).</summary>
    public string? ExecuteCommand(string command)
    {
        if (command != SiaBuiltInCommands.UpdatesCheck) return null;

        var loc = Localizer.Instance;
        var result = SetupLauncher.Launch();
        if (result.Missing)
        {
            var message = loc.Format("settings.sia_setup_missing", result.SetupPath);
            Program.Log("шапка: " + message);
            UpdateWarning?.Invoke(loc["settings.sia_setup_missing_title"], message);
            return null;
        }
        if (!result.Started)
        {
            var message = loc.Format("settings.sia_setup_failed", result.SetupPath, result.Error ?? "неизвестная ошибка");
            UpdateWarning?.Invoke(loc["settings.sia_setup_failed_title"], message);
            return null;
        }

        Program.Log("шапка: открыт универсальный SiaSetup для SiaDeskServer — обновление запускает человек");
        return loc["header.update_opened"];
    }

    /// <summary>Номер установки в настройках показывается частично: время создания скрыто.</summary>
    private static string MaskBook(string value)
    {
        if (value.Length == 0) return "—";
        return Privacy.BookId(value);
    }
}
