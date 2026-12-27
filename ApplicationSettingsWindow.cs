/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

/// <summary>
/// Настройки SiaDeskServer в одном формате SiaBlank: немодальная обычная широкая форма,
/// язык и тема выбираются только в шапке главного окна; здесь — отображение, трей и паспорт.
/// Все видимые тексты привязаны к BaseFontSize через UiTypography.Px и обновляются живьём.
/// </summary>
public sealed class ApplicationSettingsWindow : StandardWindow
{
    private static ApplicationSettingsWindow? _open;
    private bool _building;
    private CheckBox? _showInstanceIdBox;
    private TextBlock? _ipcStatus;
    private readonly List<Action> _fontUpdates = new();
    private readonly DispatcherTimer _ipcTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private static string IpcPipeName => "sia.deskserver";

    public static void ShowSingleton(Window? owner)
    {
        if (_open is { } alive && alive.IsVisible)
        {
            alive.Activate();
            return;
        }

        _open = new ApplicationSettingsWindow();
        if (owner is not null) _open.Show(owner); else _open.Show();
        _open.Activate();
    }

    public ApplicationSettingsWindow()
    {
        SetFormSize(1122, 748, 880, 560);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ConfigureHeader("settings.title", "settings.subtitle");
        Localizer.Instance.PropertyChanged += OnLocalizationChanged;
        ThemeManager.Changed += Rebuild;
        SiaSettingsKit.SettingsKit.Changed += OnTypographyChanged;
        UiPreferences.ShowInstanceIdChanged += SyncShowInstanceIdBox;
        _ipcTimer.Tick += (_, _) => RefreshIpcStatus();
        Opened += (_, _) => { WindowChrome.FitProportionalToOwner(this); RefreshIpcStatus(); _ipcTimer.Start(); };
        Closed += (_, _) =>
        {
            Localizer.Instance.PropertyChanged -= OnLocalizationChanged;
            ThemeManager.Changed -= Rebuild;
            SiaSettingsKit.SettingsKit.Changed -= OnTypographyChanged;
            UiPreferences.ShowInstanceIdChanged -= SyncShowInstanceIdBox;
            _ipcTimer.Stop();
            _showInstanceIdBox = null;
            _ipcStatus = null;
            _fontUpdates.Clear();
            if (ReferenceEquals(_open, this)) _open = null;
        };
        BuildBody();
    }

    private static string T(string key) => Localizer.Instance[key];

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(BuildBody);

    private void Rebuild() => Dispatcher.UIThread.Post(BuildBody);

    /// <summary>Каждый текстовый узел настроек получает роль от BaseFontSize и живьём следует за ползунком.</summary>
    private TextBlock Typo(TextBlock block, double designPx)
    {
        block.FontSize = UiTypography.Px(designPx);
        _fontUpdates.Add(() => block.FontSize = UiTypography.Px(designPx));
        return block;
    }

    private T Typo<T>(T control, double designPx) where T : TemplatedControl
    {
        control.FontSize = UiTypography.Px(designPx);
        _fontUpdates.Add(() => control.FontSize = UiTypography.Px(designPx));
        return control;
    }

    private void OnTypographyChanged(SiaSettingsKit.UiSettings ui) => Dispatcher.UIThread.Post(ApplyTypography);

    /// <summary>Шапка StandardWindow и всё тело настроек: main title ×1.30, card title ×1.15,
    /// основной текст ×1.00, пояснения ×0.85. Живьём, без пересоздания формы и скачка окна.</summary>
    private void ApplyTypography()
    {
        FontSize = UiTypography.Px(18);
        if (this.FindControl<TextBlock>("TitleText") is { } title) title.FontSize = UiTypography.Px(24);
        if (this.FindControl<TextBlock>("SubtitleText") is { } subtitle)
        {
            subtitle.FontSize = UiTypography.Px(16);
            subtitle.FontWeight = FontWeight.Normal;
            subtitle.Opacity = 1;
        }
        foreach (var apply in _fontUpdates) apply();
    }

