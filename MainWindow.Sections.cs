/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

public sealed partial class MainWindow
{
    // Поля состояния.
    private static Ellipse? _serviceDot;
    private static TextBlock? _serviceText;
    private static TextBlock? _srvInstalledText;
    private static TextBlock? _srvVersionText;
    private static TextBlock? _fwText;
    private static TextBlock? _versionText;
    private static TextBlock? _pcText;
    private static TextBlock? _portText;
    private static TextBlock? _modeText;
    private static TextBlock? _qualityText;
    private static TextBlock? _fpsText;
    private static TextBlock? _scaleText;
    private static TextBlock? _connsText;
    private static TextBlock? _uptimeText;
    private static TextBlock? _ownerText;
    private static TextBlock? _hintText;

    // Служба: по этим полям видно, нашлась ли служба в папке рядом и что она делает.
    private static bool _serviceBuiltWithReady;
    private static DispatcherTimer? _serviceTimer;

    // Журнал.
    private static TextBox? _logBox;

    // ===================== раздел «Состояние и служба» =====================

    private Control BuildStatus()
    {
        _serviceTimer?.Stop();
        _serviceTimer = null;

        var panel = new StackPanel { Spacing = 16 };
        _serviceBuiltWithReady = ServerApi.ServerExePath() is not null;

        panel.Children.Add(Heading(T("server.nav.status")));

        var card = Card(T("server.status.service_card"));
        var content = (StackPanel)card.Child!;

        _serviceDot = new Ellipse { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        _serviceDot.Themed(Shape.FillProperty, "FlGreenBrush");
        _serviceText = new TextBlock
        {
            Text = T("server.status.checking"),
            FontSize = S(18),
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        _serviceText.Themed(TextBlock.ForegroundProperty, "FlTextBrush");

        var state = new StackPanel { Orientation = Orientation.Horizontal };
        state.Children.Add(_serviceDot);
        state.Children.Add(_serviceText);
        content.Children.Add(state);

        _hintText = new TextBlock
        {
            Text = "",
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        };
        _hintText.Themed(TextBlock.ForegroundProperty, "FlWarnBrush");
        content.Children.Add(_hintText);

        // Установлена ли служба, какая версия и где лежит — видно сразу, без догадок.
        var serviceExe = ServerApi.ServerExePath();
        _srvInstalledText = AddRow(content, T("server.status.installed_label"), T("server.status.checking"));
        _srvVersionText = AddRow(content, T("server.status.service_version"), ServiceVersion(serviceExe));
        if (serviceExe is not null)
        {
            var folder = System.IO.Path.GetDirectoryName(serviceExe) ?? serviceExe;
            _serviceFolderText = AddRow(content, T("server.status.service_folder"),
                Privacy.Hidden() ? Privacy.Path(folder) : folder);
        }

        _versionText = AddRow(content, T("server.status.server_version"), "—");
        _pcText = AddRow(content, T("server.status.pc"), "—");

        // То, что человек диктует тому, кто подключается: адрес и порт.
        _addressText = AddRow(content, T("server.status.address"),
            Privacy.Hidden() ? Privacy.Address(ServerPack.Address) : ServerPack.Address);
        _portText = AddRow(content, T("server.status.port"), "—");
        _modeText = AddRow(content, T("server.status.mode"), "—");
        _qualityText = AddRow(content, T("server.status.quality"), "—");
        _fpsText = AddRow(content, T("server.status.fps"), "—");
        _scaleText = AddRow(content, T("server.status.scale"), "—");
        _connsText = AddRow(content, T("server.status.connections"), "—");
        _uptimeText = AddRow(content, T("server.status.uptime"), "—");
        _ownerText = AddRow(content, T("server.status.owner"), "—");

        panel.Children.Add(card);

        // Все кнопки — одной строкой с переносом, чтобы не срезались в узком окне.
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        Control Add(Control button)
        {
            button.Margin = new Thickness(0, 0, 10, 8);
            buttons.Children.Add(button);
            return button;
        }

        // Одна кнопка на запуск: ставим и запускаем службу из папки SiaDeskService рядом.
        var enable = Add(Action(T("server.status.btn.start"), async () => await RunEnableAsync()));
        ToolTip.SetTip(enable, T("server.status.btn.start_tip"));

        Add(ServiceButton("stop"));
        Add(ServiceButton("uninstall"));

        // Обновление — руками человека: открываем универсальный SiaSetup, он
        // проверит GitHub и Sia Store, покажет версии и сам обновит выбранное.
        var update = Add(Action(T("server.status.btn.updater"), async () =>
        {
            var result = SetupLauncher.Launch();
            if (result.Missing || !result.Started)
            {
                var loc = Localizer.Instance;
                var title = loc[result.Missing ? "settings.sia_setup_missing_title" : "settings.sia_setup_failed_title"];
                var text = result.Missing
                    ? loc.Format("settings.sia_setup_missing", result.SetupPath)
                    : loc.Format("settings.sia_setup_failed", result.SetupPath, result.Error ?? "неизвестная ошибка");
                await Message(title, text, error: true);
                return;
            }

            Program.Log("служба: открыт универсальный SiaSetup — обновление запускает человек");
            await Message(T("server.status.msg.update_title"), T("server.status.msg.updater_opened"));
        }, secondary: true));
        ToolTip.SetTip(update, T("server.status.btn.updater_tip"));

        Add(Action(T("server.status.btn.log"), () => ShowSection("log"), secondary: true));

        panel.Children.Add(buttons);

        // Раз в две секунды смотрим, появилась ли служба на диске (например, после
        // обновления через SiaSetup) — тогда раздел пересобираем.
        _serviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _serviceTimer.Tick += (_, _) =>
        {
            try
            {
                var ready = ServerApi.ServerExePath() is not null;
                if (ready != _serviceBuiltWithReady) RebuildStatusPanel();
            }
            catch { }
        };
        _serviceTimer.Start();

        return new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Кнопка действия со службой для горизонтальной строки.</summary>
    private Button ServiceButton(string action)
    {
        var stop = action == "stop";
        var text = T(stop ? "server.status.btn.stop" : "server.status.btn.uninstall");
        var tip = T(stop ? "server.status.btn.stop_tip" : "server.status.btn.uninstall_tip");

        var button = Action(text, async () =>
        {
            Program.Log("кнопка «" + text + "»: нажата");

            // Сначала просим сервер (он может быть уже службой SYSTEM).
            // Не вышло — запускаем его же с правами администратора (UAC).
            var error = await ServerApi.ServiceAsync(action);
            Program.Log("служба: " + action + " через сервер — " + (error ?? "ок"));

            if (error is not null)
            {
                error = await ServerApi.ServiceElevatedAsync(action);
                Program.Log("служба: " + action + " с правами администратора — " + (error ?? "ок"));
            }

            if (error is not null)
            {
                Program.Log("кнопка «" + text + "»: ошибка — " + error);
                await Message(T("server.status.msg.service_title"), error, error: true);
                return;
            }

            Program.Log("кнопка «" + text + "»: готово");
            await Message(T("server.status.msg.service_title"), T("server.msg.done_text"));
            await RefreshAsync(silent: false);
            RebuildStatusPanel();
        }, secondary: true);

        ToolTip.SetTip(button, tip);
        return button;
    }

    private TextBlock AddRow(StackPanel parent, string label, string value)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*") };

        var left = new TextBlock
        {
            Text = label,
            FontSize = S(15),
            VerticalAlignment = VerticalAlignment.Center
        }.Muted();

        var right = new TextBlock
        {
            Text = value,
            FontSize = S(15),
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        }.Body();

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        parent.Children.Add(grid);
        return right;
    }

    // ===================== раздел «Сеть и брандмауэр» =====================

    private Control BuildNetwork()
    {
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(Heading(T("server.nav.network")));

        // Адрес и порт службы относятся к сети, а не к качеству захвата.
        var address = Card(T("server.network.address_card"));
        var addressContent = (StackPanel)address.Child!;

        _portBox = new TextBox { Text = Draft.Port, FontSize = S(15), Width = 160 };
        _portBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building || Privacy.Hidden()) return;
            Draft.Port = _portBox?.Text ?? "";
        };
        _bindBox = new TextBox { Text = Draft.Bind, FontSize = S(15), Width = 200 };
        _bindBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building || Privacy.Hidden()) return;
            Draft.Bind = _bindBox?.Text ?? "";
        };

        var addressRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        addressRow.Children.Add(Field(T("server.settings.port"), _portBox));
        addressRow.Children.Add(Field(T("server.settings.bind"), _bindBox));
        addressContent.Children.Add(addressRow);

        var portNote = new TextBlock
        {
            Text = T("server.settings.port_note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        };
        portNote.Themed(TextBlock.ForegroundProperty, "FlWarnBrush");
        addressContent.Children.Add(portNote);

        panel.Children.Add(address);

        var card = Card(T("server.network.fw_card"));
        var content = (StackPanel)card.Child!;

        content.Children.Add(new TextBlock
        {
            Text = T("server.network.fw_note"),
            FontSize = S(15),
            TextWrapping = TextWrapping.Wrap
        }.Body());

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        var openPort = Action(T("server.network.btn.open_port"), async () => await FirewallPortAsync());
        openPort.Margin = new Thickness(0, 0, 10, 8);
        buttons.Children.Add(openPort);
        var allowApp = Action(T("server.network.btn.allow_app"), async () => await FirewallExeAsync(), secondary: true);
        allowApp.Margin = new Thickness(0, 0, 10, 8);
        buttons.Children.Add(allowApp);
        content.Children.Add(buttons);

        _fwText = new TextBlock
        {
            Text = T("server.network.fw_default"),
            FontSize = S(15),
            TextWrapping = TextWrapping.Wrap
        }.Body();
        content.Children.Add(_fwText);

        panel.Children.Add(card);

        var how = Card(T("server.network.how_card"));
        var howBody = (StackPanel)how.Child!;

        void Hint(string text) => howBody.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = S(15),
            TextWrapping = TextWrapping.Wrap
        }.Muted());

        Hint(TF("server.network.how.lan_fmt", AppInfo.ServerPort));
        Hint(TF("server.network.how.mikrotik_fmt", AppInfo.ServerPort, AppInfo.ServerPort, AppInfo.ServerPort));
        Hint(T("server.network.how.one_port"));

        panel.Children.Add(how);

        return Section(
            new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Action(T("btn.apply"), async () => await SaveConfigAsync(restart: false)),
            Action(T("server.settings.apply_restart"), async () => await SaveConfigAsync(restart: true), secondary: true));
    }

    private async Task FirewallPortAsync()
    {
        SetFwText(TF("server.network.fw.opening_port_fmt", AppInfo.ServerPort));
        SetFwText(await Firewall.AllowPortAsync(AppInfo.ServerPort));
    }

    private async Task FirewallExeAsync()
    {
        var exe = ServerApi.ServerExePath();
        if (exe is null)
        {
            SetFwText(T("server.network.fw.no_service"));
            return;
        }

        SetFwText(T("server.network.fw.allowing_app"));
        SetFwText(await Firewall.AllowExeAsync(exe));
    }

    private static void SetFwText(string text)
    {
        if (_fwText is null) return;
        _fwText.Text = text;
        Program.Log("брандмауэр: " + text);
    }

    // ===================== раздел «Журнал» =====================

    private Control BuildLog()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Heading(T("server.log.heading")));

        _logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = S(13),
            MinHeight = 420,
            Height = 560
        };
        _logBox.Themed(TextBox.FontFamilyProperty, "FlMonoFont");

        var card = Card("");
        var content = (StackPanel)card.Child!;
        content.Children.Add(_logBox);
        panel.Children.Add(card);

        return Section(
            new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Action(T("server.log.refresh"), async () => await LoadLogAsync()));
    }

    private static async Task LoadLogAsync()
    {
        if (_logBox is null) return;

        var text = await ServerApi.LogAsync(300);
        var stamped = StampJournal(text);
        _logBox.Text = stamped;
        // Держим начало первой строки видимым: timestamp обязан быть виден, а не уехать вправо.
        _logBox.CaretIndex = 0;
    }

    private static readonly Dictionary<string, string> JournalArrival = new(StringComparer.Ordinal);

    /// <summary>Каждая выводимая запись начинается с ДД.ММ.ГГГГ ЧЧ:ММ:СС.ммм · …; время фиксируется при первом поступлении строки в GUI.</summary>
    private static string StampJournal(string raw)
    {
        var now = DateTime.Now;
        var builder = new StringBuilder();
        foreach (string line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length == 0) continue;
            if (!JournalArrival.TryGetValue(line, out string? stamp))
            {
                stamp = now.ToString("dd.MM.yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture);
                JournalArrival[line] = stamp;
            }
            if (builder.Length > 0) builder.AppendLine();
            builder.Append(stamp).Append(" · ").Append(line);
        }
        if (JournalArrival.Count > 4000) JournalArrival.Clear();
        return builder.ToString();
    }

    // ===================== обновление состояния =====================

    private async Task RefreshAsync(bool silent)
    {
        var status = await ServerApi.StatusAsync();

        if (status is null)
        {
            if (_serviceDot is not null) _serviceDot.Themed(Shape.FillProperty, "FlAlarmBrush");
            if (_serviceText is not null) _serviceText.Text = T("server.status.server_no_answer");
            if (_hintText is not null)
                _hintText.Text = TF("server.status.hint_no_answer_fmt",
                    Privacy.Hidden() ? Privacy.Port(AppInfo.ServerPort) : AppInfo.ServerPort.ToString(CultureInfo.InvariantCulture));
            return;
        }

        var running = status["service_running"]?.GetValue<bool>() ?? false;
        var installed = status["service_installed"]?.GetValue<bool>() ?? false;

        if (_serviceDot is not null)
            _serviceDot.Themed(Shape.FillProperty, running ? "FlGreenBrush" : "FlWarnBrush");
        if (_serviceText is not null)
            _serviceText.Text = running
                ? T("server.status.running")
                : installed ? T("server.status.stopped") : T("server.status.not_installed");
        if (_hintText is not null) _hintText.Text = "";

        Set(_versionText, status["version"]?.ToString() ?? "—");
        Set(_srvInstalledText, installed ? T("server.status.installed_yes") : T("server.status.installed_no"));
        Set(_srvVersionText, ServiceVersion(ServerApi.ServerExePath()));
        Set(_pcText, status["pc"]?.ToString() ?? "—");
        _lastPortText = status["port"]?.ToString() ?? "—";
        Set(_portText, Privacy.Hidden() ? Privacy.Port(_lastPortText) : _lastPortText);
        Set(_modeText, status["mode"]?.ToString() == "primary" ? T("server.mode.primary") : T("server.mode.wide"));
        Set(_qualityText, status["quality"]?.ToString() ?? "—");
        Set(_fpsText, status["fps"]?.ToString() ?? "—");
        Set(_scaleText, ((int)Math.Round((status["scale"]?.GetValue<double>() ?? 1.0) * 100)) + " %");
        Set(_connsText, status["connections"]?.ToString() ?? "0");
        Set(_uptimeText, Uptime(status["uptime_sec"]?.GetValue<long>() ?? 0));
        _lastOwnerLogin = status["owner_login"]?.ToString() ?? "—";
        Set(_ownerText, Privacy.Hidden() ? Privacy.Login(_lastOwnerLogin) : _lastOwnerLogin);

        // Поля настроек заполняем только при открытии/обновлении вручную,
        // чтобы не сбивать то, что человек сейчас правит.
        if (!silent) FillSettings(status);
    }

    private static void FillSettings(JsonObject status)
    {
        _syncing = true;
        try
        {
            Draft.Mode = status["mode"]?.ToString() ?? "high";
            PaintMode();

            Draft.Quality = status["quality"]?.GetValue<int>() ?? 80;
            if (_qualitySlider is not null) _qualitySlider.Value = Draft.Quality;
            Draft.Fps = status["fps"]?.GetValue<int>() ?? 15;
            if (_fpsSlider is not null) _fpsSlider.Value = Draft.Fps;
            Draft.Scale = (int)Math.Round((status["scale"]?.GetValue<double>() ?? 1.0) * 100);
            if (_scaleSlider is not null) _scaleSlider.Value = Draft.Scale;
            Draft.DrawCursor = status["draw_cursor"]?.GetValue<bool>() ?? false;
            if (_cursorBox is not null) _cursorBox.IsChecked = Draft.DrawCursor;
            Draft.TrustLan = status["trust_local_network"]?.GetValue<bool>() ?? true;
            if (_trustLanSwitch is not null) _trustLanSwitch.IsChecked = Draft.TrustLan;
            var extras = status["extra_trusted_ips"] as System.Text.Json.Nodes.JsonArray;
            var extraParts = new System.Collections.Generic.List<string>();
            if (extras is not null)
                foreach (var item in extras)
                {
                    var part = item?.ToString() ?? "";
                    if (part.Length > 0) extraParts.Add(part);
                }
            Draft.ExtraTrustedIps = string.Join(", ", extraParts);
            if (_extraTrustedIpsBox is not null) _extraTrustedIpsBox.Text = Draft.ExtraTrustedIps;
            Draft.Port = status["port"]?.ToString() ?? "48803";
            if (_portBox is not null) _portBox.Text = Draft.Port;
            Draft.Bind = status["bind"]?.ToString() ?? "0.0.0.0";
            if (_bindBox is not null) _bindBox.Text = Draft.Bind;
            Draft.Login = status["owner_login"]?.ToString() ?? "";
            if (_loginBox is not null) _loginBox.Text = Draft.Login;
        }
        finally
        {
            _syncing = false;
        }

        ApplyPrivacyFieldsOnly();
        if (_section == "log") _ = LoadLogAsync();
    }

    private static void Set(TextBlock? block, string text)
    {
        if (block is not null) block.Text = text;
    }

    private static string Uptime(long seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalHours >= 1)
            return Localizer.Instance.Format("server.uptime.hm", (int)span.TotalHours, span.Minutes);
        if (span.TotalMinutes >= 1)
            return Localizer.Instance.Format("server.uptime.ms", span.Minutes, span.Seconds);
        return Localizer.Instance.Format("server.uptime.s", span.Seconds);
    }

    // ===================== включение службы =====================

    private static void EnsureLocalizer()
    {
        try
        {
            if (!Localizer.Instance.HasLanguage("ru"))
                Localizer.Instance.Initialize(System.IO.Path.Combine(AppContext.BaseDirectory, "lang"));
        }
        catch { }
    }

    /// <summary>Поставить и запустить службу, которая ЛЕЖИТ РЯДОМ — в папке SiaDeskService.</summary>
    internal static async Task<string?> EnableAsync()
    {
        EnsureLocalizer();
        var loc = Localizer.Instance;

        var exe = ServerApi.ServerExePath();
        if (exe is null)
        {
            var missing = loc["server.enable.error.missing"];
            Program.Log("служба: " + missing);
            return missing;
        }

        Program.Log("служба: берём из «" + exe + "» (скачивания нет)");

        // Сначала просим уже работающий сервер (тогда служба уже живёт и ответит).
        // Не ответил — значит службы ещё нет: ставим и запускаем САМИ с правами администратора (UAC).
        var viaServer = await ServerApi.ServiceAsync("install");
        Program.Log("служба: install через сервер — " + (viaServer ?? "ок"));

        string? start = null;

        if (viaServer is not null)
        {
            Program.Log("служба: сервер не ответил — ставим и запускаем с правами администратора");

            var elevated = await ServerApi.ServiceElevatedAsync("install");
            Program.Log("служба: install с правами администратора — " + (elevated ?? "ок"));

            if (elevated is not null) return elevated;

            // Установка под администратором отчитывается только exit code, поэтому проверяем делом.
            var afterAdmin = ServiceState();
            Program.Log("служба: после установки с правами — " + afterAdmin);

            if (afterAdmin == "absent")
                return loc["server.enable.error.not_registered"];
        }
        else
        {
            start = await ServerApi.ServiceAsync("start");
            Program.Log("служба: start через сервер — " + (start ?? "ок"));

            if (start is not null)
            {
                Program.Log("служба: start через сервер не прошёл — пробуем с правами администратора");
                start = await ServerApi.ServiceElevatedAsync("start");
                Program.Log("служба: start с правами администратора — " + (start ?? "ок"));
            }
        }

        var systemState = ServiceState();
        Program.Log("служба в системе: " + systemState);

        var began = DateTime.UtcNow;
        var answered = false;
        for (var i = 0; i < 20; i++)
        {
            if (await ServerApi.PingAsync()) { answered = true; break; }
            await Task.Delay(700);
        }

        if (!answered && !await ServerApi.PingAsync())
        {
            var text = start is not null
                ? loc.Format("server.enable.error.not_answered_start_fmt", start, AppInfo.ServerPort)
                : loc.Format("server.enable.error.not_answered_fmt", AppInfo.ServerPort);

            text += loc.Format("server.enable.system_state_fmt", ServiceStateText(systemState));

            Program.Log("служба: ОШИБКА — " + text);
            return text;
        }

        Program.Log("служба: отвечает через " +
                    Math.Round((DateTime.UtcNow - began).TotalSeconds, 1) + " с");

        // Обновление сюда НЕ входит: оно отдельной кнопкой и только руками.
        return null;
    }

    /// <summary>Показать ход, поставить и запустить службу, затем пересобрать раздел.</summary>
    private static async Task RunEnableAsync()
    {
        Program.Log("кнопка «Запустить службу»: нажата");
        SetBusy(T("server.enable.busy"));

        var error = await EnableAsync();

        SetBusy("");
        RebuildStatusPanel();

        if (_self is not null) await _self.RefreshAsync(silent: false);

        if (error is not null)
        {
            Program.Log("кнопка «Запустить службу»: ошибка — " + error);
            await Message(T("server.enable.error_title"), error, error: true);
            return;
        }

        Program.Log("кнопка «Запустить службу»: готово, адрес " + ServerPack.Address);

        // Служба поднялась — буферу больше нечего ждать: опрашиваем сразу.
        ClipAgent.Resume();

        var shownAddress = Privacy.Hidden() ? Privacy.Address(ServerPack.Address) : ServerPack.Address;
        await Message(T("server.msg.done_title"), TF("server.enable.started_fmt", shownAddress));
    }

    /// <summary>Показать (или убрать) ход операции в плашке вверху окна.</summary>
    private static void SetBusy(string text)
    {
        _noticeShown = text;
        _noticeError = false;
        _noticeVisible = text.Length > 0;
        if (_notice is null || _noticeText is null) return;
        if (_noticeVisible)
        {
            _noticeText.Text = text;
            ApplyNoticeStyle(false);
        }
        _notice.IsVisible = _noticeVisible;
    }

    /// <summary>Состояние службы в системе по ответу sc.exe: работает / остановлена / есть / нет.</summary>
    private static string ServiceState()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("sc.exe", "query SiaDeskService")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = System.Diagnostics.Process.Start(psi);
            if (process is null) return "unknown";

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(4000);

            if (process.ExitCode != 0) return "absent";
            if (output.Contains("RUNNING", StringComparison.Ordinal)) return "running";
            if (output.Contains("STOPPED", StringComparison.Ordinal)) return "stopped";
            return "present";
        }
        catch (Exception ex)
        {
            return "unknown (" + ex.Message + ")";
        }
    }

    private static string ServiceStateText(string state)
    {
        var loc = Localizer.Instance;
        return state switch
        {
            "running" => loc["server.service_state.running"],
            "stopped" => loc["server.service_state.stopped"],
            "present" => loc["server.service_state.present"],
            "absent" => loc["server.service_state.absent"],
            "unknown" => loc["server.service_state.unknown"],
            _ => state
        };
    }

    /// <summary>Версия службы из её exe — без хвоста режима.</summary>
    private static string ServiceVersion(string? exe)
    {
        if (exe is null) return "—";
        try
        {
            var text = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
            var plus = text.IndexOf('+');
            if (plus > 0) text = text[..plus];
            return string.IsNullOrWhiteSpace(text) ? "—" : text;
        }
        catch
        {
            return "—";
        }
    }

    /// <summary>Пересобрать раздел «Состояние и служба» после установки службы.</summary>
    private static void RebuildStatusPanel()
    {
        if (_self is null || _panelHost is null) return;

        try
        {
            var fresh = _self.BuildStatus();

            if (Panels.TryGetValue("status", out var old)) _panelHost.Children.Remove(old);

            _panelHost.Children.Add(fresh);
            Panels["status"] = fresh;
            fresh.IsVisible = _section == "status";

            Program.Log("раздел «Состояние и служба» пересобран: служба " +
                        (ServerApi.ServerExePath() is null ? "не найдена" : "на месте"));
        }
        catch (Exception ex)
        {
            Program.Log("пересборка раздела «Состояние и служба»: " + ex.Message);
        }
    }
}
