/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SiaDeskServer.Ui;

/// <summary>
/// Мост для императивных форм SiaDeskClient: привязать свойство к Fl…-токену темы,
/// чтобы цвет менялся сразу при переключении LUMA-1 / VECTRA-9 / KIBER-7.
/// </summary>
public static class UiStyle
{
    public static T Themed<T>(this T target, AvaloniaProperty property, string resourceKey) where T : AvaloniaObject
    {
        if (target is IResourceHost host)
            target.Bind(property, host.GetResourceObservable(resourceKey));
        return target;
    }

    public static TextBlock Body(this TextBlock text)
    {
        text.TextWrapping = TextWrapping.Wrap;
        return text.Themed(TextBlock.ForegroundProperty, "FlTextBrush");
    }

    public static TextBlock Muted(this TextBlock text)
    {
        text.TextWrapping = TextWrapping.Wrap;
        return text.Themed(TextBlock.ForegroundProperty, "FlMutedBrush");
    }

    public static TextBlock Accent(this TextBlock text)
    {
        text.TextWrapping = TextWrapping.Wrap;
        return text.Themed(TextBlock.ForegroundProperty, "FlAccentBrush");
    }

    public static Border Card(this Border border)
    {
        border.Themed(Border.BackgroundProperty, "FlPanelBrush");
        border.Themed(Border.BorderBrushProperty, "FlLineBrush");
        border.Themed(Border.BorderThicknessProperty, "FlCardThickness");
        border.Themed(Border.CornerRadiusProperty, "FlCardRadius");
        border.Padding = new Thickness(14, 12);
        return border;
    }

    public static Button Primary(this Button button)
    {
        if (!button.Classes.Contains("primary")) button.Classes.Add("primary");
        return button;
    }

    public static Button Ghost(this Button button)
    {
        if (!button.Classes.Contains("ghost")) button.Classes.Add("ghost");
        return button;
    }

    public static Button Link(this Button button)
    {
        if (!button.Classes.Contains("link")) button.Classes.Add("link");
        return button;
    }

    public static T WithClass<T>(this T control, string className) where T : StyledElement
    {
        if (!control.Classes.Contains(className)) control.Classes.Add(className);
        return control;
    }
}