    /// <summary>Значение могли переключить из кода или другого окна — галочка следует за фактическим состоянием.</summary>
    private void SyncShowInstanceIdBox()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(SyncShowInstanceIdBox);
            return;
        }
        if (_showInstanceIdBox is not null && _showInstanceIdBox.IsChecked != UiPreferences.ShowInstanceId)
            _showInstanceIdBox.IsChecked = UiPreferences.ShowInstanceId;
    }

    private TextBlock Heading(string key) => Typo(new TextBlock
    {
        Text = T(key), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 4)
    }, 22).Accent();

    private TextBlock Note(string key) => Typo(new TextBlock
    {
        Text = T(key), Margin = new Thickness(0, 0, 0, 10)
    }, 16).Muted();

    private Border Card(Control content) => new Border { Child = content, Margin = new Thickness(0, 0, 0, 14) }.Card();

    private void BuildBody()
    {
        if (_building) return;
        _building = true;
        _fontUpdates.Clear();
        try
        {
            var ui = SiaSettingsKit.SettingsKit.Current;
            var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 24), Spacing = 0 };

            panel.Children.Add(Typo(new TextBlock
            {
                Text = T("settings.heading"), FontWeight = FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            }, 24).Accent());
            panel.Children.Add(Note("settings.lead"));

            // Язык и тема уже есть в шапке главного окна — дублирующих карточек здесь нет.

            // Отображение: FontSize = BaseFontSize (body ×1.00, secondary ×0.85, card ×1.15, title ×1.30).
            var fontValue = Typo(new TextBlock { Text = ((int)Math.Round(ui.FontSize)).ToString(CultureInfo.InvariantCulture) + " px", Width = 70 }, 18).Accent();
            fontValue.FontWeight = FontWeight.Bold;
            var fontRoles = Typo(new TextBlock { Text = FontRolesText(), Margin = new Thickness(0, 4, 0, 0) }, 16).Muted();
            var fontSlider = new Slider
            {
                Minimum = 14, Maximum = 32, TickFrequency = 1, IsSnapToTickEnabled = true,
                Value = Math.Clamp(ui.FontSize, 14, 32), Width = 440, Margin = new Thickness(0, 2, 12, 0)
            };
            fontSlider.Classes.Add("aged");
            fontSlider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || _building) return;
                var value = Math.Round(fontSlider.Value);
                fontValue.Text = value.ToString(CultureInfo.InvariantCulture) + " px";
                if (Math.Abs(ui.FontSize - value) < 0.01) return;
                ui.FontSize = value;
                SiaSettingsKit.SettingsKit.Save();
                fontRoles.Text = FontRolesText();
            };
            var fontRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { fontSlider, fontValue } };
            fontRow.Children.Add(Typo(new TextBlock
            {
                Text = T("settings.font_hint"), VerticalAlignment = VerticalAlignment.Center
            }, 16).Muted());

            var zoomValue = Typo(new TextBlock { Text = "", MinWidth = 96, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold }, 18).Body();
            var zoomMinus = ZoomStepButton("−");
            var zoomPlus = ZoomStepButton("+");
            void RefreshZoom()
            {
                double zoom = Math.Round(Math.Clamp(ui.Zoom, 0.8, 1.4), 2);
                zoomValue.Text = ((int)Math.Round(zoom * 100)).ToString(CultureInfo.InvariantCulture) + " %";
                zoomMinus.IsEnabled = zoom > 0.8001;
                zoomPlus.IsEnabled = zoom < 1.3999;
            }
            void ChangeZoom(double delta)
            {
                double next = Math.Round((Math.Clamp(ui.Zoom, 0.8, 1.4) + delta) * 20.0) / 20.0;
                next = Math.Clamp(next, 0.8, 1.4);
                if (Math.Abs(next - ui.Zoom) < 0.0001) { RefreshZoom(); return; }
                ui.Zoom = next;
                SiaSettingsKit.SettingsKit.Save();
                RefreshZoom();
                Dispatcher.UIThread.Post(BuildBody);
            }
            zoomMinus.Click += (_, _) => ChangeZoom(-0.05);
            zoomPlus.Click += (_, _) => ChangeZoom(0.05);
            RefreshZoom();
            var zoomRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { zoomMinus, zoomValue, zoomPlus } };

            var display = new StackPanel();
            display.Children.Add(Heading("settings.display"));
            display.Children.Add(Note("settings.display_hint"));
            display.Children.Add(Typo(new TextBlock { Text = T("settings.font_size"), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 4, 0, 0) }, 18));
            display.Children.Add(fontRow);
            display.Children.Add(fontRoles);
            display.Children.Add(Typo(new TextBlock { Text = T("settings.zoom"), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 10, 0, 0) }, 18));
            display.Children.Add(zoomRow);
            // Как в общих настройках SiaDeskClient: отдельная галочка скрывает тонкую
            // полосу с ID экземпляра под шапкой во всех окнах, не влияя на остальное.
            var showInstanceId = Typo(new CheckBox
            {
                Content = T("settings.show_instance_id"),
                IsChecked = UiPreferences.ShowInstanceId,
                Margin = new Thickness(0, 16, 0, 4)
            }, 18);
            _showInstanceIdBox = showInstanceId;
            showInstanceId.IsCheckedChanged += (_, _) =>
            {
                if (_building) return;
                var on = showInstanceId.IsChecked == true;
                if (UiPreferences.ShowInstanceId == on) return;
                UiPreferences.SetShowInstanceId(on);
                Program.Log("настройки: полоса ID сервера = " + (on ? "вкл" : "выкл"));
            };
            display.Children.Add(showInstanceId);
            display.Children.Add(Note("settings.show_instance_id_note"));
            panel.Children.Add(Card(display));

            // Трей: значения старого ui.json, без изменения формата хранения.
            var startTray = Typo(new CheckBox { Content = T("settings.start_in_tray"), IsChecked = ui.StartInTray, Margin = new Thickness(0, 0, 0, 6) }, 18);
            startTray.IsCheckedChanged += (_, _) =>
            {
                if (_building) return;
                ui.StartInTray = startTray.IsChecked == true;
                SiaSettingsKit.SettingsKit.Save();
            };
            var openMax = Typo(new CheckBox { Content = T("settings.open_maximized"), IsChecked = ui.OpenMaximized }, 18);
            openMax.IsCheckedChanged += (_, _) =>
            {
                if (_building) return;
                ui.OpenMaximized = openMax.IsChecked == true;
                SiaSettingsKit.SettingsKit.Save();
            };
            var tray = new StackPanel { Children = { Heading("settings.tray"), Note("settings.tray_hint"), startTray, openMax } };
            panel.Children.Add(Card(tray));

            // Паспорт из exe и безопасная строка номера книги.
            var about = new StackPanel();
            about.Children.Add(Heading("settings.about"));
            about.Children.Add(Note("settings.about_purpose"));
            about.Children.Add(InfoRow("settings.version", AppInfo.Version));
            about.Children.Add(InfoRow("settings.mode", AppInfo.Build));
            about.Children.Add(InfoRow("settings.build_time", AppInfo.BuildTime));
            about.Children.Add(InfoRow("settings.book_number", MaskBook(AppInfo.BookNumber)));
            _ipcStatus = Typo(new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center }, 16).Body();
            _ipcStatus.Themed(TextBlock.FontFamilyProperty, "FlMonoFont");
            RefreshIpcStatus();
            about.Children.Add(_ipcStatus);
            about.Children.Add(AuthorLine());
            panel.Children.Add(Card(about));
            // Закрытие — только системной кнопкой × в шапке; изменения сохраняются сразу.

            SetBody(new ScrollViewer
            {
                Content = panel,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            ApplyTypography();
        }
        finally
        {
            _building = false;
        }
    }

    private Control InfoRow(string key, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("230,*"),
            Margin = new Thickness(0, 3, 0, 3)
        };
        // Пары «ключ — значение» (Версия, Режим сборки, Сборка, Номер книги) — BaseFontSize ×1.00,
        // а не системный мелкий шрифт по умолчанию.
        var label = Typo(new TextBlock { Text = T(key), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, 18).Body();
        var val = Typo(new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }, 18).Body();
        Grid.SetColumn(label, 0);
        Grid.SetColumn(val, 1);
        grid.Children.Add(label);
        grid.Children.Add(val);
        return grid;
    }

    private Button ZoomStepButton(string glyph)
    {
        var button = Typo(new Button
        {
            Content = glyph, FontWeight = FontWeight.SemiBold,
            MinWidth = 46, MinHeight = 44, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        }, 18);
        button.Classes.Add("zoomStep");
        return button;
    }

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string FontRolesText() => string.Format(CultureInfo.InvariantCulture, T("settings.font_roles_fmt"),
        F(UiTypography.Px(18)), F(UiTypography.Px(16)), F(UiTypography.Px(22)), F(UiTypography.Px(24)));

    private void RefreshIpcStatus()
    {
        if (_ipcStatus is not null)
            _ipcStatus.Text = string.Format(CultureInfo.InvariantCulture, T("settings.ipc_status_fmt"), IpcPipeName, ApiServer.CommandCount);
    }

    /// <summary>Единая авторская строка: всегда строго по горизонтальному центру карточки.</summary>
    private WrapPanel AuthorLine()
    {
        var line = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        void Text(string value)
        {
            line.Children.Add(Typo(new TextBlock { Text = value, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, 16).Body());
        }
        void Link(string label, string url)
        {
            var button = Typo(new Button { Content = label, Padding = new Thickness(0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, 16);
            button.Classes.Add("link");
            button.Click += (_, _) => OpenUrl(url);
            line.Children.Add(button);
        }
        Text(T("footer.brand")); Text("·"); Link(T("footer.website"), "https://siaplc.ru"); Text("·"); Text(T("footer.developer")); Link("https://vk.ru", "https://vk.ru"); Text("·"); Text(T("footer.license"));
        return line;
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    /// Номер сервера показываем частично: установку можно узнать, но время создания скрыто.
    private static string MaskBook(string value)
    {
        var parts = value.Split('-');
        if (parts.Length == 6)
            return new string('*', parts[0].Length) + "-" + parts[1] + "-****-****-****-" + parts[5];
        return value.Length == 0 ? "—" : "***";
    }
}
