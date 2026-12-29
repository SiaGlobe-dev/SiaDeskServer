/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.VisualTree;
using SiaDeskServer.Ui;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Controls;
using SiaGlobe.UI.Kit.Icons;

namespace SiaDeskServer;

public sealed partial class MainWindow
{
    private readonly SiaPrivacyToggle _privacyToggle;
    private static bool _appliedShowSensitive;

    private static TextBlock? _addressText;
    private static TextBlock? _serviceFolderText;
    private static string _lastOwnerLogin = "—";
    private static string _lastPortText = "—";
    private static List<string> _lastLocalNetworks = new();
    private static bool _privacyFieldsWereHidden;
    private static string _clientFormLoginRaw = "";
    private static string _clientFormIpRaw = "";

    /// <summary>Показать/скрыть чувствительные значения без пересборки формы: рабочие Draft не меняются.</summary>
    private static void ApplyPrivacy()
    {
        ApplyPrivacyFieldsOnly();
        ApplyTrustedNetworksText();
        if (_self is null) return;
        _ = _self.RefreshAsync(silent: true);
        _ = RefreshDevicesAsync();
        _ = RefreshClientsAsync();
    }

    /// <summary>Только видимые поля и подписи; вызывается из ApplyPrivacy и после FillSettings.</summary>
    private static void ApplyPrivacyFieldsOnly()
    {
        bool hidden = Privacy.Hidden();
        bool wasHidden = _privacyFieldsWereHidden;
        _syncing = true;
        try
        {
            if (hidden && !wasHidden)
            {
                _clientFormLoginRaw = _clientLoginBox?.Text ?? "";
                _clientFormIpRaw = _clientIpBox?.Text ?? "";
            }
            else if (!hidden && wasHidden)
            {
                if (_clientLoginBox is not null) _clientLoginBox.Text = _clientFormLoginRaw;
                if (_clientIpBox is not null) _clientIpBox.Text = _clientFormIpRaw;
            }
            if (_portBox is not null)
            {
                _portBox.Text = hidden ? Privacy.Port(Draft.Port) : Draft.Port;
                _portBox.IsReadOnly = hidden;
            }
            if (_bindBox is not null)
            {
                _bindBox.Text = hidden ? Privacy.Ip(Draft.Bind) : Draft.Bind;
                _bindBox.IsReadOnly = hidden;
            }
            if (_loginBox is not null)
            {
                _loginBox.Text = hidden ? Privacy.Login(Draft.Login) : Draft.Login;
                _loginBox.IsReadOnly = hidden;
            }
            if (_extraTrustedIpsBox is not null)
            {
                _extraTrustedIpsBox.Text = hidden ? Privacy.Networks(Draft.ExtraTrustedIps) : Draft.ExtraTrustedIps;
                _extraTrustedIpsBox.IsReadOnly = hidden;
            }
            if (_deviceKeyBox is not null)
            {
                _deviceKeyBox.Text = hidden && Draft.DeviceKey.Length > 0 ? "•••" : Draft.DeviceKey;
                _deviceKeyBox.IsVisible = Draft.DeviceKeyVisible;
            }
            if (_clientLoginBox is not null)
            {
                if (hidden) _clientLoginBox.Text = Privacy.Login(_clientFormLoginRaw);
                _clientLoginBox.IsReadOnly = hidden;
            }
            if (_clientIpBox is not null)
            {
                if (hidden) _clientIpBox.Text = Privacy.Network(_clientFormIpRaw);
                _clientIpBox.IsReadOnly = hidden;
            }

            if (_addressText is not null)
            {
                var address = ServerPack.Address;
                _addressText.Text = hidden ? Privacy.Address(address) : address;
            }
            if (_serviceFolderText is not null)
            {
                var exe = ServerApi.ServerExePath();
                var folder = exe is null ? "" : (System.IO.Path.GetDirectoryName(exe) ?? exe);
                _serviceFolderText.Text = folder.Length == 0 ? "—" : (hidden ? Privacy.Path(folder) : folder);
            }
            if (_ownerText is not null)
                _ownerText.Text = hidden ? Privacy.Login(_lastOwnerLogin) : _lastOwnerLogin;
            if (_portText is not null)
                _portText.Text = hidden ? Privacy.Port(_lastPortText) : _lastPortText;
        }
        finally
        {
            _syncing = false;
            _privacyFieldsWereHidden = hidden;
        }
    }

    private static void ApplyTrustedNetworksText()
    {
        if (_trustedNetworksText is null) return;
        var nets = _lastLocalNetworks.Count > 0 ? _lastLocalNetworks : new List<string> { "127.0.0.0/8" };
        string shown = Privacy.Hidden() ? Privacy.NetworkList(nets) : string.Join(", ", nets);
        _trustedNetworksText.Text = TF("server.access.local_networks_fmt", shown);
    }

    /// <summary>Фактическая диагностика глазика и отображаемых значений (безопасно для локальной проверки).</summary>
    public string PrivacyStateJson()
    {
        bool shown = Privacy.IsShown(Runtime);
        bool hidden = !shown;
        string code = hidden ? "ICON-004-1" : "ICON-004-2";
        var icon = _privacyToggle.Content as SiaIcon;
        var paths = icon?.GetVisualDescendants().OfType<Path>().ToList() ?? new List<Path>();
        var bounds = paths.Select(path => path.Data?.Bounds ?? default)
            .Where(b => b.Width > 0 || b.Height > 0).ToList();
        var spec = SiaIconCatalog.Find(code);
        bool matches = spec is not null && bounds.Count == spec.Paths.Length;
        if (matches)
        {
            var expected = spec!.Paths.Select(p =>
            {
                try { return Geometry.Parse(p).Bounds; } catch { return default; }
            }).ToList();
            for (int i = 0; i < bounds.Count; i++)
            {
                if (Math.Abs(bounds[i].X - expected[i].X) > 0.01 ||
                    Math.Abs(bounds[i].Y - expected[i].Y) > 0.01 ||
                    Math.Abs(bounds[i].Width - expected[i].Width) > 0.01 ||
                    Math.Abs(bounds[i].Height - expected[i].Height) > 0.01)
                {
                    matches = false;
                    break;
                }
            }
        }

        return JsonSerializer.Serialize(new
        {
            ok = true,
            show_sensitive = shown,
            mask = hidden,
            icon_code = code,
            icon_key = hidden ? "privacy" : "eye",
            tooltip = ToolTip.GetTip(_privacyToggle)?.ToString() ?? "",
            geometry_matches = matches,
            active = _privacyToggle.IsHidden,
            button_visible = _privacyToggle.IsEffectivelyVisible,
            button_width = Math.Round(_privacyToggle.Bounds.Width, 2),
            button_height = Math.Round(_privacyToggle.Bounds.Height, 2),
            displays = new
            {
                address = _addressText?.Text ?? "",
                port = _portBox?.Text ?? "",
                bind = _bindBox?.Text ?? "",
                owner = _loginBox?.Text ?? "",
                owner_status = _ownerText?.Text ?? "",
                trusted_networks = _trustedNetworksText?.Text ?? "",
                extra_ips = _extraTrustedIpsBox?.Text ?? "",
                service_folder = _serviceFolderText?.Text ?? "",
                device_key = _deviceKeyBox?.Text ?? "",
                status_port = _portText?.Text ?? "",
            },
        });
    }
}
