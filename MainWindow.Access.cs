/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using SiaGlobe.UI.Kit.Theming;
using SiaDeskServer.Ui;

namespace SiaDeskServer;

public sealed partial class MainWindow
{
    // ===================== раздел «Доступ» =====================

    private static TextBox? _loginBox;
    private static TextBox? _passBox;
    private static TextBox? _pass2Box;
    private static TextBox? _deviceNameBox;
    private static TextBox? _deviceKeyBox;
    private static StackPanel? _devicesList;
    private static TextBlock? _devicesStatus;
    private static ToggleSwitch? _trustLanSwitch;
    private static TextBlock? _trustedNetworksText;
    private static TextBox? _extraTrustedIpsBox;

    private Control BuildAccess()
    {
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(Heading(T("server.nav.access")));

        var lanCard = Card(T("server.access.lan_card"));
        var lanContent = (StackPanel)lanCard.Child!;
        lanContent.Children.Add(new TextBlock
        {
            Text = T("server.access.lan_note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        }.Muted());
        _trustLanSwitch = new ToggleSwitch
        {
            Content = T("server.access.lan_toggle"),
            OnContent = T("toggle.on"),
            OffContent = T("toggle.off"),
            FontSize = S(18),
            IsChecked = Draft.TrustLan,
            Margin = new Thickness(0, 6, 0, 0)
        };
        _trustLanSwitch.Classes.Add("sia");
        _trustLanSwitch.IsCheckedChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            var on = _trustLanSwitch?.IsChecked == true;
            Draft.TrustLan = on;
            _ = SaveTrustLanAsync(on);
        };
        lanContent.Children.Add(_trustLanSwitch);
        _trustedNetworksText = new TextBlock
        {
            FontSize = S(16),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        }.Body();
        lanContent.Children.Add(_trustedNetworksText);
        lanContent.Children.Add(new TextBlock
        {
            Text = T("server.access.extra_ips_label"),
            FontSize = S(18),
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 10, 0, 0)
        }.Body());
        _extraTrustedIpsBox = new TextBox
        {
            Text = Draft.ExtraTrustedIps,
            FontSize = S(18),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 68,
            PlaceholderText = T("server.access.extra_ips_placeholder")
        };
        _extraTrustedIpsBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.ExtraTrustedIps = _extraTrustedIpsBox?.Text ?? "";
        };
        lanContent.Children.Add(_extraTrustedIpsBox);
        lanContent.Children.Add(new TextBlock
        {
            Text = T("server.access.extra_ips_note"),
            FontSize = S(16),
            TextWrapping = TextWrapping.Wrap
        }.Muted());
        var saveIps = Action(T("server.access.btn.save_ips"), async () => await SaveExtraTrustedIpsAsync(), secondary: true);
        saveIps.HorizontalAlignment = HorizontalAlignment.Left;
        lanContent.Children.Add(saveIps);
        panel.Children.Add(lanCard);

        var card = Card(T("server.access.owner_card"));
        var content = (StackPanel)card.Child!;

        _loginBox = new TextBox { Text = Draft.Login, FontSize = S(15), Width = 340 };
        _loginBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.Login = _loginBox?.Text ?? "";
        };
        content.Children.Add(FieldRow(T("server.access.login"), _loginBox));

