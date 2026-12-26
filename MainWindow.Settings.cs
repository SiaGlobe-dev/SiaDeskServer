/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

public sealed partial class MainWindow
{
    // ===================== раздел «Настройки» =====================

    /// <summary>
    /// Черновик введённых человеком значений. Пересборка окна при смене языка/темы/шрифта
    /// берёт значения отсюда, поэтому введённые порт, bind, логин, имя устройства и
    /// положение слайдеров не сбрасываются.
    /// </summary>
    private static class Draft
    {
        public static string Port = "48803";
        public static string Bind = "0.0.0.0";
        public static string Mode = "high";
        public static int Quality = 80;
        public static int Fps = 15;
        public static int Scale = 100;
        public static bool DrawCursor;
        public static bool TrustLan = true;
        public static string ExtraTrustedIps = "";
        public static string Login = "ElenaMe";
        public static string Password = "";
        public static string Password2 = "";
        public static string DeviceName = "";
        public static string DeviceKey = "";
        public static bool DeviceKeyVisible;
    }

    private static TextBox? _portBox;
    private static TextBox? _bindBox;
    private static Slider? _qualitySlider;
    private static Slider? _fpsSlider;
    private static Slider? _scaleSlider;
    private static CheckBox? _cursorBox;
    private static Button? _modeWide;
    private static Button? _modePrimary;

    private Control BuildSettings()
    {
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(Heading(T("server.nav.settings")));

        var card = Card(T("server.settings.capture_card"));
        var content = (StackPanel)card.Child!;

        content.Children.Add(new TextBlock
        {
            Text = T("server.settings.mode_label"),
            FontSize = S(15)
        }.Muted());

        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        _modeWide = Action(T("server.mode.wide"), () => SetMode("high"), secondary: Draft.Mode != "high");
        _modePrimary = Action(T("server.mode.primary"), () => SetMode("primary"), secondary: Draft.Mode != "primary");
        modes.Children.Add(_modeWide);
        modes.Children.Add(_modePrimary);
        content.Children.Add(modes);

        _qualitySlider = MakeSlider(30, 100, Draft.Quality, 10, T("server.settings.quality"));
        _qualitySlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_syncing && !_building)
                Draft.Quality = (int)Math.Round(_qualitySlider!.Value);
        };
        content.Children.Add(SliderRow(T("server.settings.quality"), _qualitySlider));

        _fpsSlider = MakeSlider(1, 30, Draft.Fps, 1, T("server.settings.fps"));
        _fpsSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_syncing && !_building)
                Draft.Fps = (int)Math.Round(_fpsSlider!.Value);
        };
        content.Children.Add(SliderRow(T("server.settings.fps"), _fpsSlider));

        _scaleSlider = MakeSlider(10, 100, Draft.Scale, 10, T("server.settings.scale_tip"));
        _scaleSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_syncing && !_building)
                Draft.Scale = (int)Math.Round(_scaleSlider!.Value);
        };
        content.Children.Add(SliderRow(T("server.settings.scale"), _scaleSlider));

        _cursorBox = new CheckBox
        {
            Content = T("server.settings.cursor"),
            FontSize = S(15),
            IsChecked = Draft.DrawCursor
        };
        _cursorBox.IsCheckedChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.DrawCursor = _cursorBox?.IsChecked == true;
        };
        content.Children.Add(_cursorBox);

        panel.Children.Add(card);

        var net = Card(T("server.settings.network_card"));
        var netContent = (StackPanel)net.Child!;

        _portBox = new TextBox { Text = Draft.Port, FontSize = S(15), Width = 160 };
        _portBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.Port = _portBox?.Text ?? "";
        };
        _bindBox = new TextBox { Text = Draft.Bind, FontSize = S(15), Width = 200 };
        _bindBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.Bind = _bindBox?.Text ?? "";
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        row.Children.Add(Field(T("server.settings.port"), _portBox));
        row.Children.Add(Field(T("server.settings.bind"), _bindBox));
        netContent.Children.Add(row);

        var portNote = new TextBlock
        {
            Text = T("server.settings.port_note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        };
        portNote.Themed(TextBlock.ForegroundProperty, "FlWarnBrush");
        netContent.Children.Add(portNote);

        panel.Children.Add(net);

        PaintMode();
        return Section(
            new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Action(T("btn.apply"), async () => await SaveConfigAsync(restart: false)),
            Action(T("server.settings.apply_restart"), async () => await SaveConfigAsync(restart: true), secondary: true));
    }

    private Control SliderRow(string label, Slider slider)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*,90") };

        var text = new TextBlock
        {
            Text = label,
            FontSize = S(15),
            VerticalAlignment = VerticalAlignment.Center
        }.Muted();

        var value = new TextBlock
        {
            Text = ((int)Math.Round(slider.Value)).ToString(CultureInfo.InvariantCulture),
            FontSize = S(15),
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        }.Body();

        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
                value.Text = ((int)Math.Round(slider.Value)).ToString(CultureInfo.InvariantCulture);
        };

        Grid.SetColumn(text, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
        grid.Children.Add(text);
        grid.Children.Add(slider);
        grid.Children.Add(value);
        return grid;
    }

    private Slider MakeSlider(double min, double max, double value, double step, string tip)
    {
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.Classes.Add("aged");
        ToolTip.SetTip(slider, tip);
        return slider;
    }

    private static void SetMode(string mode)
    {
        Draft.Mode = mode;
        PaintMode();
    }

    private static void PaintMode()
    {
        if (_modeWide is null || _modePrimary is null) return;

        var wide = Draft.Mode == "high";
        _modeWide.Classes.Set("primary", wide);
        _modeWide.Classes.Set("ghost", !wide);
        _modePrimary.Classes.Set("primary", !wide);
        _modePrimary.Classes.Set("ghost", wide);
    }

    private async Task SaveConfigAsync(bool restart)
    {
        var body = new JsonObject
        {
            ["mode"] = Draft.Mode,
            ["quality"] = Draft.Quality,
            ["fps"] = Draft.Fps,
            ["scale"] = Draft.Scale / 100.0,
            ["draw_cursor"] = Draft.DrawCursor
        };

        if (int.TryParse(Draft.Port.Trim(), out var port) && port > 0) body["port"] = port;
        if (!string.IsNullOrWhiteSpace(Draft.Bind)) body["bind"] = Draft.Bind.Trim();

        var error = await ServerApi.SaveConfigAsync(body);
        if (error is not null)
        {
            Program.Log("настройки: " + error);
            await Message(T("server.settings.save_error_title"), error, error: true);
            return;
        }

        if (restart)
        {
            await ServerApi.ShutdownAsync();
            await Task.Delay(600);

            var started = await ServerApi.ServiceAsync("start");
            Program.Log("перезапуск: " + (started ?? "служба запущена"));
        }

        await RefreshAsync(silent: false);
    }
}
