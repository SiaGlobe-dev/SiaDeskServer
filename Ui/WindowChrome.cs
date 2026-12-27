/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace SiaDeskServer.Ui;

/// <summary>Единые помощники окон: перетаскивание шапки, разворот и подгонка под рабочую область.</summary>
public static class WindowChrome
{
    public static void AttachDrag(Window window, Control dragArea)
    {
        dragArea.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(window).Properties.IsLeftButtonPressed)
            {
                return;
            }

            if (e.Source is Visual source && IsInteractive(source, dragArea))
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                ToggleMaximize(window);
                return;
            }

            window.BeginMoveDrag(e);
        };
    }

    public static void ToggleMaximize(Window window)
    {
        window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    public static void ApplyWorkAreaFit(Window window, double designWidth, double designHeight, double minWidth, double minHeight)
    {
        double logicalWidth = designWidth;
        double logicalHeight = designHeight;
        var screen = window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        if (screen is not null && screen.Scaling > 0)
        {
            var workWidth = screen.WorkingArea.Width / screen.Scaling;
            var workHeight = screen.WorkingArea.Height / screen.Scaling;
            logicalWidth = Math.Min(designWidth, Math.Floor(workWidth * 0.94));
            logicalHeight = Math.Min(designHeight, Math.Floor(workHeight * 0.94));
            window.MinWidth = Math.Min(minWidth, Math.Floor(workWidth * 0.72));
            window.MinHeight = Math.Min(minHeight, Math.Floor(workHeight * 0.66));
        }
        else
        {
            window.MinWidth = minWidth;
            window.MinHeight = minHeight;
        }

        window.Width = Math.Max(logicalWidth, window.MinWidth);
        window.Height = Math.Max(logicalHeight, window.MinHeight);
    }

    /// <summary>SiaBlank canon: settings ≈85 % owner width/height (min 880), ≤90 %/88 %, centered on owner.</summary>
    public static void FitProportionalToOwner(Window window)
    {
        Window? owner = window.Owner as Window;
        if (owner is null) { ApplyWorkAreaFit(window, 1122, 748, 880, 560); return; }
        double parentWidth = owner.WindowState == WindowState.Normal && owner.Width > 0 ? owner.Width : owner.Bounds.Width;
        double parentHeight = owner.WindowState == WindowState.Normal && owner.Height > 0 ? owner.Height : owner.Bounds.Height;
        if (parentWidth <= 0 || parentHeight <= 0) return;
        window.Width = Math.Min(Math.Max(parentWidth * 0.85, 880), parentWidth * 0.90);
        window.Height = Math.Min(Math.Max(parentHeight * 0.85, 560), parentHeight * 0.88);
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var screen = window.Screens.ScreenFromWindow(owner) ?? window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        double scaling = screen?.Scaling is > 0 ? screen.Scaling : 1.0;
        PixelPoint center = owner.PointToScreen(new Point(parentWidth / 2.0, parentHeight / 2.0));
        window.Position = new PixelPoint(
            (int)Math.Round(center.X - window.Width * scaling / 2.0),
            (int)Math.Round(center.Y - window.Height * scaling / 2.0));
    }

    public static double WorkAreaHeightLimit(Window window, double fraction = 0.94)
    {
        var screen = window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        if (screen is null || screen.Scaling <= 0)
        {
            return double.PositiveInfinity;
        }

        return Math.Floor(screen.WorkingArea.Height / screen.Scaling * fraction);
    }

    private static bool IsInteractive(Visual source, Control root)
    {
        for (Visual? current = source; current is not null && !ReferenceEquals(current, root); current = current.GetVisualParent())
        {
            if (current is Button || current is TextBox || current is ComboBox || current is Slider
                || current is ToggleSwitch || current is CheckBox || current is RadioButton
                || current is ScrollBar || current is ListBox || current is ListBoxItem)
            {
                return true;
            }
        }

        return false;
    }
}