        _passBox = new TextBox
        {
            PasswordChar = '•',
            FontSize = S(15),
            Width = 340,
            Text = Draft.Password,
            PlaceholderText = T("server.access.password_placeholder")
        };
        _passBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.Password = _passBox?.Text ?? "";
        };
        content.Children.Add(FieldRow(T("server.access.password"), _passBox));

        _pass2Box = new TextBox
        {
            PasswordChar = '•',
            FontSize = S(15),
            Width = 340,
            Text = Draft.Password2,
            PlaceholderText = T("server.access.password_repeat_placeholder")
        };
        _pass2Box.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.Password2 = _pass2Box?.Text ?? "";
        };
        content.Children.Add(FieldRow(T("server.access.password_repeat"), _pass2Box));

        content.Children.Add(new TextBlock
        {
            Text = T("server.access.password_note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        }.Muted());

        panel.Children.Add(card);

        // Дополнительные клиенты доступа — сразу под карточкой владельца.
        panel.Children.Add(BuildClientsCard());

        var devicesCard = Card(T("server.access.devices_card"));
        var devicesContent = (StackPanel)devicesCard.Child!;

        devicesContent.Children.Add(new TextBlock
        {
            Text = T("server.access.devices_note"),
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        }.Muted());

        _deviceNameBox = new TextBox
        {
            FontSize = S(15),
            Width = 340,
            Text = Draft.DeviceName,
            PlaceholderText = T("server.access.device_name_placeholder")
        };
        _deviceNameBox.TextChanged += (_, _) =>
        {
            if (_syncing || _building) return;
            Draft.DeviceName = _deviceNameBox?.Text ?? "";
        };
        devicesContent.Children.Add(FieldRow(T("server.access.device_name"), _deviceNameBox));

        _devicesStatus = new TextBlock
        {
            FontSize = S(14),
            TextWrapping = TextWrapping.Wrap
        }.Muted();
        devicesContent.Children.Add(_devicesStatus);

        _deviceKeyBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = S(13),
            MinHeight = 64,
            Text = Draft.DeviceKey,
            IsVisible = Draft.DeviceKeyVisible
        };
        _deviceKeyBox.Themed(TextBox.FontFamilyProperty, "FlMonoFont");
        devicesContent.Children.Add(_deviceKeyBox);

        var deviceButtons = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 4)
        };
        var create = Action(T("server.access.btn.create_key"), async () => await CreateDeviceAsync());
        create.Margin = new Thickness(0, 0, 10, 6);
        deviceButtons.Children.Add(create);
        var refresh = Action(T("server.access.btn.refresh"), async () => await RefreshDevicesAsync(), secondary: true);
        refresh.Margin = new Thickness(0, 0, 10, 6);
        deviceButtons.Children.Add(refresh);
        devicesContent.Children.Add(deviceButtons);

        _devicesList = new StackPanel { Spacing = 8 };
        devicesContent.Children.Add(_devicesList);

        panel.Children.Add(devicesCard);

        return Section(
            new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Action(T("server.access.btn.save_password"), async () => await SavePasswordAsync()),
            Action(T("server.access.btn.reset"), async () => await ResetAsync(), secondary: true));
    }

    /// <summary>Включить/выключить доверие к локальной сети (в локалке ключ не спрашиваем).</summary>
    private static async Task SaveTrustLanAsync(bool on)
    {
        var error = await ServerApi.SaveConfigAsync(new JsonObject { ["trust_local_network"] = on });
        if (error is not null) Program.Log("локальная сеть: " + error);
        else Program.Log("локальная сеть доверенная: " + (on ? "включена" : "выключена"));
        await RefreshDevicesAsync();
    }

    /// <summary>Сохранить дополнительные доверенные IP/CIDR в службе.</summary>
    private async Task SaveExtraTrustedIpsAsync()
    {
        var error = await ServerApi.SaveConfigAsync(new JsonObject { ["extra_trusted_ips"] = Draft.ExtraTrustedIps });
        if (error is not null)
        {
            Program.Log("дополнительные доверенные IP: " + error);
            await Message(T("server.access.lan_card"), error, error: true);
            return;
        }
        Program.Log("дополнительные доверенные IP сохранены: " + Draft.ExtraTrustedIps);
        await RefreshAsync(silent: false);
        await RefreshDevicesAsync();
    }

    /// <summary>Убрать с экрана исходный ключ, который уже отозван или больше не действует.</summary>
    private static void ClearDisplayedDeviceKey()
    {
        Draft.DeviceKey = "";
        Draft.DeviceKeyVisible = false;
        if (_deviceKeyBox is not null)
        {
            _deviceKeyBox.Text = "";
            _deviceKeyBox.IsVisible = false;
        }
    }

    /// <summary>Показать список доверенных устройств и их состояние.</summary>
    private static async Task RefreshDevicesAsync()
    {
        if (_devicesList is null) return;

        var data = await ServerApi.DevicesAsync();
        _devicesList.Children.Clear();

        if (data is null)
        {
            if (_devicesStatus is not null) _devicesStatus.Text = T("server.access.devices_offline");
            return;
        }

        var required = data["required"]?.GetValue<bool>() ?? false;
        if (_devicesStatus is not null)
            _devicesStatus.Text = required
                ? T("server.access.devices_required")
                : T("server.access.devices_none_hint");
        if (_trustedNetworksText is not null)
        {
            var nets = new List<string>();
            if (data["local_networks"] is JsonArray localNets)
                foreach (var node in localNets)
                    if (node is not null && node.ToString().Length > 0) nets.Add(node.ToString());
            _trustedNetworksText.Text = TF("server.access.local_networks_fmt", nets.Count > 0 ? string.Join(", ", nets) : "127.0.0.0/8");
        }

        // Сервис хранит отозванные ключи в журнале (revoked=true) и отдаёт полный
        // список для аудита. В рабочем списке «Доступ» показываем только действующие:
        // отозванный ключ больше нельзя использовать, поэтому он не должен занимать
        // строку рядом с активными. Хранилище и API не меняем.
        var devices = data["devices"] as JsonArray;
        var activeDevices = new List<JsonObject>();
        if (devices is not null)
        {
            foreach (var node in devices)
            {
                if (node is not JsonObject device) continue;
                var revoked = device["revoked"]?.GetValue<bool>() ?? false;
                if (!revoked) activeDevices.Add(device);
            }
        }

        if (activeDevices.Count == 0)
        {
            // Активных ключей нет — показанный ранее сырой ключ уже бесполезен.
            ClearDisplayedDeviceKey();
            _devicesList.Children.Add(new TextBlock
            {
                Text = T("server.access.devices_empty"),
                FontSize = S(14)
            }.Muted());
            return;
        }

        foreach (var device in activeDevices)
        {
            var id = device["id"]?.ToString() ?? "";
            var name = device["name"]?.ToString() ?? T("server.access.device_unnamed");
            var created = device["created_at"]?.ToString() ?? "";
            var used = device["last_used"]?.ToString() ?? "";

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var text = new TextBlock
            {
                Text = name + T("server.access.device_active_suffix") +
                       "\n" + T("server.access.device_created") + created +
                       (used.Length > 0 ? T("server.access.device_used") + used : "") +
                       "\n" + T("server.access.device_id") + id,
                FontSize = S(14),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            text.Themed(TextBlock.ForegroundProperty, "FlTextBrush");
            Grid.SetColumn(text, 0);
            row.Children.Add(text);

            var revoke = Action(T("server.access.btn.revoke"), async () =>
            {
                var error = await ServerApi.RevokeDeviceAsync(id);
                if (error is not null)
                {
                    await Message(T("server.access.msg.revoke_error_title"), error, error: true);
                    return;
                }
                ClearDisplayedDeviceKey();
                await RefreshDevicesAsync();
            }, secondary: true);
            revoke.Margin = new Thickness(10, 0, 0, 0);
            revoke.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(revoke, 1);
            row.Children.Add(revoke);

            var border = new Border { Padding = new Thickness(12, 10), Child = row };
            border.Themed(Border.BackgroundProperty, "FlPanelAltBrush");
            border.Themed(Border.BorderBrushProperty, "FlLineBrush");
            border.BorderThickness = new Thickness(SiaThemeRuntime.Current.CardBorderThickness);
            border.Themed(Border.CornerRadiusProperty, "FlButtonRadius");
            _devicesList.Children.Add(border);
        }
    }

    private static async Task CreateDeviceAsync()
    {
        var name = Draft.DeviceName.Trim();
        if (name.Length == 0)
        {
            await Message(T("server.access.msg.key_not_created"), T("server.access.msg.enter_device_name"), error: true);
            return;
        }

        var (error, key, deviceName) = await ServerApi.CreateDeviceAsync(name);
        if (error is not null || string.IsNullOrWhiteSpace(key))
        {
            await Message(T("server.access.msg.key_not_created"),
                error ?? T("server.access.msg.no_key_returned"), error: true);
            return;
        }

        Draft.DeviceKey = key!;
        Draft.DeviceKeyVisible = true;
        if (_deviceKeyBox is not null)
        {
            _deviceKeyBox.Text = key;
            _deviceKeyBox.IsVisible = true;
        }
        Draft.DeviceName = "";
        if (_deviceNameBox is not null) _deviceNameBox.Text = "";
        await Message(T("server.access.msg.key_created"),
            TF("server.access.msg.key_created_text_fmt", deviceName ?? name));
        await RefreshDevicesAsync();
    }

    private async Task SavePasswordAsync()
    {
        var login = Draft.Login.Trim();
        var pass = Draft.Password;
        var pass2 = Draft.Password2;

        if (login.Length == 0 || pass.Length == 0)
        {
            await Message(T("server.access.msg.password_not_saved"), T("server.access.msg.fill_login_password"), error: true);
            return;
        }

        if (pass != pass2)
        {
            await Message(T("server.access.msg.password_not_saved"), T("server.access.msg.passwords_mismatch"), error: true);
            return;
        }

        var error = await ServerApi.RegisterAsync(login, pass, pass2, change: true);
        if (error is not null)
        {
            await Message(T("server.access.msg.password_not_saved"), error, error: true);
            return;
        }

        Draft.Password = "";
        Draft.Password2 = "";
        if (_passBox is not null) _passBox.Text = "";
        if (_pass2Box is not null) _pass2Box.Text = "";
        await Message(T("server.msg.done_title"), T("server.access.msg.password_saved"));
        await RefreshAsync(silent: false);
    }

    private async Task ResetAsync()
    {
        var error = await ServerApi.ResetAsync();
        if (error is not null)
        {
            await Message(T("server.access.msg.reset_error_title"), error, error: true);
            return;
        }

        await Message(T("server.access.msg.reset_done_title"), T("server.access.msg.reset_done_text"));
        await RefreshAsync(silent: false);
    }
}
