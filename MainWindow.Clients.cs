/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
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
    // ===================== дополнительные клиенты доступа =====================

    private static StackPanel? _clientsList;
    private static TextBlock? _clientsStatus;
    private static TextBox? _clientLoginBox;
    private static TextBox? _clientPassBox;
    private static TextBox? _clientIpBox;
    private static TextBlock? _clientFormTitle;
    private static Button? _clientSaveButton;
    private static Button? _clientCancelButton;
    private static string _clientEditingLogin = "";

    private sealed record ClientRowData(string Login, bool Enabled, string AllowedIp, bool PasswordSet);

    private static ColumnDefinitions ClientColumns() => new("1.1*,1.2*,1.1*,Auto");

    /// Карточка «Дополнительные клиенты (логин и пароль)» под владельцем сервера.
    private static Control BuildClientsCard()
    {
        _clientEditingLogin = "";
        var card = Card(T("server.access.clients.card"));
        var content = (StackPanel)card.Child!;
        content.Spacing = 8;

        content.Children.Add(new TextBlock
        {
            Text = T("server.access.clients.note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        }.Muted());

        content.Children.Add(ClientTableHeader());
        _clientsList = new StackPanel { Spacing = 0 };
        content.Children.Add(_clientsList);

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _clientsStatus = new TextBlock
        {
            FontSize = S(13),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        }.Muted();
        footer.Children.Add(_clientsStatus);
        var refresh = SmallAction(T("server.access.clients.btn.refresh"),
            async () => await RefreshClientsAsync(), secondary: true);
        refresh.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(refresh, 1);
        footer.Children.Add(refresh);
        content.Children.Add(footer);

        var line = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
        line.Themed(Border.BackgroundProperty, "FlLineBrush");
        content.Children.Add(line);

        _clientFormTitle = new TextBlock
        {
            Text = T("server.access.clients.form_add"),
            FontSize = S(15),
            FontWeight = FontWeight.SemiBold
        }.Body();
        content.Children.Add(_clientFormTitle);

        _clientLoginBox = new TextBox
        {
            FontSize = S(15),
            Width = 210,
            PlaceholderText = T("server.access.clients.login_placeholder")
        };
        _clientPassBox = new TextBox
        {
            PasswordChar = '•',
            FontSize = S(15),
            Width = 210,
            PlaceholderText = T("server.access.clients.password_placeholder")
        };
        _clientIpBox = new TextBox
        {
            FontSize = S(15),
            Width = 180,
            PlaceholderText = T("server.access.clients.ip_placeholder")
        };

        var form = new WrapPanel { Orientation = Orientation.Horizontal };
        var loginField = Field(T("server.access.login"), _clientLoginBox);
        loginField.Margin = new Thickness(0, 0, 12, 6);
        var passField = Field(T("server.access.password"), _clientPassBox);
        passField.Margin = new Thickness(0, 0, 12, 6);
        var ipField = Field(T("server.access.clients.allowed_ip"), _clientIpBox);
        ipField.Margin = new Thickness(0, 0, 12, 6);
        form.Children.Add(loginField);
        form.Children.Add(passField);
        form.Children.Add(ipField);

        var formButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _clientSaveButton = SmallAction(T("server.access.clients.btn.add"),
            async () => await SaveClientAsync());
        _clientCancelButton = SmallAction(T("server.access.clients.btn.cancel"),
            () => { ResetClientForm(); return Task.CompletedTask; }, secondary: true);
        _clientCancelButton.IsVisible = false;
        formButtons.Children.Add(_clientSaveButton);
        formButtons.Children.Add(_clientCancelButton);
        form.Children.Add(formButtons);
        content.Children.Add(form);

        content.Children.Add(new TextBlock
        {
            Text = T("server.access.clients.form_note"),
            FontSize = S(13),
            TextWrapping = TextWrapping.Wrap
        }.Muted());

        _ = RefreshClientsAsync();
        return card;
    }

    private static Control ClientTableHeader()
    {
        var grid = new Grid
        {
            ColumnDefinitions = ClientColumns(),
            Margin = new Thickness(12, 0)
        };
        AddClientCell(grid, 0, T("server.access.clients.col_login"), true);
        AddClientCell(grid, 1, T("server.access.clients.col_password"), true);
        AddClientCell(grid, 2, T("server.access.clients.col_ip"), true);
        AddClientCell(grid, 3, T("server.access.clients.col_actions"), true);
        var border = new Border
        {
            Child = grid,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 2, 0, 5)
        };
        border.Themed(Border.BorderBrushProperty, "FlLineBrush");
        return border;
    }

    private static void AddClientCell(Grid grid, int column, string text, bool header = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = S(header ? 13 : 15),
            FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 8, 0)
        };
        if (header) block.Themed(TextBlock.ForegroundProperty, "FlMutedBrush");
        else block.Themed(TextBlock.ForegroundProperty, "FlTextBrush");
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }

    /// Загрузить таблицу дополнительных клиентов без паролей: только логин,
    /// «задан» и статус, разрешённый IP. Служба отдаёт эти данные только локально.
    private static async Task RefreshClientsAsync()
    {
        var list = _clientsList;
        var status = _clientsStatus;
        var data = await ServerApi.ClientsAsync();

        if (list is null || !ReferenceEquals(list, _clientsList)) return;
        list.Children.Clear();

        if (data is null)
        {
            if (status is not null) status.Text = T("server.access.clients.offline");
            return;
        }

        var rows = new List<ClientRowData>();
        if (data["clients"] is JsonArray clients)
        {
            foreach (var node in clients)
            {
                if (node is not JsonObject client) continue;
                var login = client["login"]?.ToString() ?? "";
                if (login.Length == 0) continue;
                rows.Add(new ClientRowData(
                    login,
                    client["enabled"]?.GetValue<bool>() ?? false,
                    client["allowed_ip"]?.ToString() ?? "",
                    client["password_set"]?.GetValue<bool>() ?? false));
            }
        }

        if (status is not null) status.Text = TF("server.access.clients.count_fmt", rows.Count);

        if (rows.Count == 0)
        {
            list.Children.Add(new TextBlock
            {
                Text = T("server.access.clients.empty"),
                FontSize = S(14),
                Margin = new Thickness(12, 8, 12, 8),
                TextWrapping = TextWrapping.Wrap
            }.Muted());
            return;
        }

        foreach (var row in rows) list.Children.Add(ClientRow(row));
    }

    private static Control ClientRow(ClientRowData data)
    {
        var grid = new Grid { ColumnDefinitions = ClientColumns(), Margin = new Thickness(12, 0) };

        bool hidden = Privacy.Hidden();
        var login = new TextBlock
        {
            Text = hidden ? Privacy.Login(data.Login) : data.Login,
            FontSize = S(15),
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 8, 0)
        }.Body();
        Grid.SetColumn(login, 0);
        grid.Children.Add(login);

        var passwordStatus = new TextBlock
        {
            Text = (data.PasswordSet ? "••••" : "—") + " · " +
                   T(data.Enabled ? "server.access.clients.status_on" : "server.access.clients.status_off"),
            FontSize = S(14),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 8, 0)
        };
        passwordStatus.Themed(TextBlock.ForegroundProperty,
            data.Enabled ? "FlTextBrush" : "FlMutedBrush");
        Grid.SetColumn(passwordStatus, 1);
        grid.Children.Add(passwordStatus);

        var ip = new TextBlock
        {
            Text = data.AllowedIp.Length > 0
                ? (hidden ? Privacy.Network(data.AllowedIp) : data.AllowedIp)
                : T("server.access.clients.any_ip"),
            FontSize = S(14),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 8, 0)
        };
        ip.Themed(TextBlock.ForegroundProperty,
            data.AllowedIp.Length > 0 ? "FlTextBrush" : "FlMutedBrush");
        Grid.SetColumn(ip, 2);
        grid.Children.Add(ip);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var edit = SmallAction(T("server.access.clients.btn.edit"),
            () => { BeginEditClient(data.Login, data.AllowedIp); return Task.CompletedTask; }, secondary: true);
        var delete = SmallAction(T("server.access.clients.btn.delete"),
            async () => await DeleteClientAsync(data.Login), secondary: true);
        delete.Themed(TemplatedControl.ForegroundProperty, "FlAlarmBrush");
        actions.Children.Add(edit);
        actions.Children.Add(delete);
        Grid.SetColumn(actions, 3);
        grid.Children.Add(actions);

        var row = new Border
        {
            Child = grid,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 6, 0, 6)
        };
        row.Themed(Border.BorderBrushProperty, "FlLineBrush");
        return row;
    }

    private static Button SmallAction(string text, Func<Task> click, bool secondary = false)
    {
        var button = Action(text, click, secondary);
        button.FontSize = S(14);
        button.Padding = new Thickness(12, 5, 12, 5);
        return button;
    }

    private static void BeginEditClient(string login, string allowedIp)
    {
        if (Privacy.Hidden())
        {
            Notify("", T("server.privacy.clients_locked"));
            return;
        }
        _clientEditingLogin = login;
        if (_clientLoginBox is not null) _clientLoginBox.Text = login;
        if (_clientPassBox is not null)
        {
            _clientPassBox.Text = "";
            _clientPassBox.PlaceholderText = T("server.access.clients.password_keep");
        }
        if (_clientIpBox is not null) _clientIpBox.Text = allowedIp;
        if (_clientFormTitle is not null)
            _clientFormTitle.Text = TF("server.access.clients.form_edit_fmt", login);
        if (_clientSaveButton is not null) _clientSaveButton.Content = T("server.access.clients.btn.save");
        if (_clientCancelButton is not null) _clientCancelButton.IsVisible = true;
    }

    private static void ResetClientForm()
    {
        _clientEditingLogin = "";
        _clientFormLoginRaw = "";
        _clientFormIpRaw = "";
        if (_clientLoginBox is not null) _clientLoginBox.Text = "";
        if (_clientPassBox is not null)
        {
            _clientPassBox.Text = "";
            _clientPassBox.PlaceholderText = T("server.access.clients.password_placeholder");
        }
        if (_clientIpBox is not null) _clientIpBox.Text = "";
        if (_clientFormTitle is not null) _clientFormTitle.Text = T("server.access.clients.form_add");
        if (_clientSaveButton is not null) _clientSaveButton.Content = T("server.access.clients.btn.add");
        if (_clientCancelButton is not null) _clientCancelButton.IsVisible = false;
    }

    private static async Task SaveClientAsync()
    {
        if (Privacy.Hidden())
        {
            await Message(T("server.access.clients.msg.not_saved"), T("server.privacy.clients_locked"));
            return;
        }
        var login = _clientLoginBox?.Text?.Trim() ?? "";
        var password = _clientPassBox?.Text ?? "";
        var ip = _clientIpBox?.Text?.Trim() ?? "";
        var original = _clientEditingLogin;

        if (login.Length == 0)
        {
            await Message(T("server.access.clients.msg.not_saved"),
                T("server.access.clients.msg.login_required"), error: true);
            return;
        }
        if (original.Length == 0 && password.Length == 0)
        {
            await Message(T("server.access.clients.msg.not_saved"),
                T("server.access.clients.msg.password_required"), error: true);
            return;
        }
        if (ip.Length > 0 && !IPAddress.TryParse(ip, out _))
        {
            await Message(T("server.access.clients.msg.not_saved"),
                T("server.access.clients.msg.invalid_ip"), error: true);
            return;
        }

        var error = await ServerApi.SaveClientAsync(original, login, password, ip);
        if (error is not null)
        {
            await Message(T("server.access.clients.msg.not_saved"), error, error: true);
            return;
        }

        ResetClientForm();
        await RefreshClientsAsync();
        await Message(T("server.access.clients.msg.saved_title"),
            original.Length == 0
                ? TF("server.access.clients.msg.added_fmt", login)
                : TF("server.access.clients.msg.updated_fmt", login));
    }

    private static async Task DeleteClientAsync(string login)
    {
        var error = await ServerApi.DeleteClientAsync(login);
        if (error is not null)
        {
            await Message(T("server.access.clients.msg.not_deleted"), error, error: true);
            return;
        }

        if (_clientEditingLogin == login) ResetClientForm();
        await RefreshClientsAsync();
        await Message(T("server.access.clients.msg.deleted_title"),
            TF("server.access.clients.msg.deleted_fmt", login));
    }
}
