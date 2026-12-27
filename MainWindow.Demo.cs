/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

public sealed partial class MainWindow
{
    // ===================== раздел «Демо режим» =====================

    private static ToggleSwitch? _demoSwitch;
    private static TextBlock? _demoStatus;
    private static Image? _demoImage;
    private static DispatcherTimer? _demoTimer;

    // Тумблер двигаем сами — в этот момент его событие не должно слать команду службе.
    private static bool _demoSyncing;

    /// <summary>
    /// Демо режим: анимацию рисует служба на Rust, а эта вкладка её включает,
    /// выключает и смотрит кадр. Своего рисунка у сервера нет.
    /// </summary>
    private Control BuildDemo()
    {
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(Heading(T("server.nav.demo")));

        var card = Card(T("server.demo.card"));
        var content = (StackPanel)card.Child!;

        content.Children.Add(new TextBlock
        {
            Text = T("server.demo.note"),
            FontSize = S(15),
            TextWrapping = TextWrapping.Wrap
        }.Body());

        _demoSwitch = new ToggleSwitch
        {
            Content = T("server.demo.toggle"),
            OnContent = T("toggle.on"),
            OffContent = T("toggle.off"),
            FontSize = S(18),
            IsChecked = false,
            Margin = new Thickness(0, 6, 0, 0)
        };
        _demoSwitch.Classes.Add("sia");
        _demoSwitch.IsCheckedChanged += (_, _) =>
        {
            if (_demoSyncing) return;          // это мы сами поставили — службе не шлём
            ToggleDemo(_demoSwitch.IsChecked == true);
        };
        content.Children.Add(_demoSwitch);

        // Анимация прямо в форме: тот же кадр, что служба отдаёт клиенту.
        _demoImage = new Image
        {
            Stretch = Stretch.Uniform,
            MaxHeight = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        content.Children.Add(_demoImage);

        _demoStatus = new TextBlock
        {
            Text = T("server.demo.sync_wait"),
            FontSize = S(14),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };
        _demoStatus.Themed(TextBlock.ForegroundProperty, "FlAccentBrush");
        content.Children.Add(_demoStatus);

        panel.Children.Add(card);

        // Что сейчас в службе — читаем при открытии вкладки.
        _ = SyncDemoAsync();

        return new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private static string Clock() => DateTime.Now.ToString("HH:mm:ss");

    /// <summary>Что сейчас в службе: включено ли демо. Тумблер всегда показывает её правду.</summary>
    private async Task SyncDemoAsync()
    {
        bool? state;

        try { state = await ClipAgent.DemoStatusAsync(); }
        catch { state = null; }

        if (state is null)
        {
            if (_demoStatus is not null)
                _demoStatus.Text = Clock() + " · " + T("server.demo.service_offline");
            return;
        }

        ApplyDemoState(state.Value);
        StartDemoPreview();

        if (_demoStatus is not null)
            _demoStatus.Text = TF("server.demo.status_in_service_fmt", Clock(),
                T(state.Value ? "server.demo.on" : "server.demo.off"));
    }

    /// <summary>Поставить тумблер по состоянию службы. Своё событие не шлём.</summary>
    private static void ApplyDemoState(bool on)
    {
        if (_demoSwitch is not null && _demoSwitch.IsChecked != on)
        {
            _demoSyncing = true;
            try { _demoSwitch.IsChecked = on; }
            finally { _demoSyncing = false; }
        }
    }

    /// <summary>Смотреть кадр службы раз в секунду.</summary>
    private static void StartDemoPreview()
    {
        if (_demoTimer is not null) return;

        _demoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _demoTimer.Tick += async (_, _) => await RefreshDemoAsync();
        _demoTimer.Start();

        _ = RefreshDemoAsync();
    }

    private static void StopDemoPreview()
    {
        _demoTimer?.Stop();
        _demoTimer = null;
        try
        {
            if (_demoImage?.Source is { } source)
            {
                _demoImage.Source = null;
                (source as IDisposable)?.Dispose();
            }
        }
        catch { }
    }

    /// <summary>Кадр из службы — только посмотреть (тот же кадр уходит клиенту в потоке).</summary>
    private static async Task RefreshDemoAsync()
    {
        bool? state;

        try { state = await ClipAgent.DemoStatusAsync(); }
        catch { state = null; }

        if (state is false)
        {
            ApplyDemoState(false);
            ClearDemoImage();

            if (_demoStatus is not null)
                _demoStatus.Text = TF("server.demo.status_off_fmt", Clock());
            return;
        }

        if (state is true) ApplyDemoState(true);

        byte[]? png;

        try { png = await ClipAgent.DemoFrameAsync(); }
        catch { png = null; }

        if (png is not { Length: > 0 })
        {
            if (_demoStatus is not null)
                _demoStatus.Text = TF("server.demo.status_no_frame_fmt", Clock());
            return;
        }

        try
        {
            if (_demoImage is not null)
            {
                var fresh = new Avalonia.Media.Imaging.Bitmap(new System.IO.MemoryStream(png));
                var old = _demoImage.Source;
                _demoImage.Source = fresh;
                (old as IDisposable)?.Dispose();
            }
        }
        catch (Exception ex) { Program.Log("демо: кадр в форме — " + ex.Message); }

        if (_demoStatus is not null)
            _demoStatus.Text = TF("server.demo.status_frame_fmt", Clock(), png.Length / 1024);
    }

    /// <summary>Демо выключено — картинку убираем: пустое поле честнее застывшего кадра.</summary>
    private static void ClearDemoImage()
    {
        if (_demoImage is null) return;

        try
        {
            var old = _demoImage.Source;
            _demoImage.Source = null;
            (old as IDisposable)?.Dispose();
        }
        catch { }
    }

    /// <summary>Переключение демо: просим службу и показываем её НАСТОЯЩЕЕ состояние.</summary>
    private void ToggleDemo(bool on)
    {
        _ = ApplyDemoAsync(on);
    }

    private async Task ApplyDemoAsync(bool on)
    {
        string result;

        try { result = await ClipAgent.DemoAsync(on); }
        catch (Exception ex) { result = TF("server.demo.status_error_fmt", ex.Message); }

        // Не верим своему тумблеру: спрашиваем службу, что у неё на самом деле.
        bool? state;

        try { state = await ClipAgent.DemoStatusAsync(); }
        catch { state = null; }

        if (state is not null) ApplyDemoState(state.Value);

        if (_demoStatus is not null)
            _demoStatus.Text = Clock() + " · " + result +
                               (state is null ? "" : state.Value ? T("server.demo.verified_on") : T("server.demo.verified_off"));
    }
}
