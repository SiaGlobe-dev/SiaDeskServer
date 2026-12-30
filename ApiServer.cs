/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SiaDeskServer.Ui;
using SiaGlobe.UI.Kit;

namespace SiaDeskServer;

/// Локальное API программы настройки: состояние окна и снимок всего окна.
/// GET /api/ping        — проверка живости
/// GET /api/state       — размеры, позиция, состояние окна
/// GET /api/screenshot  — сохранить PNG всего окна рядом с exe и вернуть путь
public static class ApiServer
{
    private static int _port = 48956;
    private static int _commandCount;

    /// <summary>Счётчик фактически обработанных локальных IPC-запросов для статуса в настройках.</summary>
    public static int CommandCount => Volatile.Read(ref _commandCount);

    public static void Start(Window window)
    {
        _port = ReadPort();

        var thread = new Thread(() => Run(window)) { IsBackground = true, Name = "template-api" };
        thread.Start();
    }

    private static int ReadPort()
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (File.Exists(file))
            {
                var json = File.ReadAllText(file);
                var marker = "\"port\"";
                var at = json.IndexOf(marker, StringComparison.Ordinal);
                if (at >= 0)
                {
                    var colon = json.IndexOf(':', at);
                    var digits = "";
                    for (var i = colon + 1; i < json.Length; i++)
                    {
                        var ch = json[i];
                        if (char.IsDigit(ch)) digits += ch;
                        else if (digits.Length > 0) break;
                    }
                    if (int.TryParse(digits, out var port) && port > 0) return port;
                }
            }
        }
        catch { }
        return 48956;
    }

    private static void Run(Window window)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:" + _port + "/");
        try { listener.Start(); }
        catch (Exception ex) { Program.Log("api start error: " + ex.Message); return; }

        Program.Log("api on " + _port);

        while (true)
        {
            HttpListenerContext ctx;
            try { ctx = listener.GetContext(); }
            catch { return; }

            try
            {
                Interlocked.Increment(ref _commandCount);
                var path = ctx.Request.Url?.AbsolutePath ?? "/";
                string body;

                switch (path)
                {
                    case "/api/section":
                        body = "{\"ok\":" + (Dispatcher.UIThread.Invoke(() => MainWindow.ShowSection(ctx.Request.QueryString["name"] ?? "")) ? "true" : "false") + "}";
                        break;

                    case "/api/show":
                        Dispatcher.UIThread.Invoke(() => MainWindow.BringToFront());
                        body = "{\"ok\":true}";
                        break;

                    case "/api/refresh":
                        Dispatcher.UIThread.Invoke(() => MainWindow.RefreshAll());
                        body = "{\"ok\":true}";
                        break;
                    case "/api/firewall":
                    {
                        // Те же правила, что и кнопками: открыть порт или разрешить программу.
                        var action = ctx.Request.QueryString["action"] ?? "port";
                        var exe = ServerApi.ServerExePath();
                        var message = action == "exe" && exe is not null
                            ? Firewall.AllowExeAsync(exe).GetAwaiter().GetResult()
                            : Firewall.AllowPortAsync(AppInfo.ServerPort).GetAwaiter().GetResult();
                        body = "{\"ok\":true,\"message\":\"" +
                               message.Replace("\\", "\\\\").Replace("\"", "'") + "\"}";
                        break;
                    }

                    case "/api/ping":
                        body = "{\"ok\":true}";
                        break;

                    case "/api/state":
                        body = Dispatcher.UIThread.Invoke(() => State(window));
                        break;

                    // Отдать данные буфера немедленно (проверка и «вставить сейчас»).
                    case "/api/clip/provide":
                        ClipboardHost.ProvideNow();
                        body = "{\"ok\":true}";
                        break;

                    case "/api/clip/write":
                    {
                        var packet = ctx.Request.QueryString["packet"] ?? "";
                        var dir = ctx.Request.QueryString["dir"] ?? "";

                        _ = ClipAgent.WriteForCheckAsync(packet, dir);
                        body = "{\"ok\":true}";
                        break;
                    }

                case "/api/clip/poll":
                        ClipAgent.PollAsync().GetAwaiter().GetResult();
                        body = "{\"ok\":true}";
                        break;

                    case "/api/clip/send":
                        body = "{\"ok\":true,\"result\":\"" +
                               ClipAgent.SendMyClipboardAsync().GetAwaiter().GetResult().Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
                        break;

                    case "/api/clip/auto":
                        {
                            var mode = ctx.Request.QueryString["on"] ?? "";
                            var on = ClipAgent.SetAutoSend(mode == "1" || mode == "true");
                            body = "{\"ok\":true,\"auto_send\":" + (on ? "true" : "false") + "}";
                            break;
                        }

                    // Демо: анимацию рисует служба (Rust). Здесь только включаем её —
                    // картинку служба отдаёт сама, и её же видит клиент в потоке.
                    case "/api/clip/demo":
                        body = "{\"ok\":true,\"result\":\"" +
                               ClipAgent.DemoAsync(true).GetAwaiter().GetResult().Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
                        break;

                    case "/api/clip/demo/off":
                        body = "{\"ok\":true,\"result\":\"" +
                               ClipAgent.DemoAsync(false).GetAwaiter().GetResult().Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
                        break;

                    case "/api/screenshot":
                        body = Dispatcher.UIThread.Invoke(() => Screenshot(Pick(window, ctx)));
                        break;

                    // Рендер окна средствами Avalonia для живых проверок темы и локализации.
                    case "/api/render":
                        body = Dispatcher.UIThread.Invoke(() => Render(Pick(window, ctx)));
                        break;

                    case "/api/app-settings":
                        Dispatcher.UIThread.Post(() => (window as MainWindow)?.OpenSettings());
                        body = "{\"ok\":true}";
                        break;

                    // Локальная диагностика той же настройки, что у галочки «Показывать ID сервера».
                    // Без параметра только читает состояние; on=1|0 переключает и сохраняет.
                    case "/api/show-instance-id":
                    {
                        var raw = ctx.Request.QueryString["on"] ?? "";
                        if (raw.Length > 0)
                        {
                            var on = raw == "1" || raw.Equals("true", StringComparison.OrdinalIgnoreCase);
                            Dispatcher.UIThread.Invoke(() => UiPreferences.SetShowInstanceId(on));
                        }
                        body = "{\"ok\":true,\"show_instance_id\":" + (UiPreferences.ShowInstanceId ? "true" : "false") + "}";
                        break;
                    }

                    // Штатный глазик приватности и положительная опция showSensitive:
                    // без on — только состояние; on=1|0 — тот же путь, что у кнопки в шапке и чекбокса.
                    case "/api/privacy":
                    {
                        var raw = ctx.Request.QueryString["on"] ?? "";
                        body = Dispatcher.UIThread.Invoke(() =>
                        {
                            var ui = SiaUiBootstrap.Current;
                            if (ui is null) return "{\"ok\":false,\"error\":\"ui runtime not ready\"}";
                            if (raw is "0" or "1")
                                ui.SetOptionValue("showSensitive", JsonValue.Create(raw == "1"));
                            return (window as MainWindow)?.PrivacyStateJson() ?? "{\"ok\":false,\"error\":\"нет главного окна\"}";
                        });
                        break;
                    }

                    case "/api/close-aux":
                        Dispatcher.UIThread.Invoke(() =>
                        {
                            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
                                foreach (var aux in life.Windows.Where(w => !ReferenceEquals(w, window) && w.IsVisible).ToList())
                                    aux.Close();
                        });
                        body = "{\"ok\":true}";
                        break;

                    case "/api/theme":
                    {
                        var requested = ctx.Request.QueryString["id"] ?? "luma-1";
                        var ui = SiaUiBootstrap.Current;
                        if (ui is null)
                        {
                            body = "{\"ok\":false,\"error\":\"ui runtime not ready\"}";
                            break;
                        }
                        Dispatcher.UIThread.Invoke(() => ui.SetTheme(requested));
                        body = "{\"ok\":true,\"theme\":\"" + ui.State.ThemeId + "\"}";
                        break;
                    }

                    case "/api/language":
                    {
                        var requested = ctx.Request.QueryString["code"] ?? "ru";
                        var ui = SiaUiBootstrap.Current;
                        if (ui is null)
                        {
                            body = "{\"ok\":false,\"error\":\"ui runtime not ready\"}";
                            break;
                        }
                        Dispatcher.UIThread.Invoke(() => ui.SetLanguage(requested));
                        body = "{\"ok\":true,\"language\":\"" + ui.State.Language + "\"}";
                        break;
                    }

                    // Локальная диагностика тех же регуляторов, что в ядровом окне настроек:
                    // размер шрифта (BaseFontSize 14–32) и Zoom (0.8–1.4), изменения сохраняются.
                    case "/api/font":
                    {
                        var ui = SiaUiBootstrap.Current;
                        if (ui is null || !double.TryParse(ctx.Request.QueryString["size"], NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
                        {
                            body = "{\"ok\":false,\"error\":\"size required\"}";
                            break;
                        }
                        Dispatcher.UIThread.Invoke(() => ui.SetBaseFontSize(size));
                        body = "{\"ok\":true,\"font_size\":" + ui.State.FontSize.ToString(CultureInfo.InvariantCulture) + "}";
                        break;
                    }

                    case "/api/zoom":
                    {
                        var ui = SiaUiBootstrap.Current;
                        if (ui is null || !double.TryParse(ctx.Request.QueryString["value"], NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom))
                        {
                            body = "{\"ok\":false,\"error\":\"value required\"}";
                            break;
                        }
                        Dispatcher.UIThread.Invoke(() => ui.SetZoom(zoom));
                        body = "{\"ok\":true,\"zoom\":" + ui.State.Zoom.ToString(CultureInfo.InvariantCulture) + "}";
                        break;
                    }

                    // Диагностика прокрутки реального корня shell и внутреннего ScrollViewer
                    // ядровых настроек: чтение Offset/Extent/Viewport и установка смещения.
                    case "/api/ui-scroll":
                    {
                        var mw = window as MainWindow;
                        string target = ctx.Request.QueryString["target"] ?? "root";
                        bool hasX = double.TryParse(ctx.Request.QueryString["x"], NumberStyles.Float, CultureInfo.InvariantCulture, out double wantX);
                        bool hasY = double.TryParse(ctx.Request.QueryString["y"], NumberStyles.Float, CultureInfo.InvariantCulture, out double wantY);
                        body = Dispatcher.UIThread.Invoke(() =>
                        {
                            ScrollViewer? sv = target == "settings"
                                ? mw?.CurrentSettingsWindow?.SettingsScrollViewer
                                : mw?.RootScrollViewer;
                            if (sv is null) return "{\"ok\":false,\"error\":\"scroll target unavailable\"}";
                            double maxX = Math.Max(0, sv.Extent.Width - sv.Viewport.Width);
                            double maxY = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
                            if (hasX || hasY)
                            {
                                double ox = hasX ? Math.Clamp(wantX, 0, maxX) : Math.Clamp(sv.Offset.X, 0, maxX);
                                double oy = hasY ? Math.Clamp(wantY, 0, maxY) : Math.Clamp(sv.Offset.Y, 0, maxY);
                                sv.Offset = new Vector(ox, oy);
                            }
                            string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
                            return "{\"ok\":true,\"target\":\"" + target + "\",\"offset_x\":" + F(sv.Offset.X) + ",\"offset_y\":" + F(sv.Offset.Y) +
                                   ",\"extent_width\":" + F(sv.Extent.Width) + ",\"extent_height\":" + F(sv.Extent.Height) +
                                   ",\"viewport_width\":" + F(sv.Viewport.Width) + ",\"viewport_height\":" + F(sv.Viewport.Height) +
                                   ",\"max_x\":" + F(maxX) + ",\"max_y\":" + F(maxY) + "}";
                        });
                        break;
                    }

                    // Тот же путь, что у иконки обновления ICON-001 в шапке: команда манифеста
                    // updates.check → SiaShellWindow.InvokeCommand → DeskProgramHost → SetupLauncher.
                    case "/api/update-check":
                    {
                        Dispatcher.UIThread.Invoke(() => (window as MainWindow)?.InvokeCommand("updates.check"));
                        body = "{\"ok\":true}";
                        break;
                    }

                    default:
                        body = "{\"ok\":false,\"error\":\"unknown path\"}";
                        break;
                }

                var bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.OutputStream.Close();
            }
            catch (Exception ex)
            {
                try
                {
                    var bytes = Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}");
                    ctx.Response.ContentLength64 = bytes.Length;
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.OutputStream.Close();
                }
                catch { }
            }
        }
    }

    private static string State(Window window)
    {
        var p = window.Position;
        var b = window.Bounds;
        return "{\"ok\":true,\"x\":" + p.X + ",\"y\":" + p.Y +
               ",\"width\":" + (int)b.Width + ",\"height\":" + (int)b.Height +
               ",\"state\":\"" + window.WindowState + "\"}";
    }

    private static Window Pick(Window main, HttpListenerContext ctx)
    {
        var which = (ctx.Request.QueryString["window"] ?? "").ToLowerInvariant();
        if (which == "aux" && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
        {
            var aux = life.Windows.LastOrDefault(w => w.IsVisible && !ReferenceEquals(w, main));
            if (aux is not null) return aux;
        }
        return main;
    }

    /// <summary>Окно, нарисованное самой Avalonia: снимок не зависит от DPI и PrintWindow.</summary>
    private static string Render(Window window)
    {
        try
        {
            var width = (int)Math.Round(window.Bounds.Width);
            var height = (int)Math.Round(window.Bounds.Height);
            if (width <= 0 || height <= 0)
                return "{\"ok\":false,\"error\":\"окно ещё не разложено\"}";

            var root = window.Content as Control ?? window;
            var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(root);
            var file = Path.Combine(AppContext.BaseDirectory, "render_main.png");
            bitmap.Save(file, new PngBitmapEncoderOptions());
            Program.Log("render: " + file + " (" + width + "x" + height + ")");
            return "{\"ok\":true,\"path\":\"" + file.Replace("\\", "\\\\") +
                   "\",\"width\":" + width + ",\"height\":" + height + "}";
        }
        catch (Exception ex)
        {
            return "{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}";
        }
    }

    /// Снимок всего окна — средствами Avalonia, без внешних зависимостей.
    private static string Screenshot(Window window)
    {
        try
        {
            var width = (int)Math.Round(window.Bounds.Width);
            var height = (int)Math.Round(window.Bounds.Height);
            if (width <= 0 || height <= 0)
                return "{\"ok\":false,\"error\":\"окно ещё не разложено\"}";

            // Снимаем ВСЁ окно вместе с нарисованной панелью: PrintWindow + BMP (без внешних пакетов).
            var file = Path.Combine(AppContext.BaseDirectory, "screenshot.bmp");
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return "{\"ok\":false,\"error\":\"нет окна\"}";

            if (!Shot.Capture(handle, file))
                return "{\"ok\":false,\"error\":\"не удалось снять окно\"}";

            Program.Log("screenshot: " + file + " (" + width + "x" + height + ")");
            return "{\"ok\":true,\"path\":\"" + file.Replace("\\", "\\\\") + "\",\"width\":" + width + ",\"height\":" + height + "}";
        }
        catch (Exception ex)
        {
            Program.Log("screenshot error: " + ex.Message);
            return "{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}";
        }
    }
}
