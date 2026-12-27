/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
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

    /// <summary>
    /// SiaBlank canon: settings ≈85 % owner width/height (min 880), ≤90 %/88 %, centered on owner.
    /// Сначала размеры, затем — после раскладки — жёсткое центрирование по фактическому
    /// внешнему прямоугольнику Win32 (GetWindowRect). Раньше половина невидимой DWM-рамки
    /// сдвигала окно вправо-вниз; теперь центр Owner и SettingsWindow совпадают с точностью до пикселя.
    /// Позиция ограничена пересечением видимой области Owner и рабочей области экрана.
    /// </summary>
    public static void FitProportionalToOwner(Window window)
    {
        Window? owner = window.Owner as Window;
        if (owner is null) { ApplyWorkAreaFit(window, 1122, 748, 880, 560); return; }
        double parentWidth = owner.Bounds.Width > 0 ? owner.Bounds.Width : owner.Width;
        double parentHeight = owner.Bounds.Height > 0 ? owner.Bounds.Height : owner.Height;
        if (parentWidth <= 0 || parentHeight <= 0) return;
        double targetWidth = Math.Min(Math.Max(parentWidth * 0.85, 880), parentWidth * 0.90);
        double targetHeight = Math.Min(Math.Max(parentHeight * 0.85, 560), parentHeight * 0.88);
        // Минимум не имеет права вытолкнуть форму за очень маленького владельца.
        if (targetWidth < window.MinWidth) window.MinWidth = targetWidth;
        if (targetHeight < window.MinHeight) window.MinHeight = targetHeight;
        window.Width = targetWidth;
        window.Height = targetHeight;
        // WindowStartupLocation=CenterOwner даёт стартовую позицию; ниже — точная поправка
        // после того, как Avalonia применит новые Width/Height и пересчитает Bounds.
        Dispatcher.UIThread.Post(() => CenterExactlyOnOwner(window), DispatcherPriority.Loaded);
    }

    private static void CenterExactlyOnOwner(Window window)
    {
        if (!window.IsVisible || window.Owner is not Window owner || owner.Bounds.Width <= 0 || owner.Bounds.Height <= 0) return;
        var screen = window.Screens.ScreenFromWindow(owner) ?? window.Screens.ScreenFromWindow(window)
            ?? window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        double scaling = screen?.Scaling is > 0 ? screen.Scaling : 1.0;

        PixelPoint ownerTopLeft = owner.PointToScreen(new Point(0, 0));
        PixelPoint ownerBottomRight = owner.PointToScreen(new Point(owner.Bounds.Width, owner.Bounds.Height));
        int ownerLeft = Math.Min(ownerTopLeft.X, ownerBottomRight.X);
        int ownerRight = Math.Max(ownerTopLeft.X, ownerBottomRight.X);
        int ownerTop = Math.Min(ownerTopLeft.Y, ownerBottomRight.Y);
        int ownerBottom = Math.Max(ownerTopLeft.Y, ownerBottomRight.Y);
        if (ownerRight <= ownerLeft || ownerBottom <= ownerTop) return;

        int allowedLeft = ownerLeft, allowedRight = ownerRight, allowedTop = ownerTop, allowedBottom = ownerBottom;
        if (screen is not null)
        {
            PixelRect work = screen.WorkingArea;
            allowedLeft = Math.Max(allowedLeft, work.X);
            allowedTop = Math.Max(allowedTop, work.Y);
            allowedRight = Math.Min(allowedRight, work.X + work.Width);
            allowedBottom = Math.Min(allowedBottom, work.Y + work.Height);
        }
        if (allowedRight <= allowedLeft || allowedBottom <= allowedTop) return;

        if (!TryGetOuterBounds(window, out int outerLeft, out int outerTop, out int outerRight, out int outerBottom)) return;
        int outerWidth = outerRight - outerLeft, outerHeight = outerBottom - outerTop;
        if (outerWidth <= 0 || outerHeight <= 0) return;
        int availableWidth = allowedRight - allowedLeft, availableHeight = allowedBottom - allowedTop;

        if (outerWidth > availableWidth || outerHeight > availableHeight)
        {
            // На совсем маленьком экране/окне Owner жертвуем долей 85 %, но форма обязана
            // целиком поместиться: ужимаем контент на разницу между внешним и клиентским размером.
            double contentWidth = window.Bounds.Width > 0 ? window.Bounds.Width : window.Width;
            double contentHeight = window.Bounds.Height > 0 ? window.Bounds.Height : window.Height;
            int frameWidth = Math.Max(0, outerWidth - (int)Math.Round(contentWidth * scaling));
            int frameHeight = Math.Max(0, outerHeight - (int)Math.Round(contentHeight * scaling));
            double fittedWidth = Math.Floor((availableWidth - frameWidth) / scaling * 100.0) / 100.0;
            double fittedHeight = Math.Floor((availableHeight - frameHeight) / scaling * 100.0) / 100.0;
            bool changed = false;
            if (fittedWidth >= 320 && fittedWidth < contentWidth - 0.01)
            {
                window.MinWidth = Math.Min(window.MinWidth, fittedWidth);
                window.Width = fittedWidth;
                changed = true;
            }
            if (fittedHeight >= 240 && fittedHeight < contentHeight - 0.01)
            {
                window.MinHeight = Math.Min(window.MinHeight, fittedHeight);
                window.Height = fittedHeight;
                changed = true;
            }
            if (changed) Dispatcher.UIThread.Post(() => CenterExactlyOnOwner(window), DispatcherPriority.Loaded);
            return;
        }

        int desiredLeft = (int)Math.Round((ownerLeft + ownerRight - outerWidth) / 2.0);
        int desiredTop = (int)Math.Round((ownerTop + ownerBottom - outerHeight) / 2.0);
        int left = Math.Clamp(desiredLeft, allowedLeft, allowedRight - outerWidth);
        int top = Math.Clamp(desiredTop, allowedTop, allowedBottom - outerHeight);
        if (outerLeft != left || outerTop != top) window.Position = new PixelPoint(left, top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out WinRect rect);

    private static bool TryGetOuterBounds(Window window, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        try
        {
            IntPtr handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out WinRect rect)) return false;
            left = rect.Left;
            top = rect.Top;
            right = rect.Right;
            bottom = rect.Bottom;
            return right > left && bottom > top;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            return false;
        }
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
