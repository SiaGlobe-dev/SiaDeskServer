/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;

namespace SiaDeskServer;

/// Где лежит служба SiaDeskService и какой адрес диктовать тому, кто подключается.
/// Программа службу НЕ качает: архив приходит через универсальный SiaSetup, а здесь
/// только путь к папке «SiaDeskService» рядом с программой и адрес для подключения.
internal static class ServerPack
{
    public const string Id = "SiaDeskService";

    /// Папка службы рядом с программой (так же называется и сам файл службы).
    public static string Folder => Path.Combine(AppInfo.BaseDir, "SiaDeskService");

    public static string Exe => Path.Combine(Folder, "SiaDeskService.exe");

    /// Служба уже лежит на диске.
    public static bool Ready => File.Exists(Exe);

    /// Адрес, который человек диктует тому, кто будет подключаться: «192.168.1.5:48803».
    public static string Address => LocalIp() + ":" + AppInfo.ServerPort;

    /// Свой адрес в локальной сети: спрашиваем у системы дорогу наружу,
    /// пакет никуда не уходит — нужен только исходящий интерфейс.
    public static string LocalIp()
    {
        try
        {
            using var socket = new System.Net.Sockets.Socket(
                System.Net.Sockets.AddressFamily.InterNetwork,
                System.Net.Sockets.SocketType.Dgram,
                System.Net.Sockets.ProtocolType.Udp);

            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is System.Net.IPEndPoint end)
                return end.Address.ToString();
        }
        catch { }

        try
        {
            foreach (var address in System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName()))
                if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    return address.ToString();
        }
        catch { }

        return "127.0.0.1";
    }
}
