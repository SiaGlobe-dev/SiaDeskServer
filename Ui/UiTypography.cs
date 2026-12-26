/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;

namespace SiaDeskServer.Ui;

/// <summary>
/// Единая типографика SiaDeskServer по SiaGlobe.UI.Standard (раздел «Размер и
/// масштабирование шрифтов»). Проектные px заданы при базе 20; фактический
/// размер = design × K, где K = FontSize / 20 × Zoom. Тот же K масштабирует
/// шрифты всех окон, включая настройки, без мелких фиксированных кеглей.
/// </summary>
public static class UiTypography
{
    public static double K
    {
        get
        {
            try
            {
                var ui = SiaSettingsKit.SettingsKit.Current;
                return Math.Clamp((ui.FontSize / 20.0) * ui.Zoom, 0.7, 1.7);
            }
            catch
            {
                return 1.0;
            }
        }
    }

    public static double Px(double designPxAt20) => Math.Round(designPxAt20 * K, 2);
}
