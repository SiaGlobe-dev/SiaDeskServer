/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;

namespace SiaDeskServer.Ui;

/// <summary>
/// Типографика SiaDeskServer по канону SiaBlank: FontSize — это BaseFontSize
/// основного текста. Роли: body ×1.00, secondary ×0.85 (пол ≥14), card title
/// ×1.15, main title ×1.30. Zoom отдельно масштабирует геометрию и видимый кегль.
/// </summary>
public static class UiTypography
{
    public static double BaseFontSize
    {
        get
        {
            try
            {
                return Math.Round(Math.Clamp(SiaSettingsKit.SettingsKit.Current.FontSize, 14, 32), 2);
            }
            catch
            {
                return 20;
            }
        }
    }

    public static double Body => BaseFontSize;
    public static double Secondary => Math.Round(Math.Max(14, BaseFontSize * 0.85), 2);
    public static double CardTitle => Math.Round(BaseFontSize * 1.15, 2);
    public static double MainTitle => Math.Round(BaseFontSize * 1.30, 2);

    public static double ZoomScale
    {
        get
        {
            try { return Math.Clamp(SiaSettingsKit.SettingsKit.Current.Zoom, 0.8, 1.4); }
            catch { return 1.0; }
        }
    }

    /// <summary>Семантические роли для legacy-вызовов S(design): 16 → secondary, 18/20 → body, 22 → card title, 24+ → main title.</summary>
    public static double Px(double designPxAt20)
    {
        double role = designPxAt20 <= 16 ? Secondary
            : designPxAt20 <= 20 ? Body
            : designPxAt20 <= 22 ? CardTitle
            : MainTitle;
        return Math.Round(role * ZoomScale, 2);
    }
}
