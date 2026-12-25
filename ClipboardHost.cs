/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SiaDeskServer;

/// Буфер обмена на стороне Хозяина: «обещание файла» вместо самих файлов.
///
/// Кладём в буфер маркер и пустой список файлов (CF_HDROP). Проводник зажигает
/// «Вставить», а данные просит только в момент вставки (WM_RENDERFORMAT).
/// В этот момент смотрим на мышь: настоящая вставка идёт сразу после ЛЕВОГО клика,
/// а открытие меню — после правого. Только тогда отдаём файлы.
internal static class ClipboardHost
{
    private const int WM_RENDERFORMAT = 0x0305;
    private const int WM_RENDERALLFORMATS = 0x0306;
    private const int WM_APP_ACTION = 0x8001;
    private const int WM_CLIPBOARDUPDATE = 0x031D;

    private const uint CF_HDROP = 15;
    private const uint CF_UNICODETEXT = 13;
    private const uint CF_DIB = 8;

    private const int ActionOffer = 1;
    private const int ActionClear = 2;
    private const int ActionProvide = 3;
    private const int ActionPutText = 4;
    private const int ActionPutFile = 5;
    private const int ActionPutContent = 6;

    /// Сколько ждать после «предложения», прежде чем считать запрос вставкой.
    private const int GuardMs = 400;

    /// Свежий левый клик — признак того, что человек нажал «Вставить».
    private const int LeftClickWindowMs = 600;

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public IntPtr lpszMenuName;
        public IntPtr lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DROPFILES
    {
        public uint pFiles;
        public int ptX;
        public int ptY;
        public int fNC;
        public int fWide;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string? windowName,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG msg, IntPtr hwnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private const uint GMEM_MOVEABLE = 0x0002;

    private static Thread? _thread;
    private static IntPtr _hwnd = IntPtr.Zero;
    private static uint _markerFormat;

    // Последний текст, который мы сами положили в буфер (для тихого журнала).
    private static string _lastPutText = "";

    // Счётчик «отбитых» чужих запросов и время последней записи о них.
    private static long _skipLogAt;
    private static int _skipCount;
    private static uint _pngFormat;
    private static WndProcDelegate? _wndProc;

    private static readonly object Gate = new();
    private static List<string> _files = new();
    private static string _text = "";
    private static byte[]? _png;
    private static long _offerAt;
    private static string _packetId = "";
    private static string _pendingText = "";
    private static string _pendingContentText = "";
    private static byte[]? _pendingContentPng;
    private static int _pendingAction;

    public static bool Ready => _hwnd != IntPtr.Zero;

    /// О ком сообщать в журнал (ставит ClipAgent).
    public static Action<string>? Log { get; set; }

    /// Что предложено сейчас: файлы, текст, картинка.
    public static IReadOnlyList<string> Files { get { lock (Gate) return _files.ToArray(); } }
    public static string PacketId { get { lock (Gate) return _packetId; } }

    /// Человек действительно вставил — сообщаем наружу (пакет и папка, куда вставили).
    public static event Action<string, IntPtr>? Pasted;

    /// Буфер Windows поменяли (WM_CLIPBOARDUPDATE). ClipAgent по нему шлёт клиенту.
    public static event Action? ClipboardChanged;

    /// Файл-паспорт, который кладём в буфер вместо гигабайтов.
    public static Func<string, string>? Placeholder { get; set; }

    public static void Start()
    {
        if (_thread is not null) return;

        _thread = new Thread(Run) { IsBackground = true, Name = "clipboard" };
        // Буфер Windows есть только на Windows — проверка и для анализатора, и на будущее.
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private static void Run()
    {
        try
        {
            _markerFormat = RegisterClipboardFormatW("SiaDeskFileMarker");
            _pngFormat = RegisterClipboardFormatW("PNG");
            _wndProc = WndProc;

            var instance = GetModuleHandleW(null);
            var className = "SiaDeskGuiClipWnd";

            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = instance,
                lpszClassName = Marshal.StringToHGlobalUni(className)
            };

            if (RegisterClassExW(ref wc) == 0)
            {
                var err = Marshal.GetLastWin32Error();
                if (err != 1410)
                {
                    Log?.Invoke("буфер: класс окна не зарегистрирован, код " + err);
                    return;
                }
            }

            _hwnd = CreateWindowExW(0, className, "SiaDeskServer", 0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                Log?.Invoke("буфер: окно не создано, код " + Marshal.GetLastWin32Error());
                return;
            }

            AddClipboardFormatListener(_hwnd);

            MouseWatch.Start();

            // Если команда пришла раньше окна — выполняем её сейчас.
            if (_pendingAction != 0)
            {
                var action = _pendingAction;
                _pendingAction = 0;
                Log?.Invoke("буфер: выполняю отложенную команду " + action);
                Do(action);
            }
            Log?.Invoke("буфер: готов принимать файлы");

            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke("буфер: " + ex.Message);
        }
    }

    private static void Post(int action)
    {
        // Окно буфера создаётся в отдельном потоке и в первые мгновения его может
        // ещё не быть. Тогда команду не теряем, а откладываем до готовности —
        // иначе первый пакет после запуска молча пропадает.
        if (_hwnd == IntPtr.Zero)
        {
            _pendingAction = action;
            Log?.Invoke("буфер: окно ещё не готово — команда отложена");
            return;
        }

        PostMessageW(_hwnd, WM_APP_ACTION, new IntPtr(action), IntPtr.Zero);
    }

    /// Предложить файлы/текст/картинку: кладём «обещание», ждём вставку.
    public static void Offer(string packetId, IReadOnlyList<string> files, string text, byte[]? png)
    {
        lock (Gate)
        {
            _packetId = packetId;
            _files = new List<string>(files);
            _text = text ?? "";
            _png = png;
        }

        Post(ActionOffer);
    }

    /// Положить в буфер текст (например, JSON пакета) — сразу, без «обещаний».
    /// Сама запись идёт в потоке окна-владельца: буфер привязан к нему.
    public static void PutText(string text)
    {
        lock (Gate) _pendingText = text;
        Post(ActionPutText);
    }

    /// Этап 1: положить в буфер Windows НАСТОЯЩИЙ готовый JSON-файл (CF_HDROP).
    /// Никакого отложенного рендера и хуков мыши: Проводник сам вставит этот файл
    /// по Ctrl+V или через «Вставить», а открытие контекстного меню ничего не делает.
    public static void PutFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        lock (Gate)
        {
            _packetId = "";
            _files = new List<string> { path };
            _text = "";
            _png = null;
        }
        Post(ActionPutFile);
    }

