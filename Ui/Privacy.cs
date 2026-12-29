/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using SiaGlobe.UI.Kit;

namespace SiaDeskServer.Ui;

/// <summary>
/// Положительная приватность SiaGlobe.UI.Standard: showSensitive=false — чувствительные
/// данные (адреса, порты, логины, пути, номер сервера) скрыты маской; true — человек сам
/// разрешил показ. Маска действует только на отображение, рабочие значения остаются в Draft.
/// </summary>
public static class Privacy
{
    public const string OptionId = "showSensitive";

    public static bool IsShown(SiaUiRuntime? runtime = null)
    {
        var ui = runtime ?? SiaUiBootstrap.Current;
        if (ui is null) return false;
        try
        {
            return ui.GetOptionValue(OptionId) is JsonValue value &&
                   value.TryGetValue<bool>(out bool shown) && shown;
        }
        catch
        {
            return false;
        }
    }

    public static bool Hidden(SiaUiRuntime? runtime = null) => !IsShown(runtime);

    /// <summary>Адрес: 192.168.100.128 → 192.168.***.***; localhost/127.* не скрываются.</summary>
    public static string Ip(string? host)
    {
        var value = (host ?? "").Trim();
        if (value.Length == 0) return "";
        if (value is "localhost" or "::1" || value.StartsWith("127.", StringComparison.Ordinal)) return value;

        var parts = value.Split('.');
        if (parts.Length >= 2 && parts.Length <= 4
            && parts.All(p => p.Length > 0 && p.Length <= 3 && p.All(char.IsDigit)))
        {
            var keep = Math.Min(2, parts.Length);
            var masked = parts.Take(keep).ToList();
            for (var i = keep; i < parts.Length; i++) masked.Add("***");
            return string.Join(".", masked);
        }

        if (value.Contains(':'))
        {
            var v6 = value.Split(':').Where(p => p.Length > 0).ToArray();
            if (v6.Length >= 2) return v6[0] + ":" + v6[1] + ":*:*:*:*:*:*";
        }

        return Keep(value, 3);
    }

    /// <summary>IP или сеть CIDR: 198.51.100.0/24 → 198.51.***.***/24.</summary>
    public static string Network(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return "";
        var slash = text.IndexOf('/');
        if (slash < 0) return Ip(text);
        return Ip(text[..slash]) + text[slash..];
    }

    /// <summary>Список адресов через запятую/перенос строки: маскируется каждый элемент.</summary>
    public static string Networks(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return "";
        var items = text.Split(new[] { ',', '\n', '\r', ';' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(", ", items.Select(Network));
    }

    public static string NetworkList(IEnumerable<string> items)
        => string.Join(", ", items.Where(x => !string.IsNullOrWhiteSpace(x)).Select(Network));

    /// <summary>Порт: 48803 → 48***.</summary>
    public static string Port(int port)
        => port > 0 ? Keep(port.ToString(CultureInfo.InvariantCulture), 2) : "";

    public static string Port(string? raw)
        => int.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
            ? Port(port)
            : HiddenValue(raw);

    /// <summary>Адрес с портом: 192.168.1.5:48803 → 192.168.***.***:48***.</summary>
    public static string Address(string? address)
    {
        var text = (address ?? "").Trim();
        if (text.Length == 0) return "";
        var colon = text.LastIndexOf(':');
        if (colon <= 0) return Ip(text);
        return Ip(text[..colon]) + ":" + Port(text[(colon + 1)..]);
    }

    /// <summary>Логин не показывает ни буквы: «***».</summary>
    public static string Login(string? value)
        => string.IsNullOrWhiteSpace(value) || value.Trim() is "—" ? (value?.Trim() ?? "") : "***";

    /// <summary>Секретный ключ/пароль: единый маркер стандарта «•••».</summary>
    public static string Secret(string? value)
        => string.IsNullOrWhiteSpace(value) ? "" : "•••";

    /// <summary>Локальный путь: единый маркер «•••».</summary>
    public static string Path(string? value, string placeholder = "•••")
        => string.IsNullOrWhiteSpace(value) ? "" : placeholder;

    /// <summary>Номер установки/книги: время создания скрыто, середина и хвост видны.</summary>
    public static string BookId(string? id)
    {
        var value = (id ?? "").Trim();
        if (value.Length == 0) return "";
        var parts = value.Split('-');
        if (parts.Length != 6) return Keep(value, 4);
        return new string('*', parts[0].Length) + "-" + parts[1] + "-****-****-****-" + parts[5];
    }

    public static string Id(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return "";
        var parts = text.Split('-');
        if (parts.Length == 5) return parts[0] + "-****-****-****-" + parts[4];
        return Keep(text, 4);
    }

    private static string HiddenValue(string? value)
        => string.IsNullOrWhiteSpace(value) ? "" : "•••";

    private static string Keep(string value, int keep)
    {
        if (value.Length == 0) return "";
        if (value.Length <= keep) return new string('*', Math.Max(3, value.Length));
        return value[..keep] + "***";
    }
}
