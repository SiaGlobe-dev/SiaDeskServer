/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SiaButtonKit;

namespace SiaDeskServer.Ui;

/// Тонкая полоса 24 px под верхней панелью: ID экземпляра моноширинно и
/// контурная кнопка копирования 24×24 (stroke 1.75) по Стандарту №1.
public sealed class InstanceInfoBar : Border
{
    private const string CopyGlyph = "M9 8h11v11H9z M5 15H4V4h11v1";

    private readonly TextBlock _text = new()
    {
        FontSize = 16,
        FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly Button _copy;
    private readonly Window _owner;
    private Func<string> _textProvider;
    private Func<string> _copyProvider;

    public InstanceInfoBar(Window owner, Func<string> textProvider, Func<string> copyProvider)
    {
        _owner = owner;
        _textProvider = textProvider;
        _copyProvider = copyProvider;
        _text.FontSize = UiTypography.Px(16);
        Height = UiTypography.Px(28);
        SiaSettingsKit.SettingsKit.Changed += OnTypographyChanged;
        Padding = new Thickness(14, 0, 12, 0);
        BorderThickness = new Thickness(0, 0, 0, 1);
        this.Themed(Border.BackgroundProperty, "FlPanelBrush");
        this.Themed(Border.BorderBrushProperty, "FlLineBrush");
        _text.Themed(TextBlock.ForegroundProperty, "FlMutedBrush");
        _text.Themed(TextBlock.FontFamilyProperty, "FlMonoFont");

        var pathShape = new Path
        {
            Data = Geometry.Parse(CopyGlyph),
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            Fill = null,
            StrokeThickness = 1.75,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round
        };
        pathShape.Themed(Shape.StrokeProperty, "FlTextBrush");
        var icon = new Viewbox { Width = 24, Height = 24, Child = new Canvas { Width = 24, Height = 24, Children = { pathShape } } };
        _copy = new Button
        {
            Width = 24,
            Height = 24,
            MinHeight = 0,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Content = icon
        };
        _copy.Classes.Add("ghost");
        _copy.Click += async (_, _) =>
        {
            try
            {
                var id = _copyProvider();
                if (id.Length > 0 && _owner.Clipboard is { } clip) await clip.SetTextAsync(id);
            }
            catch { }
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(_text);
        Grid.SetColumn(_copy, 1);
        _copy.Margin = new Thickness(6, 0, 0, 0);
        grid.Children.Add(_copy);
        Child = grid;
        // Как в SiaDeskClient: переключатель из общих настроек действует сразу во всех окнах.
        UiPreferences.ShowInstanceIdChanged += Refresh;
        _owner.Closed += (_, _) =>
        {
            UiPreferences.ShowInstanceIdChanged -= Refresh;
            SiaSettingsKit.SettingsKit.Changed -= OnTypographyChanged;
        };
        Refresh();
    }

    private void OnTypographyChanged(SiaSettingsKit.UiSettings ui)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => OnTypographyChanged(ui)); return; }
        _text.FontSize = UiTypography.Px(16);
        Height = UiTypography.Px(28);
    }

    public void Refresh()
    {
        IsVisible = UiPreferences.ShowInstanceId;
        if (!IsVisible)
        {
            _text.Text = "";
            return;
        }
        _text.Text = _textProvider();
        ToolTip.SetTip(_copy, Localizer.Instance["instance.copy_id"]);
    }
}
