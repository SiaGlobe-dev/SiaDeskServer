/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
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
/// темы LUMA-1 / VECTRA-9 / KIBER-7, три языка, отображение, трей и паспорт сборки.
/// </summary>
public sealed class ApplicationSettingsWindow : StandardWindow
{
    private static ApplicationSettingsWindow? _open;
    private bool _building;
    private CheckBox? _showInstanceIdBox;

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
        SetFormSize(940, 760, 780, 620);
        ConfigureHeader("settings.title", "settings.subtitle");
        Localizer.Instance.PropertyChanged += OnLocalizationChanged;
        ThemeManager.Changed += Rebuild;
        UiPreferences.ShowInstanceIdChanged += SyncShowInstanceIdBox;
        Closed += (_, _) =>
        {
            Localizer.Instance.PropertyChanged -= OnLocalizationChanged;
            ThemeManager.Changed -= Rebuild;
            UiPreferences.ShowInstanceIdChanged -= SyncShowInstanceIdBox;
            _showInstanceIdBox = null;
            if (ReferenceEquals(_open, this)) _open = null;
        };
        BuildBody();
    }

    private static string T(string key) => Localizer.Instance[key];

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(BuildBody);

    private void Rebuild() => Dispatcher.UIThread.Post(BuildBody);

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

    private TextBlock Heading(string key) => new TextBlock
    {
        Text = T(key), FontSize = UiTypography.Px(20), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 4)
    }.Accent();

    private TextBlock Note(string key) => new TextBlock
    {
        Text = T(key), FontSize = UiTypography.Px(16), Margin = new Thickness(0, 0, 0, 10)
    }.Muted();

    private Border Card(Control content) => new Border { Child = content, Margin = new Thickness(0, 0, 0, 14) }.Card();

    private void BuildBody()
    {
        if (_building) return;
        _building = true;
        try
        {
            var ui = SiaSettingsKit.SettingsKit.Current;
            var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 24), Spacing = 0 };

            panel.Children.Add(new TextBlock
            {
                Text = T("settings.heading"), FontSize = UiTypography.Px(24), FontWeight = FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            }.Accent());
            panel.Children.Add(Note("settings.lead"));

            // Язык интерфейса: RU / EN / ZH, сразу во всех окнах.
            var langRow = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var item in new[] { ("ru", "RU", "lang.ru_tip"), ("en", "EN", "lang.en_tip"), ("zh", "ZH", "lang.zh_tip") })
            {
                var button = new Button
                {
                    Content = item.Item2, Tag = item.Item1, Margin = new Thickness(0, 0, 8, 0),
                    MinWidth = 64, HorizontalContentAlignment = HorizontalAlignment.Center
                };
                if (Localizer.Instance.Language == item.Item1) button.Primary(); else button.Ghost();
                button.FontWeight = FontWeight.Normal;
                ToolTip.SetTip(button, T(item.Item3));
                button.Click += (_, _) => Localizer.Instance.SetLanguage(item.Item1, persist: true);
                langRow.Children.Add(button);
            }
            panel.Children.Add(Card(new StackPanel { Children = { Heading("settings.language"), Note("settings.language_hint"), langRow } }));

            // Три обязательные темы. Активная выделена, переключение мгновенное.
            var themeRow = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var item in new[] { ("luma-1", "LUMA-1", "theme.luma_tip"), ("vectra-9", "VECTRA-9", "theme.vectra_tip"), ("kiber-7", "KIBER-7", "theme.kiber_tip") })
            {
                var button = new Button
                {
                    Content = item.Item2, Tag = item.Item1, Margin = new Thickness(0, 0, 8, 0), MinWidth = 96,
                    HorizontalContentAlignment = HorizontalAlignment.Center
                };
                if (ThemeManager.Current.Id == item.Item1) button.Primary(); else button.Ghost();
                button.FontWeight = FontWeight.Normal;
                ToolTip.SetTip(button, T(item.Item3));
                button.Click += (_, _) => ThemeManager.Apply(item.Item1, persist: true);
                themeRow.Children.Add(button);
            }
            panel.Children.Add(Card(new StackPanel { Children = { Heading("settings.theme"), Note("settings.theme_hint"), themeRow } }));

            // Отображение: живые ползунки старого SiaSettingsKit, чтобы не потерять настройки.
            var fontValue = new TextBlock { Text = ((int)Math.Round(ui.FontSize)).ToString(CultureInfo.InvariantCulture) + " px", Width = 70 }.Accent();
            fontValue.FontWeight = FontWeight.Bold;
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
            };
            var fontRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { fontSlider, fontValue } };
            fontRow.Children.Add(new TextBlock
            {
                Text = T("settings.font_hint"), FontSize = UiTypography.Px(16), VerticalAlignment = VerticalAlignment.Center
            }.Muted());

            var zoomValue = new TextBlock { Text = ((int)Math.Round(ui.Zoom * 100)).ToString(CultureInfo.InvariantCulture) + "%", Width = 70 }.Accent();
            zoomValue.FontWeight = FontWeight.Bold;
            var zoomSlider = new Slider
            {
                Minimum = 0.7, Maximum = 1.4, TickFrequency = 0.05, IsSnapToTickEnabled = true,
                Value = Math.Clamp(ui.Zoom, 0.7, 1.4), Width = 440, Margin = new Thickness(0, 2, 12, 0)
            };
            zoomSlider.Classes.Add("aged");
            zoomSlider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || _building) return;
                var value = Math.Round(zoomSlider.Value, 2);
                zoomValue.Text = ((int)Math.Round(value * 100)).ToString(CultureInfo.InvariantCulture) + "%";
                if (Math.Abs(ui.Zoom - value) < 0.001) return;
                ui.Zoom = value;
                SiaSettingsKit.SettingsKit.Save();
            };
            var zoomRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { zoomSlider, zoomValue } };

            var display = new StackPanel();
            display.Children.Add(Heading("settings.display"));
            display.Children.Add(Note("settings.display_hint"));
            display.Children.Add(new TextBlock { Text = T("settings.font_size"), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 4, 0, 0) });
            display.Children.Add(fontRow);
            display.Children.Add(new TextBlock { Text = T("settings.zoom"), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 10, 0, 0) });
            display.Children.Add(zoomRow);
            // Как в общих настройках SiaDeskClient: отдельная галочка скрывает тонкую
            // полосу с ID экземпляра под шапкой во всех окнах, не влияя на остальное.
            var showInstanceId = new CheckBox
            {
                Content = T("settings.show_instance_id"),
                IsChecked = UiPreferences.ShowInstanceId,
                Margin = new Thickness(0, 16, 0, 4)
            };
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
            var startTray = new CheckBox { Content = T("settings.start_in_tray"), IsChecked = ui.StartInTray, Margin = new Thickness(0, 0, 0, 6) };
            startTray.IsCheckedChanged += (_, _) =>
            {
                if (_building) return;
                ui.StartInTray = startTray.IsChecked == true;
                SiaSettingsKit.SettingsKit.Save();
            };
            var openMax = new CheckBox { Content = T("settings.open_maximized"), IsChecked = ui.OpenMaximized };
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
            panel.Children.Add(Card(about));

            // Подвал: каноническая подпись и ссылка на сайт.
            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            footer.Children.Add(new TextBlock { Text = T("footer.brand"), FontSize = UiTypography.Px(16) }.Body());
            footer.Children.Add(new TextBlock { Text = T("footer.license"), FontSize = UiTypography.Px(16) }.Body());
            footer.Children.Add(FooterSiteButton());
            footer.Children.Add(new TextBlock { Text = T("footer.developer"), FontSize = UiTypography.Px(16) }.Body());
            panel.Children.Add(footer);

            var doneRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var done = new Button { Content = T("settings.done"), MinWidth = 140, HorizontalContentAlignment = HorizontalAlignment.Center }.Primary();
            done.Click += (_, _) => Close();
            doneRow.Children.Add(done);
            panel.Children.Add(doneRow);

            SetBody(new ScrollViewer
            {
                Content = panel,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
        }
        finally
        {
            _building = false;
        }
    }

    private static Control InfoRow(string key, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("230,*"),
            Margin = new Thickness(0, 3, 0, 3)
        };
        var label = new TextBlock { Text = T(key), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }.Body();
        var val = new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }.Body();
        Grid.SetColumn(label, 0);
        Grid.SetColumn(val, 1);
        grid.Children.Add(label);
        grid.Children.Add(val);
        return grid;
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
