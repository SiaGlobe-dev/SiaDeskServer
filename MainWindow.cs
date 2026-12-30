/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Theming;
using SiaGlobe.UI.Kit.Windows;
using SiaDeskServer.Ui;
using SiaInstanceInfoBar = SiaGlobe.UI.Kit.Controls.SiaInstanceInfoBar;
using SiaPrivacyToggle = SiaGlobe.UI.Kit.Controls.SiaPrivacyToggle;
using SiaThemeCard = SiaGlobe.UI.Kit.Controls.SiaThemeCard;

namespace SiaDeskServer;

/// <summary>
/// Пульт службы SiaDeskService: оболочка, шапка и подвал — SiaGlobe.UI.Kit,
/// здесь только прикладное тело: разделы, карточки, служба, доступ, буфер и журнал.
/// </summary>
public sealed partial class MainWindow : SiaShellWindow
{
    private static MainWindow? _self;

    private static readonly Dictionary<string, Button> Menu = new();
    private static readonly Dictionary<string, Control> Panels = new();
    private static readonly Dictionary<string, Path> MenuIcons = new();
    private static readonly Dictionary<string, TextBlock> MenuLabels = new();
    private static string _section = "access";

    // Плашка-уведомление вместо модальных окон: они блокировали окно.
    private static Border? _notice;
    private static TextBlock? _noticeText;
    private static DispatcherTimer? _noticeTimer;
    private static bool _noticeVisible;
    private static bool _noticeError;
    private static string _noticeShown = "";

    /// Панель разделов: в неё смотрят ShowSection и пересборка раздела «Служба».
    private static Panel? _panelHost;
    private SiaInstanceInfoBar? _instanceBar;

    private static TrayIcon? _tray;
    private static NativeMenuItem? _trayOpen;
    private static NativeMenuItem? _trayExit;
    private static bool _reallyExit;
    private static bool _startedHidden;

    private static DispatcherTimer? _refreshTimer;
    private static DispatcherTimer? _clipTimer;
    private static bool _clipBusy;
    private static readonly List<string> _clipLines = new();
    private static string _clipLastLine = "";

    // Подавляет события полей, пока значения ставятся программно (заполнение из службы,
    // пересборка при смене языка/темы). Только так введённое человеком не теряется.
    private static bool _building;
    private static bool _syncing;
    private static bool _rebuildQueued;
    private static double _appliedFontSize = -1;
    private static double _appliedZoom = -1;
    private static string _appliedLanguage = "";
    private static string _appliedTheme = "";

    private static class IconData
    {
        // Локальные контуры 24×24 для навигации; шапка/системные кнопки — ICON-коды ядра.
        public const string Camera =
            "M4,8H8L10,5H14L16,8H20A2,2 0 0 1 22,10V19A2,2 0 0 1 20,21H4A2,2 0 0 1 2,19V10A2,2 0 0 1 4,8Z " +
            "M12,10A4,4 0 1 0 12,18A4,4 0 1 0 12,10Z";
        public const string Monitor = "M3,5H21V17H3V5 M8,21H16 M12,17V21";
        public const string Network =
            "M12,3A3,3 0 1 1 12,9A3,3 0 1 1 12,3 " +
            "M5,15A3,3 0 1 1 5,21A3,3 0 1 1 5,15 " +
            "M19,15A3,3 0 1 1 19,21A3,3 0 1 1 19,15 " +
            "M12,9V13 M12,13L5,15 M12,13L19,15";
        public const string Lock = "M7,11V8A5,5 0 0 1 17,8V11 M5,11H19V21H5Z M12,15V17";
        public const string Clipboard =
            "M9,4H7A2,2 0 0 0 5,6V20A2,2 0 0 0 7,22H17A2,2 0 0 0 19,20V6A2,2 0 0 0 17,4H15 " +
            "M9,4A3,3 0 0 1 15,4 M9,10H15 M9,14H15 M9,18H13";
        public const string Document = "M6,2H14L20,8V22H6Z M14,2V8H20 M9,13H17 M9,17H17";
        // Навигационный значок раздела «Настройки службы»; это не шестерёнка оболочки ICON-002.
        public const string Sliders = "M4,7H20 M4,17H20 M9,4V10 M15,14V20";
    }

