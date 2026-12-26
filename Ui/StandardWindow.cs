/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.ComponentModel;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace SiaDeskServer.Ui;

/// <summary>
/// Единая кастомная форма Стандарта №2 для вспомогательных окон SiaDeskClient:
/// акцентная внешняя рамка, шапка SiaBlank, знак Sc, системные кнопки справа.
/// Наследники наполняют BodyHost; цвета и шрифты приходят только из активной темы.
/// </summary>
public partial class StandardWindow : Window
{
    private string _titleKey = "app.name";
    private string? _subtitleKey;
    private string _titleLiteral = AppInfo.Name;
    private string _subtitleLiteral = "";
    private bool _literalTitle;
    private Bitmap? _logoBitmap;
    private InstanceInfoBar? _instanceBar;

    public Localizer Loc => Localizer.Instance;

    public StandardWindow()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
        FontSize = UiTypography.Px(18);
        if (this.FindControl<TextBlock>("TitleText") is { } titleStyle)
        {
            titleStyle.FontSize = UiTypography.Px(24);
        }
        if (this.FindControl<TextBlock>("SubtitleText") is { } subtitleStyle)
        {
            subtitleStyle.FontSize = UiTypography.Px(16);
            subtitleStyle.FontWeight = Avalonia.Media.FontWeight.Normal;
            subtitleStyle.Opacity = 1;
        }

        if (this.FindControl<ContentControl>("InstanceInfoBarHost") is { } infoHost)
        {
            _instanceBar = new InstanceInfoBar(this,
                () => Localizer.Instance.Format("instance.server_id_fmt", AppInfo.InstanceId),
                () => AppInfo.InstanceId);
            infoHost.Content = _instanceBar;
        }

        if (this.FindControl<Button>("MinimizeButton") is { } min)
            min.Click += (_, _) => WindowState = WindowState.Minimized;
        if (this.FindControl<Button>("MaximizeButton") is { } max)
            max.Click += (_, _) => WindowChrome.ToggleMaximize(this);
        if (this.FindControl<Button>("CloseButton") is { } close)
            close.Click += (_, _) => Close();

        ThemeManager.Changed += OnThemeChanged;
        Localizer.Instance.PropertyChanged += OnLocalizerChanged;
        Closed += (_, _) =>
        {
            ThemeManager.Changed -= OnThemeChanged;
            Localizer.Instance.PropertyChanged -= OnLocalizerChanged;
            _logoBitmap?.Dispose();
            _logoBitmap = null;
        };

        Opened += (_, _) =>
        {
            if (this.FindControl<Border>("HeaderBar") is { } header)
                WindowChrome.AttachDrag(this, header);
            RefreshHeader();
        };
        RefreshHeader();
    }

    /// <summary>Заголовок и подзаголовок из словаря lang/{ru,en,zh}.json.</summary>
    protected void ConfigureHeader(string titleKey, string? subtitleKey = null)
    {
        _literalTitle = false;
        _titleKey = titleKey;
        _subtitleKey = subtitleKey;
        RefreshHeader();
    }

    /// <summary>Заголовок с динамическим именем (например, имя подключаемого ПК).</summary>
    protected void SetHeaderLiteral(string title, string subtitle = "")
    {
        _literalTitle = true;
        _titleLiteral = title;
        _subtitleLiteral = subtitle;
        RefreshHeader();
    }

    /// <summary>Содержимое формы. Поля уже должны использовать тему и словарь.</summary>
    protected void SetBody(Control content)
    {
        if (this.FindControl<ContentControl>("BodyHost") is { } host)
            host.Content = content;
    }

    /// <summary>Размеры очередной стандартной формы (в DIP), одинаковый минимум для всех.</summary>
    protected void SetFormSize(double width, double height, double minWidth = 560, double minHeight = 420)
    {
        Width = width;
        Height = height;
        MinWidth = minWidth;
        MinHeight = minHeight;
    }

    private void OnThemeChanged() => Dispatcher.UIThread.Post(RefreshHeader);

    private void OnLocalizerChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(RefreshHeader);

    private void RefreshHeader()
    {
        _instanceBar?.Refresh();
        if (this.FindControl<TextBlock>("TitleText") is { } title)
        {
            title.Text = _literalTitle ? _titleLiteral : Localizer.Instance[_titleKey];
            Title = title.Text ?? AppInfo.Name;
        }

        if (this.FindControl<TextBlock>("SubtitleText") is { } subtitle)
        {
            var text = _literalTitle ? _subtitleLiteral : (_subtitleKey is null ? "" : Localizer.Instance[_subtitleKey]);
            subtitle.Text = text;
            subtitle.IsVisible = !string.IsNullOrWhiteSpace(text);
        }

        try
        {
            var id = ThemeManager.Current.Id;
            if (id is not ("vectra-9" or "kiber-7")) id = "luma-1";
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "tray-ss-" + id + ".png");
            if (!File.Exists(path) || this.FindControl<Image>("HeaderLogo") is not { } logo) return;
            var next = new Bitmap(path);
            var old = _logoBitmap;
            _logoBitmap = next;
            logo.Source = next;
            old?.Dispose();
        }
        catch (Exception ex) { Program.Log("форма: знак Sc — " + ex.Message); }
    }

    /// <summary>Тематическая кнопка-ссылка на сайт SiaGlobe для подвала стандартной формы.</summary>
    protected static Button FooterSiteButton()
    {
        var button = new Button { Content = "https://siaplc.ru", Padding = new Avalonia.Thickness(0), MinHeight = 0 };
        button.Classes.Add("link");
        button.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://siaplc.ru")
                { UseShellExecute = true });
            }
            catch (Exception ex) { Program.Log("форма: сайт — " + ex.Message); }
        };
        return button;
    }

    protected void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    protected void OnMaximizeClick(object? sender, RoutedEventArgs e) => WindowChrome.ToggleMaximize(this);
}
