/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using SiaDeskServer.Ui;
using SiaGlobe.UI.Kit.Contracts;

namespace SiaDeskServer;

/// <summary>
/// Прикладная часть SiaDeskServer для SiaGlobe.UI.Kit: метаданные установки,
/// локализация, счётчик локального API и штатный запуск SiaUpdater.
/// </summary>
public sealed class DeskProgramHost : ISiaProgramHost
{
    public string ApplicationId => AppInfo.Name;
    public string Version => AppInfo.Version;
    public string BuildMode => AppInfo.Build;
    public string BuildTime => AppInfo.BuildTime;
    public string BookNumber => MaskBook(AppInfo.BookNumber);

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

        var error = SelfUpdater.Launch();
        if (error is not null)
        {
            Program.Log("шапка: обновление SiaDeskServer — " + error);
            return error;
        }

        Program.Log("шапка: открыли SiaUpdater для SiaDeskServer — обновление запустит человек");
        return Localizer.Instance["header.update_opened"];
    }

    /// <summary>Номер установки в настройках показывается частично: время создания скрыто.</summary>
    private static string MaskBook(string value)
    {
        var parts = value.Split('-');
        if (parts.Length == 6)
            return new string('*', parts[0].Length) + "-" + parts[1] + "-****-****-****-" + parts[5];
        return value.Length == 0 ? "—" : "***";
    }
}