    /// Этап 2: восстановить РЕАЛЬНЫЕ текст и/или картинку в системном буфере.
    /// Маркер SiaDesk не даёт отправить их обратно как новый паспорт. Для картинки
    /// кладём PNG и CF_DIB: так её вставляют и Paint, и графические редакторы.
    public static void PutContent(string text, byte[]? png)
    {
        lock (Gate)
        {
            _pendingContentText = text ?? "";
            _pendingContentPng = png is { Length: > 0 } ? (byte[])png.Clone() : null;
        }
        Post(ActionPutContent);
    }

    private static void DoPutText()
    {
        string text;
        lock (Gate) text = _pendingText;

        if (!OpenClipboard(_hwnd))
        {
            Log?.Invoke("буфер: занят, текст не положен");
            return;
        }

        try
        {
            EmptyClipboard();
            SetMarker();
            SetText(text);

            // Пишем только когда текст реально новый: иначе одна и та же строка
            // шумит в журнале каждые две секунды.
            if (!string.Equals(text, _lastPutText, StringComparison.Ordinal))
            {
                _lastPutText = text;
                Log?.Invoke("буфер: текст положен в буфер (" + text.Length + " знаков)");
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// Отдать данные немедленно (кнопка «вставить сейчас» или проверка).
    public static void ProvideNow() => Post(ActionProvide);

    public static void ClearBuffer() => Post(ActionClear);

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_APP_ACTION:
                Do((int)wParam);
                return IntPtr.Zero;

            case WM_RENDERFORMAT:
                if ((uint)wParam == CF_HDROP || (uint)wParam == CF_UNICODETEXT || (uint)wParam == _pngFormat)
                    OnRequested((uint)wParam);
                return IntPtr.Zero;

            case WM_RENDERALLFORMATS:
                ProvideFiles();
                return IntPtr.Zero;

            case WM_CLIPBOARDUPDATE:
                ClipboardChanged?.Invoke();
                return IntPtr.Zero;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void Do(int action)
    {
        switch (action)
        {
            case ActionOffer: DoOffer(); break;
            case ActionClear: DoClear(); break;
            case ActionProvide: DoProvide(); break;
            case ActionPutText: DoPutText(); break;
            case ActionPutFile: DoPutFile(); break;
            case ActionPutContent: DoPutContent(); break;
        }
    }

    private static void DoPutContent()
    {
        string text;
        byte[]? png;
        lock (Gate)
        {
            text = _pendingContentText;
            png = _pendingContentPng is { Length: > 0 } b ? (byte[])b.Clone() : null;
        }
        if (!OpenClipboard(_hwnd))
        {
            Log?.Invoke("буфер: занят другой программой — восстановленное содержимое не положено");
            return;
        }
        try
        {
            EmptyClipboard();
            _offerAt = Environment.TickCount64;
            SetMarker();
            if (!string.IsNullOrEmpty(text)) SetText(text);
            if (png is { Length: > 0 })
            {
                if (_pngFormat == 0) _pngFormat = RegisterClipboardFormatW("PNG");
                if (_pngFormat != 0) SetBytes(_pngFormat, png);
                var dib = PngToDib(png);
                if (dib is not null) SetBytes(CF_DIB, dib);
            }
            Log?.Invoke("буфер: содержимое этапа 2 восстановлено в буфере Windows (" +
                        (png is not null && text.Length > 0 ? "текст и картинка" : png is not null ? "картинка" : "текст") + ")");
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static byte[]? PngToDib(byte[] png)
    {
        try
        {
            using var input = new MemoryStream(png);
            using var bitmap = new Avalonia.Media.Imaging.Bitmap(input);
            var width = bitmap.PixelSize.Width;
            var height = bitmap.PixelSize.Height;
            if (width <= 0 || height <= 0) return null;
            var stride = width * 4;
            var size = stride * height;
            var pixels = Marshal.AllocHGlobal(size);
            try
            {
                bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, width, height), pixels, size, stride);
                var dib = new byte[40 + size];
                BitConverter.GetBytes(40).CopyTo(dib, 0);
                BitConverter.GetBytes(width).CopyTo(dib, 4);
                BitConverter.GetBytes(height).CopyTo(dib, 8);
                BitConverter.GetBytes((short)1).CopyTo(dib, 12);
                BitConverter.GetBytes((short)32).CopyTo(dib, 14);
                BitConverter.GetBytes(size).CopyTo(dib, 20);
                for (var y = 0; y < height; y++)
                {
                    var source = pixels + (height - 1 - y) * stride;
                    Marshal.Copy(source, dib, 40 + y * stride, stride);
                }
                return dib;
            }
            finally { Marshal.FreeHGlobal(pixels); }
        }
        catch { return null; }
    }

    private static void DoPutFile()
    {
        if (!OpenClipboard(_hwnd))
        {
            Log?.Invoke("буфер: занят другой программой — JSON-файл не положен");
            return;
        }
        try
        {
            EmptyClipboard();
            _offerAt = Environment.TickCount64;
            SetMarker();
            ProvideFiles();
            Log?.Invoke("буфер: готовый JSON-файл положен в буфер Windows — вставьте его в нужную папку");
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static void DoOffer()
    {
        if (!OpenClipboard(_hwnd))
        {
            Log?.Invoke("буфер: занят другой программой, код " + Marshal.GetLastWin32Error());
            return;
        }

        try
        {
            EmptyClipboard();
            _offerAt = Environment.TickCount64;

            // Маркер: по нему понимаем, что буфер наш.
            var marker = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)1);
            if (marker != IntPtr.Zero)
            {
                var pointer = GlobalLock(marker);
                if (pointer != IntPtr.Zero)
                {
                    Marshal.WriteByte(pointer, 1);
                    GlobalUnlock(marker);
                }

                SetClipboardData(_markerFormat, marker);
            }

            // Текст и картинку кладём сразу: они маленькие и нужны целиком.
            if (!string.IsNullOrEmpty(_text)) SetText(_text);
            if (_png is { Length: > 0 }) SetBytes(_pngFormat, _png);

            // Файлы — «обещанием»: пустой CF_HDROP, данные отдадим при вставке.
            if (_files.Count > 0) SetClipboardData(CF_HDROP, IntPtr.Zero);

            var what = new List<string>();
            if (_files.Count > 0) what.Add("файлов " + _files.Count);
            if (!string.IsNullOrEmpty(_text)) what.Add("текст");
            if (_png is { Length: > 0 }) what.Add("картинка");

            Log?.Invoke("буфер: предложено (" + string.Join(", ", what) + ") — жмите «Вставить»");
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static void DoClear()
    {
        if (!OpenClipboard(_hwnd)) return;

        try
        {
            EmptyClipboard();
            lock (Gate)
            {
                _files = new List<string>();
                _text = "";
                _png = null;
                _packetId = "";
            }

            Log?.Invoke("буфер: очищен");
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// Отпустить буфер после вставки: снимаем нашу метку, чтобы буфер могли
    /// забрать другие программы (Real VNC, Word, браузер).
    public static void ReleaseAfterPaste()
    {
        lock (Gate) _files = new List<string>();

        if (_hwnd != IntPtr.Zero) PostTo(_hwnd, ActionClear);
    }

    private static void PostTo(IntPtr hwnd, int action) => PostMessageW(hwnd, WM_APP_ACTION, new IntPtr(action), IntPtr.Zero);

    /// Кнопка «вставить сейчас»: не ждём меню, сразу отдаём данные.
    private static void DoProvide()
    {
        if (!OpenClipboard(_hwnd))
        {
            Log?.Invoke("буфер: занят, не отдать данные");
            return;
        }

        try
        {
            ProvideFiles();
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static void OnRequested(uint format)
    {
        var waited = Environment.TickCount64 - _offerAt;
        var sinceLeft = Environment.TickCount64 - MouseWatch.LastLeftClick;

        if (waited < GuardMs || sinceLeft > LeftClickWindowMs)
        {
            // Не отбиваем каждую чужую просьбу: при открытом меню и работе других
            // программ их бывает десятки в секунду — журнал от этого распухает.
            _skipCount++;

            if (Environment.TickCount64 - _skipLogAt > 10000)
            {
                Log?.Invoke("буфер: чужих запросов " + _skipCount + " — это меню или другие программы");
                _skipLogAt = Environment.TickCount64;
                _skipCount = 0;
            }
            // Запрос надо «закрыть», иначе приложение будет ждать данные,
            // а буфер останется занятым нами.
            SetClipboardData(format, IntPtr.Zero);
            return;
        }

        Log?.Invoke("буфер: настоящая вставка через " + waited + " мс");

        // В буфер отдаём маленький файл-паспорт: вставка происходит мгновенно,
        // а большие данные пойдут прямо в папку-получатель.
        ProvidePlaceholder();

        var id = PacketId;

        // ВАЖНО: этот поток держит буфер обмена, и Проводник ждёт ответа.
        // Определение папки (PowerShell) — долгое, поэтому уводим его в сторону,
        // иначе мышка «крутится» и всё встаёт.
        var hwnd = GetForegroundWindow();

        if (!string.IsNullOrEmpty(id))
            System.Threading.Tasks.Task.Run(() => Pasted?.Invoke(id, hwnd));
    }

    /// Положить в буфер файл-паспорт (крошечный), чтобы вставка была мгновенной.
    private static void ProvidePlaceholder()
    {
        var path = "";
        try { path = Placeholder?.Invoke(PacketId) ?? string.Empty; } catch { }

        if (path.Length == 0 || !File.Exists(path))
        {
            ProvideFiles();
            return;
        }

        lock (Gate) _files = new List<string> { path };
        ProvideFiles();

        Log?.Invoke("буфер: вставлен паспорт " + Path.GetFileName(path));
    }

    /// Положить настоящие данные (внутри уже открытого буфера).
    private static void ProvideFiles()
    {
        List<string> files;
        lock (Gate) files = new List<string>(_files);

        if (files.Count == 0) return;

        var bytes = new List<byte>();
        foreach (var file in files)
        {
            var wide = Encoding.Unicode.GetBytes(file + "\0");
            bytes.AddRange(wide);
        }
        bytes.AddRange(new byte[] { 0, 0 });

        var header = Marshal.SizeOf<DROPFILES>();
        var size = header + bytes.Count;

        var memory = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)size);
        if (memory == IntPtr.Zero) return;

        var pointer = GlobalLock(memory);
        if (pointer == IntPtr.Zero) return;

        for (var i = 0; i < size; i++) Marshal.WriteByte(pointer, i, 0);

        var drop = new DROPFILES { pFiles = (uint)header, ptX = 0, ptY = 0, fNC = 0, fWide = 1 };
        Marshal.StructureToPtr(drop, pointer, false);
        Marshal.Copy(bytes.ToArray(), 0, pointer + header, bytes.Count);

        GlobalUnlock(memory);
        SetClipboardData(CF_HDROP, memory);

        Log?.Invoke("буфер: отдано файлов " + files.Count);
    }

    /// Поставить нашу метку «это буфер SiaDesk»: по ней клиенты пропускают
    /// такое изменение и не присылают паспорт обратно (иначе получается петля).
    private static void SetMarker()
    {
        if (_markerFormat == 0) return;

        var marker = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)1);
        if (marker == IntPtr.Zero) return;

        var pointer = GlobalLock(marker);
        if (pointer != IntPtr.Zero)
        {
            Marshal.WriteByte(pointer, 1);
            GlobalUnlock(marker);
        }

        SetClipboardData(_markerFormat, marker);
    }

    private static void SetText(string text)
    {
        var bytes = Encoding.Unicode.GetBytes(text + "\0");
        SetBytes(CF_UNICODETEXT, bytes);
    }

    private static void SetBytes(uint format, byte[] data)
    {
        var memory = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)data.Length);
        if (memory == IntPtr.Zero) return;

        var pointer = GlobalLock(memory);
        if (pointer == IntPtr.Zero) return;

        Marshal.Copy(data, 0, pointer, data.Length);
        GlobalUnlock(memory);
        SetClipboardData(format, memory);
    }
}