    public MainWindow(SiaUiRuntime runtime, DeskProgramHost host) : base(runtime)
    {
        _self = this;
        ConfigureShellBaseSize(1536, 912, 980, 640);
        RememberRuntimeState();

        Closing += (_, e) =>
        {
            if (_reallyExit) return;
            e.Cancel = true;
            Hide();
            Program.Log("окно убрано в трей");
        };
        Closed += (_, _) => OnClosed();
        Opened += (_, _) =>
        {
            if (_startedHidden) return;
            _startedHidden = true;

            if (Runtime.State.OpenMaximized) WindowState = WindowState.Maximized;
            if (!Runtime.State.StartInTray) return;

            Hide();
            Program.Log("старт: окно убрано в трей");
        };

        // Штатный глазик приватности SiaGlobe.UI.Standard: справа в шапке, опция showSensitive.
        _privacyToggle = new SiaPrivacyToggle(runtime);
        SetHeaderRight(_privacyToggle);
        _appliedShowSensitive = Privacy.IsShown(runtime);

        _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer?.Stop();
            _noticeVisible = false;
            if (_notice is not null) _notice.IsVisible = false;
        };

        BuildBody();
        StatusChanged += OnShellStatusChanged;
        if (runtime.Host is DeskProgramHost setupHost) setupHost.UpdateWarning += OnUpdateWarning;

        // Состояние обновляем само: служба может подняться или упасть.
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshTimer.Tick += async (_, _) => await RefreshAsync(silent: true);
        _refreshTimer.Start();

        // Буфер обмена: Хозяин — это «руки» буфера. Раз в две секунды смотрим,
        // не пришёл ли пакет от клиента, и раскладываем его на диск.
        ClipAgent.Line = line =>
        {
            Program.Log(line);
            // Строки приходят из потока буфера — в окно только через главный поток.
            Dispatcher.UIThread.Post(() => AddClipLine(line));
        };
        ClipAgent.Start();

        _clipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _clipTimer.Tick += async (_, _) =>
        {
            if (_clipBusy) return;
            _clipBusy = true;
            try { await ClipAgent.PollAsync(); }
            catch (Exception ex) { Program.Log("буфер: " + ex.Message); }
            finally { _clipBusy = false; }
        };
        _clipTimer.Start();

        // Хозяин должен жить, пока идёт работа: крестик прячет окно в трей,
        // иначе пакеты от клиента просто некому забрать.
        EnsureTray();

