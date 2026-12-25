/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;

namespace SiaDeskServer;

/// Куда человек вставил: папка окна Проводника по HWND или рабочий стол.
/// Так же, как это делал старый SiaDesk (Shell.Application → Document.Folder.Self.Path).
internal static class WinTarget
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, StringBuilder name, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    private const uint GW_OWNER = 4;

    private const uint GA_ROOT = 2;

    public static string ClassOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";

        var builder = new StringBuilder(256);
        GetClassNameW(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    /// Папка, в которую вставят: по окну, которое было активным при вставке.
    /// null — вставка не в папку (Word, чат, браузер).
    public static string? TargetFor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) hwnd = GetForegroundWindow();

        var root = hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GA_ROOT);
        var target = root != IntPtr.Zero ? root : hwnd;

        var cls = ClassOf(target);

        // Рабочий стол: путь берём у пользователя, Проводник не нужен.
        if (cls is "Progman" or "WorkerW")
        {
            var desktop = DesktopPath();
            if (desktop is not null) return desktop;
        }

        // В момент вставки активным может быть меню (#32768) — тогда папка
        // находится у его владельца. Пробуем несколько кандидатов сразу.
        var candidates = new List<long> { target.ToInt64() };

        var owner = GetWindow(target, GW_OWNER);
        if (owner != IntPtr.Zero) candidates.Add(owner.ToInt64());

        if (hwnd != IntPtr.Zero) candidates.Add(hwnd.ToInt64());

        var result = ExplorerPathFor(candidates);

        Program.Log("проводник: окно " + target.ToInt64() + " (" + cls + "), владелец " +
                    (owner == IntPtr.Zero ? "нет" : owner.ToInt64().ToString()) +
                    " → " + (result ?? "папка не определена"));

        return result;
    }

    public static string? TargetFolder() => TargetFor(GetForegroundWindow());

    /// Путь папки окна Проводника.
    ///
    /// ВАЖНО: программа настройки запущена с правами администратора, а такой процесс
    /// через Shell.Application НЕ ВИДИТ окон обычного Проводника (проверено: пустой
    /// список). Поэтому запрос уходит через explorer.exe: он запускает наш скрипт
    /// с обычными правами, и тот уже видит все окна папок.
    public static string? ExplorerPathFor(IntPtr hwnd) => ExplorerPathFor(new List<long> { hwnd.ToInt64() });

    public static string? ExplorerPathFor(List<long> handles)
    {
        if (handles.Count == 0) return null;

        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SiaDesk", "Target");

            Directory.CreateDirectory(dir);

            // Подчищаем старые файлы от прошлых запусков.
            try
            {
                foreach (var old in Directory.GetFiles(dir).Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-5)))
                {
                    try { File.Delete(old); } catch { }
                }
            }
            catch { }

            var stamp = Guid.NewGuid().ToString("N");
            var ps1 = Path.Combine(dir, "lookup_" + stamp + ".ps1");
            var vbs = Path.Combine(dir, "run_" + stamp + ".vbs");
            var output = Path.Combine(dir, "out_" + stamp + ".txt");

            var script = string.Join(Environment.NewLine, new[]
            {
                "[Console]::OutputEncoding=[Text.Encoding]::UTF8",
                "$ErrorActionPreference='SilentlyContinue'",
                "$cands=@(" + string.Join(",", handles.Select(h => "[int64]" + h)) + ")",
                "$sh=New-Object -ComObject Shell.Application",
                "$found=''",
                "foreach($w in $sh.Windows()){ if($cands -contains [int64]$w.HWND){ $found=$w.Document.Folder.Self.Path; break } }",
                "if(-not $found){ foreach($w in $sh.Windows()){ if($w.Document){ $found=$w.Document.Folder.Self.Path; break } } }",
                "$found | Out-File -FilePath '" + output + "' -Encoding UTF8"
            });

            File.WriteAllText(ps1, script);

            // Запуск БЕЗ окна: wscript с нулевым стилем окна.
            // Через explorer.exe — чтобы процесс был с обычными правами,
            // иначе (из-под администратора) окна Проводника не видны.
            File.WriteAllText(vbs,
                "Set sh = CreateObject(\"WScript.Shell\")" + Environment.NewLine +
                "sh.Run \"powershell -NoProfile -ExecutionPolicy Bypass -File \"\"" + ps1 + "\"\"\", 0, False" + Environment.NewLine);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + vbs + "\"")
            {
                UseShellExecute = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
            });

            for (var i = 0; i < 20 && !File.Exists(output); i++) System.Threading.Thread.Sleep(250);
            var result = "";

            if (File.Exists(output))
            {
                try { result = File.ReadAllText(output).Trim(); } catch { }
            }

            try { File.Delete(vbs); } catch { }
            try { File.Delete(ps1); } catch { }
            try { File.Delete(output); } catch { }

            return result.Length > 0 && Directory.Exists(result) ? result : null;
        }
        catch (Exception ex)
        {
            Program.Log("проводник: " + ex.Message);
            return null;
        }
    }
    /// Рабочий стол текущего пользователя.
    public static string? DesktopPath()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile)) profile = Environment.GetEnvironmentVariable("USERPROFILE") ?? "";

        if (profile.Length > 0)
        {
            var desktop = Path.Combine(profile, "Desktop");
            if (Directory.Exists(desktop)) return desktop;
        }

        var viaShell = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Directory.Exists(viaShell) ? viaShell : null;
    }
}
