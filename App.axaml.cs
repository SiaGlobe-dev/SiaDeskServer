/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SiaDeskServer.Ui;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Composition;

namespace SiaDeskServer;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Localizer.Instance.Initialize(Path.Combine(AppContext.BaseDirectory, "lang"));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                string baseDir = AppContext.BaseDirectory;
                string statePath = Path.Combine(baseDir, "ui.json");
                bool wasCanonical = UiMigration.IsCanonicalState(statePath);

                Assembly assembly = Assembly.GetExecutingAssembly();
                string manifestResource = assembly.GetManifestResourceNames()
                    .Single(name => name.EndsWith("ui.manifest.json", StringComparison.Ordinal));
                string manifestJson;
                using (Stream manifest = assembly.GetManifestResourceStream(manifestResource)
                                         ?? throw new InvalidOperationException("ui.manifest.json не встроен в SiaDeskServer"))
                using (var reader = new StreamReader(manifest, Encoding.UTF8))
                    manifestJson = reader.ReadToEnd();

                var descriptor = SiaManifestLoader.Load(manifestJson);
                var host = new DeskProgramHost();
                SiaUiRuntime runtime = SiaUiBootstrap.Use(descriptor, host, statePath,
                    Path.Combine(baseDir, "config.json"));
                UiMigration.Apply(runtime, wasCanonical);
                UiPreferences.Bind(runtime);
                runtime.ApplyToApplication();

                var window = new MainWindow(runtime, host);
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