        _ = RefreshAsync(silent: false);
    }

    private static string T(string key) => Localizer.Instance[key];

    private static string TF(string key, params object[] args) => Localizer.Instance.Format(key, args);

    /// <summary>
    /// Проектный размер → роль шрифта ядра от BaseFontSize. Zoom не входит:
    /// его уже применяет SiaFrameWindow внешним ScaleTransform.
    /// </summary>
    private static double S(double size)
    {
        var design = size <= 13 ? 16 : size <= 17 ? 18 : size;
        return SiaFontRoles.RoleFor(design, SiaUiBootstrap.Current?.State.FontSize ?? 20);
    }

    // ===================== прикладное тело =====================

    private void BuildBody()
    {
        if (_building) return;
        _building = true;
        try
        {
            StopDemoPreview();
            _serviceTimer?.Stop();
            _serviceTimer = null;

            Menu.Clear();
            MenuIcons.Clear();
            MenuLabels.Clear();
            Panels.Clear();

            // Полоса ID живёт в TopStripHost ядра и переживает пересборку только Body.
            _instanceBar ??= new SiaInstanceInfoBar(
                Runtime,
                this,
                () => TF("instance.server_id_fmt", AppInfo.InstanceId),
                () => AppInfo.InstanceId,
                () => UiPreferences.ShowInstanceId);
            SetTopStrip(_instanceBar);
            Body = BuildBodyLayout();

            if (!Panels.ContainsKey(_section)) _section = "access";
            ShowSection(_section);
            ApplyPrivacyFieldsOnly();
            ApplyTrustedNetworksText();
            UpdateTrayLocalization();
        }
        finally
        {
            _building = false;
        }
    }

    private Control BuildBodyLayout()
    {
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("300,*"),
            Background = Brushes.Transparent
        };

        // Левая панель разделов — карточка SiaGlobe.UI.Kit (SiaThemeCard.card).
        var sidebar = new SiaThemeCard
        {
            Padding = new Thickness(12, 14),
            Margin = new Thickness(16, 16, 8, 16),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        sidebar.Classes.Add("card");

        var nav = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        nav.Children.Add(new TextBlock
        {
            Text = T("server.nav.caption"),
            FontSize = S(12),
            FontWeight = FontWeight.Bold,
            Margin = new Thickness(10, 2, 0, 8)
        }.Muted());

        var stack = new StackPanel { Spacing = 6 };
        // Главные рабочие разделы сисадмина — первыми: доступ, сеть, состояние службы.
        stack.Children.Add(MenuItem("access", IconData.Lock, T("server.nav.access")));
        stack.Children.Add(MenuItem("network", IconData.Network, T("server.nav.network")));
        stack.Children.Add(MenuItem("status", IconData.Monitor, T("server.nav.status")));
        stack.Children.Add(MenuItem("demo", IconData.Camera, T("server.nav.demo")));
        stack.Children.Add(MenuItem("settings", IconData.Sliders, T("server.nav.settings")));
        stack.Children.Add(MenuItem("clip", IconData.Clipboard, T("server.nav.clip")));
        stack.Children.Add(MenuItem("log", IconData.Document, T("server.nav.log")));
        Grid.SetRow(stack, 1);
        nav.Children.Add(stack);

        var about = new StackPanel { Spacing = 3 };
        var line = new Border { Height = 1, Margin = new Thickness(2, 0, 2, 10) };
        line.Themed(Border.BackgroundProperty, "FlLineBrush");
        about.Children.Add(line);
        about.Children.Add(new TextBlock
        {
            Text = "SiaDeskService",
            FontSize = S(13),
            FontWeight = FontWeight.Bold,
            Margin = new Thickness(6, 0, 0, 0)
        }.Body());
        about.Children.Add(new TextBlock
        {
            Text = TF("server.about.version_fmt", AppInfo.Version, AppInfo.Build),
            FontSize = S(12),
            Margin = new Thickness(6, 0, 0, 0)
        }.Muted());
        Grid.SetRow(about, 2);
        nav.Children.Add(about);

        sidebar.Child = nav;
        Grid.SetColumn(sidebar, 0);
        body.Children.Add(sidebar);

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };

        // Уведомления — немодальная плашка в цветах темы (зелёная/тревожная).
        _notice = new Border { IsVisible = false, Padding = new Thickness(14, 9), Margin = new Thickness(4, 12, 16, 0) };
        _notice.Themed(Border.CornerRadiusProperty, "FlCardRadius");
        _notice.BorderThickness = new Thickness(1);
        _noticeText = new TextBlock
        {
            Text = "",
            FontSize = S(15),
            TextWrapping = TextWrapping.Wrap
        };
        _noticeText.Themed(TextBlock.ForegroundProperty, "FlTextBrush");
        _notice.Child = _noticeText;
        ApplyNoticeStyle(_noticeError);
        if (_noticeVisible)
        {
            _noticeText.Text = _noticeShown;
            _notice.IsVisible = true;
        }
        Grid.SetRow(_notice, 0);
        right.Children.Add(_notice);

        Panels["demo"] = BuildDemo();
        Panels["status"] = BuildStatus();
        Panels["network"] = BuildNetwork();
        Panels["settings"] = BuildSettings();
        Panels["access"] = BuildAccess();
        Panels["clip"] = BuildClip();
        Panels["log"] = BuildLog();

        _panelHost = new Panel { Margin = new Thickness(4, 12, 16, 16) };
        foreach (var panel in Panels.Values) _panelHost.Children.Add(panel);
        Grid.SetRow(_panelHost, 1);
        right.Children.Add(_panelHost);

        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        return body;
    }

    private static Button MenuItem(string key, string icon, string text)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(IconView(icon, out var path, 20, 1.7, "FlTextBrush"));
        var label = new TextBlock
        {
            Text = text,
            FontSize = S(15),
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.Themed(TextBlock.ForegroundProperty, "FlTextBrush");
        content.Children.Add(label);

        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 9, 12, 9),
            FontWeight = FontWeight.SemiBold
        };
        button.Classes.Add("ghost");
        button.Click += (_, _) => ShowSection(key);
        Menu[key] = button;
        MenuIcons[key] = path;
        MenuLabels[key] = label;
        return button;
    }

    private static void PaintMenu()
    {
        foreach (var pair in Menu)
        {
            var on = pair.Key == _section;
            pair.Value.Classes.Set("primary", on);
            pair.Value.Classes.Set("ghost", !on);
            if (MenuIcons.TryGetValue(pair.Key, out var icon))
                icon.Themed(Path.StrokeProperty, on ? "FlPrimaryFgBrush" : "FlTextBrush");
            if (MenuLabels.TryGetValue(pair.Key, out var label))
                label.Themed(TextBlock.ForegroundProperty, on ? "FlPrimaryFgBrush" : "FlTextBrush");
        }
    }

    /// <summary>Показать раздел по имени (использует и API программы).</summary>
    public static bool ShowSection(string name)
    {
        if (!Panels.ContainsKey(name)) return false;

        _section = name;
        foreach (var pair in Panels) pair.Value.IsVisible = pair.Key == name;
        PaintMenu();

        if (name == "log") _ = LoadLogAsync();
        if (name == "access") _ = RefreshDevicesAsync();
        return true;
    }

    /// <summary>Показать окно (вторая копия просит поднять уже открытую программу).</summary>
    public static void BringToFront()
    {
        if (_self is null) return;

        _self.Show();
        // Сначала снимаем «свёрнуто», иначе разворот не сработает, потом — на весь экран.
        if (_self.WindowState == WindowState.Minimized) _self.WindowState = WindowState.Normal;
        _self.WindowState = WindowState.Maximized;
        _self.Activate();
        _self.Topmost = true;
        _self.Topmost = false;
    }

    public static void RefreshAll()
    {
        if (_self is not null) _ = _self.RefreshAsync(silent: false);
    }

    private void ShowFromTray()
    {
        Show();
        // Из трея окно всегда разворачивается на весь экран.
        WindowState = WindowState.Maximized;
        Activate();
    }

    private static Control IconView(string data, out Path path, double size, double thickness, string strokeKey)
    {
        path = new Path
        {
            Data = StreamGeometry.Parse(data),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = null
        };
        path.Themed(Path.StrokeProperty, strokeKey);

        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }

    // ===================== тема, язык, значки =====================

    private static WindowIcon? LoadWindowIcon(string themeId)
    {
        try
        {
            var id = NormalizeTheme(themeId);
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray-ss-" + id + ".png");
            if (System.IO.File.Exists(path)) return new WindowIcon(path);

            var fallback = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray-ss-luma-1.png");
            if (System.IO.File.Exists(fallback)) return new WindowIcon(fallback);

            using var stream = AssetLoader.Open(new Uri("avares://SiaDeskServer/Assets/icon.ico"));
            return new WindowIcon(stream);
        }
        catch (Exception ex)
        {
            Program.Log("значок окна: " + ex.Message);
            return null;
        }
    }

    private static string NormalizeTheme(string? id) =>
        id is "vectra-9" or "kiber-7" or "qubit-11" or "luma-1" ? id : "luma-1";

    private static void UpdateTrayLocalization()
    {
        if (_tray is null) return;
        try
        {
            _tray.ToolTipText = T("server.tray.tooltip");
            if (_trayOpen is not null) _trayOpen.Header = T("tray.open");
            if (_trayExit is not null) _trayExit.Header = T("tray.exit");
        }
        catch (Exception ex) { Program.Log("трей: подписи — " + ex.Message); }
    }

    private static void UpdateThemeIcons()
    {
        if (_self is null) return;
        var id = _self.Runtime.State.ThemeId;

        // Icon окна и TrayIcon.Icon — немедленно, вместе с темой.
        var icon = LoadWindowIcon(id);
        if (icon is not null) _self.Icon = icon;
        if (_tray is not null && icon is not null) _tray.Icon = icon;
    }

    private static void RememberRuntimeState()
    {
        var state = SiaUiBootstrap.Current?.State;
        if (state is null) return;
        _appliedFontSize = state.FontSize;
        _appliedZoom = state.Zoom;
        _appliedLanguage = state.Language;
        _appliedTheme = state.ThemeId;
    }

    protected override void OnRuntimeChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnRuntimeChanged);
            return;
        }

        base.OnRuntimeChanged();
        var state = Runtime.State;
        bool themeChanged = !string.Equals(state.ThemeId, _appliedTheme, StringComparison.OrdinalIgnoreCase);
        bool rebuild = Math.Abs(state.FontSize - _appliedFontSize) >= 0.01
                       || Math.Abs(state.Zoom - _appliedZoom) >= 0.001
                       || !string.Equals(state.Language, _appliedLanguage, StringComparison.OrdinalIgnoreCase)
                       || themeChanged;
        bool showSensitive = Privacy.IsShown(Runtime);
        bool privacyChanged = showSensitive != _appliedShowSensitive;
        _appliedFontSize = state.FontSize;
        _appliedZoom = state.Zoom;
        _appliedLanguage = state.Language;
        _appliedTheme = state.ThemeId;
        _appliedShowSensitive = showSensitive;

        try
        {
            if (themeChanged) UpdateThemeIcons();
            PaintMenu();
            if (privacyChanged) ApplyPrivacy();
            if (rebuild) ScheduleRebuild();
        }
        catch (Exception ex) { Program.Log("тема/язык: " + ex.Message); }
    }

    private static void ScheduleRebuild()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ScheduleRebuild);
            return;
        }
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _rebuildQueued = false;
            if (_self is null) return;
            try
            {
                _self.BuildBody();
                _ = _self.RefreshAsync(silent: true);
            }
            catch (Exception ex) { Program.Log("окно: пересборка — " + ex.Message); }
        });
    }

    private static void OnShellStatusChanged(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (Dispatcher.UIThread.CheckAccess()) Notify("", text);
        else Dispatcher.UIThread.Post(() => Notify("", text));
    }

    private static void OnUpdateWarning(string title, string message)
    {
        if (Dispatcher.UIThread.CheckAccess()) Notify(title, message, error: true);
        else Dispatcher.UIThread.Post(() => Notify(title, message, error: true));
    }

    private void OnClosed()
    {
        _refreshTimer?.Stop();
        _refreshTimer = null;
        _clipTimer?.Stop();
        _clipTimer = null;
        _serviceTimer?.Stop();
        _serviceTimer = null;
        StopDemoPreview();
        _noticeTimer?.Stop();
        _noticeTimer = null;
        try { _privacyToggle.Dispose(); } catch { }
        if (Runtime.Host is DeskProgramHost setupHost) setupHost.UpdateWarning -= OnUpdateWarning;

        _tray?.Dispose();
        _tray = null;
        _trayOpen = null;
        _trayExit = null;
        if (ReferenceEquals(_self, this)) _self = null;
    }

    // ===================== трей =====================

    /// <summary>Значок в трее: окно можно закрыть, а программа продолжит принимать пакеты.</summary>
    private void EnsureTray()
    {
        if (_tray is not null) return;

        try
        {
            var icon = LoadWindowIcon(Runtime.State.ThemeId);
            _tray = new TrayIcon
            {
                Icon = icon,
                ToolTipText = T("server.tray.tooltip"),
                IsVisible = true
            };
            if (icon is not null) Icon = icon;

            var menu = new NativeMenu();

            _trayOpen = new NativeMenuItem(T("tray.open"));
            _trayOpen.Click += (_, _) => ShowFromTray();
            menu.Add(_trayOpen);

            menu.Add(new NativeMenuItemSeparator());

            // Пункт «Выход» в трее обязателен: иначе процесс не завершить.
            _trayExit = new NativeMenuItem(T("tray.exit"));
            _trayExit.Click += (_, _) =>
            {
                _reallyExit = true;
                Close();
            };
            menu.Add(_trayExit);

            _tray.Menu = menu;
            _tray.Clicked += (_, _) => ShowFromTray();

            var icons = new TrayIcons { _tray };
            TrayIcon.SetIcons(Application.Current!, icons);

            Program.Log("трей: значок поставлен");
        }
        catch (Exception ex)
        {
            Program.Log("трей: " + ex.Message);
        }
    }

    // ===================== общие элементы SiaBlank =====================

    private static TextBlock Heading(string text) => new TextBlock
    {
        Text = text,
        FontSize = S(24),
        FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 0, 0, 0)
    }.Accent();

    private static SiaThemeCard Card(string title)
    {
        var content = new StackPanel { Spacing = 10 };

        if (!string.IsNullOrWhiteSpace(title))
        {
            content.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = S(20),
                FontWeight = FontWeight.Bold
            }.Body());
        }

        var card = new SiaThemeCard
        {
            Child = content,
            Padding = new Thickness(18, 16),
            Margin = new Thickness(0)
        };
        card.Classes.Add("card");
        return card;
    }

    private static Button Action(string text, Func<Task> click, bool secondary = false)
    {
        var button = new Button
        {
            Content = text,
            FontSize = S(15),
            Padding = new Thickness(16, 7, 16, 7)
        };
        button.Classes.Add(secondary ? "ghost" : "primary");

        button.Click += async (_, _) =>
        {
            try { await click(); }
            catch (Exception ex) { Program.Log("кнопка: " + ex); }
        };
        return button;
    }

    private static Button Action(string text, Action click, bool secondary = false) =>
        Action(text, () => { click(); return Task.CompletedTask; }, secondary);

    /// <summary>Раздел: содержимое прокручивается, кнопки закреплены внизу.</summary>
    private static Control Section(Control content, params Control[] buttons)
    {
        if (buttons.Length == 0) return content;

        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetRow(content, 0);
        grid.Children.Add(content);

        var row = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0)
        };
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 0, 10, 6);
            row.Children.Add(button);
        }
        Grid.SetRow(row, 1);
        grid.Children.Add(row);
        return grid;
    }

    private static StackPanel Field(string label, Control input)
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = S(14)
        }.Body());
        stack.Children.Add(input);
        return stack;
    }

    private static Control FieldRow(string label, Control input)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*") };
        var text = new TextBlock
        {
            Text = label,
            FontSize = S(15),
            VerticalAlignment = VerticalAlignment.Center
        }.Body();
        Grid.SetColumn(text, 0);
        Grid.SetColumn(input, 1);
        grid.Children.Add(text);
        grid.Children.Add(input);
        return grid;
    }

    // ===================== уведомления =====================

    private static void ApplyNoticeStyle(bool error)
    {
        if (_notice is null || _noticeText is null) return;
        _notice.Themed(Border.BackgroundProperty, error ? "FlAlarmSoftBrush" : "FlGreenSoftBrush");
        _notice.Themed(Border.BorderBrushProperty, error ? "FlAlarmBrush" : "FlGreenBrush");
        _noticeText.Themed(TextBlock.ForegroundProperty, error ? "FlAlarmBrush" : "FlGreenBrush");
    }

    /// <summary>Уведомление в окне (вместо модального окна: оно блокировало программу).</summary>
    private static void Notify(string title, string text, bool error = false)
    {
        var full = string.IsNullOrWhiteSpace(title) ? text : title + " — " + text;
        _noticeShown = full;
        _noticeError = error;
        _noticeVisible = true;

        if (_notice is not null && _noticeText is not null)
        {
            _noticeText.Text = full;
            ApplyNoticeStyle(error);
            _notice.IsVisible = true;
        }

        Program.Log("уведомление: " + full);

        _noticeTimer?.Stop();
        _noticeTimer?.Start();
    }

    /// <summary>Оставлено для совместимости вызовов: показывает уведомление, окна не открывает.</summary>
    private static Task Message(string title, string text, bool error = false)
    {
        Notify(title, text, error);
        return Task.CompletedTask;
    }
}
