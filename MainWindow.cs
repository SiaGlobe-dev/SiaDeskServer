/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SiaDeskServer.Ui;
using SiaSettingsKit;

namespace SiaDeskServer;

/// <summary>
/// Пульт службы SiaDeskService в стандарте SiaBlank (Стандарты №1–№2):
/// своя шапка с брендом, языками, темами, настройками и системными кнопками;
/// слева разделы, справа карточки состояния, сети, настроек, доступа, буфера и журнала.
/// Все цвета, радиусы и шрифты — только токены активной темы (Fl…), все строки — Localizer.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static MainWindow? _self;

    private static readonly Dictionary<string, Button> Menu = new();
    private static readonly Dictionary<string, Control> Panels = new();
    private static readonly Dictionary<string, Path> MenuIcons = new();
    private static readonly Dictionary<string, TextBlock> MenuLabels = new();
    private static readonly Dictionary<string, Button> LangButtons = new();
    private static readonly Dictionary<string, Button> ThemeButtons = new();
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

    private static Image? _headerLogo;
    private static Bitmap? _headerLogoBitmap;
    private static Button? _maxButton;
    private static Path? _maxIcon;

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

    private static class IconData
    {
        // Контуры 24×24 (SiaButtonKit / Стандарт №1), только обводка — цвет задаёт тема.
        public const string Camera =
            "M4,8H8L10,5H14L16,8H20A2,2 0 0 1 22,10V19A2,2 0 0 1 20,21H4A2,2 0 0 1 2,19V10A2,2 0 0 1 4,8Z " +
            "M12,10A4,4 0 1 0 12,18A4,4 0 1 0 12,10Z";
        public const string Monitor = "M3,5H21V17H3V5 M8,21H16 M12,17V21";
        public const string Network =
            "M12,3A3,3 0 1 1 12,9A3,3 0 1 1 12,3 " +
            "M5,15A3,3 0 1 1 5,21A3,3 0 1 1 5,15 " +
            "M19,15A3,3 0 1 1 19,21A3,3 0 1 1 19,15 " +
            "M12,9V13 M12,13L5,15 M12,13L19,15";
        /// <summary>Обновление — Стандарт №1, вариант 01 «круг с одной стрелкой».</summary>
        public const string Update = "M21 12a9 9 0 1 1-2.64-6.36L21 8 M21 3v5h-5";
        public const string Gear =
            "M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08" +
            "a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74" +
            "l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25" +
            "a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25" +
            "a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08" +
            "a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38" +
            "a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z " +
            "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z";
        public const string Lock = "M7,11V8A5,5 0 0 1 17,8V11 M5,11H19V21H5Z M12,15V17";
        public const string Clipboard =
            "M9,4H7A2,2 0 0 0 5,6V20A2,2 0 0 0 7,22H17A2,2 0 0 0 19,20V6A2,2 0 0 0 17,4H15 " +
            "M9,4A3,3 0 0 1 15,4 M9,10H15 M9,14H15 M9,18H13";
        public const string Document = "M6,2H14L20,8V22H6Z M14,2V8H20 M9,13H17 M9,17H17";
        public const string Minimize = "M5 18h14";
        public const string Maximize = "M5 5h14v14H5z";
        public const string Restore = "M9 9h10v10H9z M5 15V5h10";
        public const string Close = "M6 6l12 12 M18 6L6 18";
    }

    public MainWindow()
    {
        _self = this;
        Width = 1200;
        Height = 840;
        MinWidth = 980;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowDecorations = WindowDecorations.BorderOnly;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 58;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
        FontSize = S(18);
        this.Themed(TemplatedControl.BackgroundProperty, "FlBgBrush");
        this.Themed(TemplatedControl.FontFamilyProperty, "FlUiFont");

        try { _appliedFontSize = SettingsKit.Current.FontSize; _appliedZoom = SettingsKit.Current.Zoom; }
        catch { _appliedFontSize = 20; _appliedZoom = 1; }

        Localizer.Instance.PropertyChanged += OnLocalizerChanged;
        ThemeManager.Changed += OnThemeChanged;
        SettingsKit.Changed += OnSettingsChanged;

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

            var startHidden = true;
            try { startHidden = SettingsKit.Current.StartInTray; } catch { }
            if (!startHidden) return;

            Hide();
            Program.Log("старт: окно убрано в трей");
        };

        _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer?.Stop();
            _noticeVisible = false;
            if (_notice is not null) _notice.IsVisible = false;
        };

        BuildBody();
        WindowState = WindowState.Maximized;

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
    /// Размер по новой шкале SiaUpdater: K = Zoom × FontSize / 20.
    /// Старые проектные токены 11–13 поднимаем до служебных 16, а 14–17 —
    /// до основных 18; крупные значения уже совпадают с новой шкалой.
    /// </summary>
    private static double S(double size)
    {
        var design = size <= 13 ? 16 : size <= 17 ? 18 : size;
        return UiTypography.Px(design);
    }

    private static IBrush ThemeBrush(string key)
    {
        if (Application.Current is { } app && app.TryFindResource(key, out var value) && value is IBrush brush)
            return brush;
        var t = ThemeManager.Current;
        string hex = key switch
        {
            "FlAlarmBrush" => t.Alarm,
            "FlWarnBrush" => t.Warn,
            "FlGreenBrush" => t.Green,
            "FlAccentBrush" => t.Accent,
            "FlHeaderTextBrush" => t.HeaderText,
            "FlPrimaryFgBrush" => t.PrimaryFg,
            _ => t.Text
        };
        return new SolidColorBrush(Color.Parse(hex));
    }

    // ===================== окно, шапка, подвал =====================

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
            LangButtons.Clear();
            ThemeButtons.Clear();
            Panels.Clear();
            _maxIcon = null;
            _maxButton = null;
            _headerLogo = null;
            _headerLogoBitmap?.Dispose();
            _headerLogoBitmap = null;

            Title = T("app.title") + " · " + AppInfo.Version + " · " + AppInfo.Build;

            var outer = new Border { ClipToBounds = true };
            outer.Themed(Border.BackgroundProperty, "FlAccentBrush");
            outer.Themed(Border.PaddingProperty, "FlWindowBorderThickness");

            var inner = new Border { ClipToBounds = true };
            inner.Themed(Border.BackgroundProperty, "FlBgBrush");

            var layout = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
                Background = Brushes.Transparent
            };

            var header = BuildHeader();
            Grid.SetRow(header, 0);
            layout.Children.Add(header);

            var instanceBar = new InstanceInfoBar(this,
                () => TF("instance.server_id_fmt", AppInfo.InstanceId), () => AppInfo.InstanceId);
            Grid.SetRow(instanceBar, 1);
            layout.Children.Add(instanceBar);

            var body = BuildBodyLayout();
            Grid.SetRow(body, 2);
            layout.Children.Add(body);

            var footer = BuildFooter();
            Grid.SetRow(footer, 3);
            layout.Children.Add(footer);

            inner.Child = layout;
            outer.Child = inner;
            Content = outer;

            if (!Panels.ContainsKey(_section)) _section = "access";
            ShowSection(_section);
            UpdateTrayLocalization();
        }
        finally
        {
            _building = false;
        }
    }

    private Control BuildHeader()
    {
        var header = new Border { Height = 58 };
        header.Themed(Border.BackgroundProperty, "FlHeaderBrush");
        header.Themed(Border.BorderBrushProperty, "FlLineBrush");
        header.BorderThickness = new Thickness(0, 0, 0, 1);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*"),
            Margin = new Thickness(10, 0, 0, 0)
        };

        // Бренд: знак Ss меняется вместе с темой (tray-ss-<тема>.png).
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };

        _headerLogo = new Image { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
        var logo = LoadLogoBitmap(ThemeManager.Current.Id);
        if (logo is not null)
        {
            _headerLogoBitmap = logo;
            _headerLogo.Source = logo;
        }
        brand.Children.Add(_headerLogo);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        titles.Children.Add(new TextBlock
        {
            Text = T("app.name"),
            FontSize = S(24),
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 360
        }.Themed(TextBlock.ForegroundProperty, "FlHeaderTextBrush"));
        titles.Children.Add(new TextBlock
        {
            Text = T("app.subtitle"),
            FontSize = S(16),
            FontWeight = FontWeight.Normal,
            Opacity = 1,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 360
        }.Themed(TextBlock.ForegroundProperty, "FlHeaderTextBrush"));
        brand.Children.Add(titles);
        Grid.SetColumn(brand, 0);
        grid.Children.Add(brand);

        // Языки и темы — в центре шапки.
        var center = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var langGroup = new Border { Padding = new Thickness(4, 2) };
        langGroup.Classes.Add("langGroup");
        langGroup.Themed(Border.BackgroundProperty, "FlPanelAltBrush");
        langGroup.Themed(Border.BorderBrushProperty, "FlLineBrush");
        langGroup.BorderThickness = new Thickness(1);
        langGroup.Themed(Border.CornerRadiusProperty, "FlButtonRadius");
        var langRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (code, label, tip) in new[]
                 {
                     ("ru", "RU", "lang.ru_tip"),
                     ("en", "EN", "lang.en_tip"),
                     ("zh", "ZH", "lang.zh_tip")
                 })
        {
            var lang = new Button { Content = label, Tag = code, FontSize = S(16) };
            lang.Classes.Add("langBtn");
            lang.Classes.Set("active", Localizer.Instance.Language == code);
            ToolTip.SetTip(lang, T(tip));
            lang.Click += (_, _) => Localizer.Instance.SetLanguage(code, persist: true);
            langRow.Children.Add(lang);
            LangButtons[code] = lang;
        }
        langGroup.Child = langRow;
        center.Children.Add(langGroup);

        var divider = new Border { Width = 1, Height = 24, Margin = new Thickness(4, 0) };
        divider.Themed(Border.BackgroundProperty, "FlLineBrush");
        center.Children.Add(divider);

        foreach (var (id, tip) in new[]
                 {
                     ("luma-1", "theme.luma_tip"),
                     ("vectra-9", "theme.vectra_tip"),
                     ("kiber-7", "theme.kiber_tip"),
                     ("qubit-11", "theme.qubit_tip")
                 })
        {
            var spec = ThemeManager.Find(id);
            if (spec is null) continue;
            var theme = new Button { Content = spec.DisplayName, Tag = id, FontSize = S(16) };
            theme.Classes.Add("themeBtn");
            theme.Classes.Set("active", string.Equals(ThemeManager.Current.Id, id, StringComparison.OrdinalIgnoreCase));
            ToolTip.SetTip(theme, T(tip));
            theme.Click += (_, _) => ThemeManager.Apply(id, persist: true);
            center.Children.Add(theme);
            ThemeButtons[id] = theme;
        }
        Grid.SetColumn(center, 1);
        grid.Children.Add(center);

        // Справа: обновление SiaUpdater, шестерёнка настроек и системные кнопки.
        // Кнопки выхода из программы в шапке НЕТ — выход только в меню трея.
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        // SiaUpdater — слева от шестерёнки, как в остальных программах стандарта.
        var updaterPath = IconView(IconData.Update, out var updaterRef, 22, 1.75, "FlHeaderTextBrush");
        var updater = new Button
        {
            Content = updaterPath,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0)
        };
        updater.Classes.Add("headerIcon");
        ToolTip.SetTip(updater, T("header.updater_tip"));
        updater.Click += OnUpdaterClick;
        right.Children.Add(updater);

        var gearPath = IconView(IconData.Gear, out var gearRef, 22, 1.75, "FlHeaderTextBrush");
        var settings = new Button
        {
            Content = gearPath,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        settings.Classes.Add("headerIcon");
        ToolTip.SetTip(settings, T("header.settings_tip"));
        settings.Click += (_, _) => ApplicationSettingsWindow.ShowSingleton(this);
        right.Children.Add(settings);

        var minimize = new Button { Content = IconView(IconData.Minimize, out _, 17, 1.75, "FlHeaderTextBrush") };
        minimize.Classes.Add("sysBtn");
        ToolTip.SetTip(minimize, T("window.minimize"));
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        right.Children.Add(minimize);

        _maxButton = new Button { Content = IconView(IconData.Maximize, out var maxPath, 17, 1.75, "FlHeaderTextBrush") };
        _maxButton.Classes.Add("sysBtn");
        _maxIcon = maxPath;
        ToolTip.SetTip(_maxButton, T("window.maximize"));
        _maxButton.Click += (_, _) => WindowChrome.ToggleMaximize(this);
        right.Children.Add(_maxButton);

        var close = new Button { Content = IconView(IconData.Close, out _, 18, 1.75, "FlHeaderTextBrush") };
        close.Classes.Add("sysBtn");
        close.Classes.Add("close");
        ToolTip.SetTip(close, T("window.close"));
        close.Click += (_, _) => Close();
        right.Children.Add(close);

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        header.Child = grid;
        UpdateMaximizeIcon();
        WindowChrome.AttachDrag(this, header);
        return header;
    }

    private Control BuildFooter()
    {
        var border = new Border { MinHeight = 38, Padding = new Thickness(16, 6) };
        border.Themed(Border.BackgroundProperty, "FlHeaderBrush");
        border.Themed(Border.BorderBrushProperty, "FlLineBrush");
        border.BorderThickness = new Thickness(0, 1, 0, 0);

        // Канон SiaBlank: авторская строка строго по центру, справа только полужирная версия.
        // IPC-статус живёт в настройках, в карточке «О программе и разработчик».
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var authors = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        TextBlock FooterText(string text, bool bold = false) => new TextBlock
        {
            Text = text,
            FontSize = S(16),
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            FontFamily = new FontFamily("Segoe UI"),
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0)
        }.Themed(TextBlock.ForegroundProperty, "FlHeaderTextBrush");

        Button FooterLink(string label, string url)
        {
            var link = new Button
            {
                Content = label, FontSize = S(16), FontWeight = FontWeight.SemiBold,
                FontFamily = new FontFamily("Segoe UI"),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0), MinHeight = 0
            };
            link.Classes.Add("link");
            link.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception ex) { Program.Log("ссылка: " + ex.Message); }
            };
            return link;
        }

        authors.Children.Add(FooterText(T("footer.brand"), bold: true));
        authors.Children.Add(FooterText("·"));
        authors.Children.Add(FooterLink(T("footer.website"), "https://siaplc.ru"));
        authors.Children.Add(FooterText("·"));
        authors.Children.Add(FooterText(T("footer.developer")));
        authors.Children.Add(FooterText("·"));
        authors.Children.Add(FooterLink("https://vk.ru", "https://vk.ru"));
        authors.Children.Add(FooterText("·"));
        authors.Children.Add(FooterText(T("footer.license")));
        Grid.SetColumn(authors, 1);
        grid.Children.Add(authors);

        var version = new TextBlock
        {
            Text = "v" + AppInfo.Version + " · " + AppInfo.Build,
            FontSize = S(16),
            FontWeight = FontWeight.Bold,
            FontFamily = new FontFamily("Segoe UI"),
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        }.Themed(TextBlock.ForegroundProperty, "FlHeaderTextBrush");
        Grid.SetColumn(version, 2);
        grid.Children.Add(version);

        border.Child = grid;
        return border;
    }

    private Control BuildBodyLayout()
    {
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("300,*"),
            Background = Brushes.Transparent
        };

        // Левая панель разделов — карточка SiaBlank (ThemeCard.card).
        var sidebar = new ThemeCard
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
        stack.Children.Add(MenuItem("settings", IconData.Gear, T("server.nav.settings")));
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

    private static void UpdateHeaderButtons()
    {
        foreach (var pair in LangButtons)
            pair.Value.Classes.Set("active", string.Equals(Localizer.Instance.Language, pair.Key, StringComparison.OrdinalIgnoreCase));
        foreach (var pair in ThemeButtons)
            pair.Value.Classes.Set("active", string.Equals(ThemeManager.Current.Id, pair.Key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Запуск SiaUpdater из шапки: обновление самого SiaDeskServer, решение — за человеком.</summary>
    private async void OnUpdaterClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var error = SelfUpdater.Launch();
        if (error is not null)
        {
            Program.Log("шапка: обновление SiaDeskServer — " + error);
            await Message(T("header.update_title"), error, error: true);
            return;
        }

        Program.Log("шапка: открыли SiaUpdater для SiaDeskServer — обновление запустит человек");
        await Message(T("header.update_title"), T("header.update_opened"));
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

    private static void UpdateMaximizeIcon()
    {
        if (_self is null || _maxIcon is null) return;
        var maximized = _self.WindowState == WindowState.Maximized;
        _maxIcon.Data = StreamGeometry.Parse(maximized ? IconData.Restore : IconData.Maximize);
        if (_maxButton is not null)
            ToolTip.SetTip(_maxButton, T(maximized ? "server.window.restore" : "window.maximize"));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) UpdateMaximizeIcon();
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

    private static Bitmap? LoadLogoBitmap(string themeId)
    {
        try
        {
            var id = NormalizeTheme(themeId);
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray-ss-" + id + ".png");
            if (System.IO.File.Exists(path)) return new Bitmap(path);

            var fallback = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray-ss-luma-1.png");
            if (System.IO.File.Exists(fallback)) return new Bitmap(fallback);

            using var stream = AssetLoader.Open(new Uri("avares://SiaDeskServer/Assets/icon.ico"));
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            Program.Log("знак Ss: " + ex.Message);
            return null;
        }
    }

    private static string NormalizeTheme(string? id) =>
        id is "vectra-9" or "kiber-7" or "luma-1" ? id : "luma-1";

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
        var id = ThemeManager.Current.Id;

        // Знак Ss в шапке.
        if (_headerLogo is not null)
        {
            var next = LoadLogoBitmap(id);
            if (next is not null)
            {
                var old = _headerLogoBitmap;
                _headerLogoBitmap = next;
                _headerLogo.Source = next;
                old?.Dispose();
            }
        }

        // Icon окна и TrayIcon.Icon — немедленно, вместе с темой.
        var icon = LoadWindowIcon(id);
        if (icon is not null) _self.Icon = icon;
        if (_tray is not null && icon is not null) _tray.Icon = icon;
    }

    private void OnThemeChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnThemeChanged);
            return;
        }
        try
        {
            UpdateThemeIcons();
            UpdateHeaderButtons();
            PaintMenu();
            _ = RefreshAsync(silent: true);
        }
        catch (Exception ex) { Program.Log("тема: " + ex.Message); }
    }

    private void OnLocalizerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "Language") return;
        ScheduleRebuild();
    }

    private void OnSettingsChanged(UiSettings ui)
    {
        if (Math.Abs(ui.FontSize - _appliedFontSize) < 0.01 && Math.Abs(ui.Zoom - _appliedZoom) < 0.001) return;
        _appliedFontSize = ui.FontSize;
        _appliedZoom = ui.Zoom;
        ScheduleRebuild();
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

    private void OnClosed()
    {
        Localizer.Instance.PropertyChanged -= OnLocalizerChanged;
        ThemeManager.Changed -= OnThemeChanged;
        SettingsKit.Changed -= OnSettingsChanged;

        _refreshTimer?.Stop();
        _refreshTimer = null;
        _clipTimer?.Stop();
        _clipTimer = null;
        _serviceTimer?.Stop();
        _serviceTimer = null;
        StopDemoPreview();
        _noticeTimer?.Stop();
        _noticeTimer = null;

        _headerLogo = null;
        _headerLogoBitmap?.Dispose();
        _headerLogoBitmap = null;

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
            var icon = LoadWindowIcon(ThemeManager.Current.Id);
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

    private static ThemeCard Card(string title)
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

        var card = new ThemeCard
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
