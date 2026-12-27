/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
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
    // ===================== раздел «Буфер обмена» =====================

    private static TextBox? _clipLog;
    private static TextBlock? _clipStatus;

    private Control BuildClip()
    {
        var root = new StackPanel { Spacing = 16 };

        root.Children.Add(Heading(T("server.clip.heading")));
        root.Children.Add(new TextBlock
        {
            Text = T("server.clip.note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        }.Muted());
        var instanceId = new TextBlock
        {
            Text = TF("instance.server_id_fmt", AppInfo.InstanceId),
            FontSize = S(12),
            TextWrapping = TextWrapping.Wrap
        }.Muted();
        instanceId.Themed(TextBlock.FontFamilyProperty, "FlMonoFont");
        root.Children.Add(instanceId);

        var state = Card(T("server.clip.state_card"));
        var stateContent = (StackPanel)state.Child!;

        _clipStatus = new TextBlock
        {
            Text = _clipLastLine.Length > 0 ? _clipLastLine : T("server.clip.waiting"),
            FontSize = S(15),
            TextWrapping = TextWrapping.Wrap
        }.Body();

        stateContent.Children.Add(_clipStatus);

        var buttons = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var poll = Action(T("server.clip.btn.poll"), async () =>
        {
            await ClipAgent.PollAsync();
            AddClipLine(T("server.clip.line.checked"));
        });
        poll.Margin = new Thickness(0, 0, 10, 6);
        buttons.Children.Add(poll);

        var send = Action(T("server.clip.btn.send"), async () =>
        {
            var result = await ClipAgent.SendMyClipboardAsync();
            AddClipLine(TF("server.clip.line.sent_fmt", result));
        }, secondary: true);
        send.Margin = new Thickness(0, 0, 10, 6);
        buttons.Children.Add(send);

        var folder = Action(T("server.clip.btn.open_folder"), () =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(ClipAgent.Root);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", ClipAgent.Root) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AddClipLine(TF("server.clip.line.folder_error_fmt", ex.Message));
            }
        }, secondary: true);
        folder.Margin = new Thickness(0, 0, 10, 6);
        buttons.Children.Add(folder);

        stateContent.Children.Add(buttons);
        root.Children.Add(state);

        var log = Card(T("server.clip.log_card"));
        var logContent = (StackPanel)log.Child!;

        _clipLog = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontSize = S(12),
            Height = 260,
            Text = string.Join(Environment.NewLine, _clipLines)
        };
        _clipLog.Themed(TextBox.FontFamilyProperty, "FlMonoFont");

        logContent.Children.Add(_clipLog);
        root.Children.Add(log);

        return new ScrollViewer { Content = root, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Строка в журнал буфера: новые сверху, чтобы свежее было на виду.</summary>
    private static void AddClipLine(string line)
    {
        var text = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + " · " + line;

        _clipLines.Insert(0, text);
        if (_clipLines.Count > 300) _clipLines.RemoveAt(_clipLines.Count - 1);
        _clipLastLine = line;

        if (_clipLog is not null) _clipLog.Text = string.Join(Environment.NewLine, _clipLines);
        if (_clipStatus is not null) _clipStatus.Text = line;
    }
}
