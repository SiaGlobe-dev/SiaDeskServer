/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        ThemeManager.Initialize(Path.Combine(AppContext.BaseDirectory, "themes"));
        Localizer.Instance.Initialize(Path.Combine(AppContext.BaseDirectory, "lang"));
        ThemeManager.Apply(UiPreferences.ReadString("ui_theme", "luma-1"), persist: false);
        Localizer.Instance.SetLanguage(UiPreferences.ReadString("ui_language", "ru"), persist: false);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var window = new MainWindow();
                desktop.MainWindow = window;
                ApiServer.Start(window);
            }
            catch (Exception ex)
            {
                Program.Log("ОКНО: " + ex);
                throw;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
