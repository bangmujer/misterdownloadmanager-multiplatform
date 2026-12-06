using Cairo;
using Gdk;
using Gtk;
using Mdm.Core;
using Xilium.CefGlue;

namespace Mdm.Linux;

/// <summary>
/// Browser Chromium (CEF 120 via CefGlue) di-embed ke GTK3 dengan
/// off-screen rendering: CEF me-render ke buffer BGRA, widget ini
/// melukisnya lewat Cairo; event mouse/keyboard GTK diteruskan ke CEF.
///
/// PESAN JS → C#: CefGlue 120 TIDAK punya CefMessageRouter (tidak ada
/// window.cefQuery). Sebagai gantinya, render process mendaftarkan V8
/// extension (MdmRenderProcessHandler.OnContextCreated) yang membuat
/// objek window.MdmLog / MdmMedia / MdmShare dengan fungsi postMessage;
/// fungsi itu mengirim process message "MdmMessage" [channel, payload]
/// ke browser process, diterima MdmClient.OnProcessMessageReceived.
///
/// API CefGlue di sini diverifikasi langsung dari assembly
/// Xilium.CefGlue.dll 120.6099.215 (reflection probe), bukan dari ingatan.
/// </summary>
public sealed class CefBrowserView : DrawingArea
{
    private readonly MdmClient _client;
    private CefBrowser? _browser;
    private int _viewWidth = 800;
    private int _viewHeight = 600;

    private readonly object _pixelsLock = new();
    private byte[] _pixels = Array.Empty<byte>();
    private int _pixelsWidth;
    private int _pixelsHeight;
    private byte[] _popupPixels = Array.Empty<byte>();
    private CefRectangle _popupRect;
    private bool _popupVisible;

    private string _lastMediaJson = string.Empty;
    private string _currentUrl = string.Empty;

    /// <summary>Media ditemukan (MdmMedia): JSON {type, url}.</summary>
    public event Action<string>? MediaFound;

    /// <summary>Pesan DevTools dari halaman (MdmDevTools): JSON {kind: ...}.</summary>
    public event Action<string>? DevToolsMessage;

    /// <summary>Pesan share Terabox (MdmShare): JSON info share.</summary>
    public event Action<string>? ShareRequested;

    /// <summary>Perubahan URL / status loading halaman utama.</summary>
    public event Action<string>? AddressChanged;
    public event Action<bool, bool, bool>? LoadingChanged;

    /// <summary>Hasil cari di halaman (v0.6.0): (total cocok, ordinal aktif).</summary>
    public event Action<int, int>? FindResult;

    public CefBrowserView(string startUrl, CefRequestContext? requestContext = null)
    {
        CanFocus = true;
        AddEvents((int)(EventMask.ButtonPressMask | EventMask.ButtonReleaseMask |
                        EventMask.PointerMotionMask | EventMask.ScrollMask |
                        EventMask.KeyPressMask | EventMask.KeyReleaseMask |
                        EventMask.FocusChangeMask | EventMask.LeaveNotifyMask));
        _client = new MdmClient(this);
        _client.ChannelMessage += OnChannelMessage;
        _client.BrowserCreated += b => _browser = b;
        _client.FindResult += (count, ordinal) => FindResult?.Invoke(count, ordinal);

        var windowInfo = CefWindowInfo.Create();
        windowInfo.SetAsWindowless(IntPtr.Zero, false);
        // JANGAN CreateBrowserSync di sini: dengan MultiThreadedMessageLoop
        // =true, UI thread CEF bukan thread utama .NET — CreateBrowserSync
        // dari thread utama mengembalikan null (terbukti: ArgumentNull-
        // Exception di FromNative, browser tidak pernah dibuat). Buat
        // browser lewat task di UI thread; browser-nya tiba lewat
        // OnAfterCreated → BrowserCreated → _browser.
        if (!CefRuntime.PostTask(CefThreadId.UI,
                new CreateBrowserTask(windowInfo, _client, new CefBrowserSettings(), startUrl, requestContext)))
        {
            MdmDebug.Log("PostTask UI gagal — browser tidak dibuat");
        }

        Drawn += OnDrawn;
        SizeAllocated += (_, e) =>
        {
            _viewWidth = Math.Max(1, e.Allocation.Width);
            _viewHeight = Math.Max(1, e.Allocation.Height);
            _browser?.GetHost().WasResized();
        };
        ButtonPressEvent += (_, e) => SendMouseClick(e.Event, mouseUp: false);
        ButtonReleaseEvent += (_, e) => SendMouseClick(e.Event, mouseUp: true);
        MotionNotifyEvent += (_, e) =>
            _browser?.GetHost().SendMouseMoveEvent(ToMouseEvent(e.Event), false);
        ScrollEvent += (_, e) => SendMouseWheel(e.Event);
        KeyPressEvent += (_, e) => SendKey(e.Event, isDown: true);
        KeyReleaseEvent += (_, e) => SendKey(e.Event, isDown: false);
        FocusInEvent += (_, _) => _browser?.GetHost().SetFocus(true);
        FocusOutEvent += (_, _) => _browser?.GetHost().SetFocus(false);
        LeaveNotifyEvent += (_, _) =>
            _browser?.GetHost().SendMouseMoveEvent(new CefMouseEvent { X = -1, Y = -1 }, true);
    }

    public void Load(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
        _browser?.GetMainFrame().LoadUrl(url);
    }

    public void GoBack() { if (_browser?.CanGoBack == true) _browser.GoBack(); }
    public void GoForward() { if (_browser?.CanGoForward == true) _browser.GoForward(); }
    public void Reload() => _browser?.Reload();
    /// <summary>Cetak halaman (v0.7.0, port iOS printCurrentPage): dialog cetak sistem.</summary>
    public void Print() => _browser?.GetHost().Print();

    /// <summary>
    /// DevTools Chromium asli (F12 ala Chrome): dibuka sebagai popup native
    /// di dalam jendela Gtk yang diberikan (handle X11-nya). Klien DevTools
    /// dipisah dari MdmClient supaya OnAfterCreated-nya tidak menimpa
    /// _browser view ini dengan browser DevTools.
    /// </summary>
    public void ShowDevTools(IntPtr parentHandle)
    {
        if (_browser == null) return;
        var info = CefWindowInfo.Create();
        info.SetAsPopup(parentHandle, "DevTools");
        _browser.GetHost().ShowDevTools(info, new DevToolsClient(), new CefBrowserSettings(), new CefPoint(0, 0));
    }

    public void CloseDevTools() => _browser?.GetHost().CloseDevTools();
    public string LastMediaJson => _lastMediaJson;
    public string CurrentUrl => _currentUrl;

    /// <summary>Cari di halaman (v0.6.0): hasil via event FindResult.</summary>
    public void Find(string text, bool forward, bool findNext) =>
        _browser?.GetHost().Find(text, forward, false, findNext);
    public void StopFinding() => _browser?.GetHost().StopFinding(true);

    /// <summary>Terapkan pengaturan situs untuk tab ini (v0.6.0, port iOS):
    /// UA override + gambar + JS lewat preferensi request context CEF.</summary>
    public void ApplySiteSettings(SiteSetting setting, string defaultUa, string mobileUa, string desktopUa)
    {
        try
        {
            var rc = _browser?.GetHost().GetRequestContext();
            if (rc == null) return;
            var ua = setting.EffectiveUserAgent(defaultUa, mobileUa, desktopUa);
            SetPref(rc, "general.useragent_override", ua ?? "");
            SetPref(rc, "webkit.webprefs.images_enabled", setting.ImagesEnabled);
            SetPref(rc, "webkit.webprefs.javascript_enabled", setting.JavaScriptEnabled);
        }
        catch { }
    }

    private static void SetPref(CefRequestContext rc, string name, string value)
    {
        var v = CefValue.Create();
        v.SetString(value);
        rc.SetPreference(name, v, out _);
    }

    private static void SetPref(CefRequestContext rc, string name, bool value)
    {
        var v = CefValue.Create();
        v.SetBool(value);
        rc.SetPreference(name, v, out _);
    }

    internal (int Width, int Height) ViewSize => (_viewWidth, _viewHeight);

    internal void SetPixels(CefPaintElementType type, IntPtr buffer, int width, int height)
    {
        var len = width * height * 4;
        var copy = new byte[len];
        System.Runtime.InteropServices.Marshal.Copy(buffer, copy, 0, len);
        lock (_pixelsLock)
        {
            if (type == CefPaintElementType.View)
            {
                _pixels = copy;
                _pixelsWidth = width;
                _pixelsHeight = height;
            }
            else
            {
                _popupPixels = copy;
            }
        }
        Application.Invoke((_, _) => QueueDraw());
    }

    internal void SetPopupRect(CefRectangle rect, bool visible)
    {
        lock (_pixelsLock)
        {
            _popupRect = rect;
            _popupVisible = visible;
        }
        Application.Invoke((_, _) => QueueDraw());
    }

    internal void InjectScripts(CefFrame frame)
    {
        try
        {
            _injectionScript ??= BuildCurrentInjectionScript();
            frame.ExecuteJavaScript(_injectionScript, frame.Url, 0);
        }
        catch
        {
            // Injeksikan gagal (mis. shared-js tidak ikut ter-copy): jangan
            // jatuhkan browser; halaman tetap tampil tanpa skrip MDM.
        }
    }

    private string? _injectionScript;

    private string BuildCurrentInjectionScript()
    {
        var settings = MdmSettings.Load();
        var us = new UserscriptManager();
        us.Load();
        return BrowserScripts.BuildInjectionScript(
            enabledBuiltins: us.EnabledBuiltinIds(settings),
            customScripts: us.EnabledCustomSources());
    }

    /// <summary>Bangun ulang skrip injeksi (sesudah saklar userscript /
    /// pengaturan berubah). Dipanggil UI setelah dialog ditutup.</summary>
    public void RefreshInjectionScript() => _injectionScript = null;

    private readonly Dictionary<string, TaskCompletionSource<string>> _pendingEvals = new();

    /// <summary>Evaluasi JS dengan nilai balik lewat helper __mdmEval
    /// (CefGlue tidak punya EvaluateScriptAsync — hasilnya diposting
    /// balik lewat MdmLog sebagai {mdmEval: true, id, result}).
    /// Dipakai halaman Forensik (judul, daftar skrip, storage, probe).</summary>
    public async Task<string> EvalAsync(string js, int timeoutMs = 10000)
    {
        var frame = _browser?.GetMainFrame();
        if (frame == null) return "";
        var id = "e" + Guid.NewGuid().ToString("N")[..12];
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingEvals) _pendingEvals[id] = tcs;
        try
        {
            var call = "__mdmEval(" + System.Text.Json.JsonSerializer.Serialize(id)
                + ", " + System.Text.Json.JsonSerializer.Serialize(js) + ")";
            frame.ExecuteJavaScript(call, frame.Url, 0);
            using var cts = new CancellationTokenSource(timeoutMs);
            using (cts.Token.Register(() => tcs.TrySetResult("")))
            {
                return await tcs.Task;
            }
        }
        catch
        {
            return "";
        }
        finally
        {
            lock (_pendingEvals) _pendingEvals.Remove(id);
        }
    }

    /// <summary>Isi otomatis kata sandi untuk host halaman saat ini.
    /// Mengembalikan situs yang diisi, atau null bila tidak ada
    /// kredensial tersimpan.</summary>
    public string? AutofillForCurrentHost()
    {
        string host;
        try { host = new Uri(_currentUrl).Host; } catch { return null; }
        var entries = PasswordStore.ForHost(host);
        if (entries.Count == 0) return null;
        var frame = _browser?.GetMainFrame();
        if (frame == null) return null;
        frame.ExecuteJavaScript(AutofillScript.Build(entries[0]), frame.Url, 0);
        return entries[0].Site;
    }

    /// <summary>Scope tab pemilik view (id tab) — diteruskan ke ForensicStore supaya breakpoint tahu tab asalnya.</summary>
    public string Scope { get; set; } = "";

    private void OnChannelMessage(string channel, string payload)
    {
        MdmDebug.Log($"channel {channel}: {payload}");
        switch (channel)
        {
            case "MdmMedia":
                _lastMediaJson = payload;
                MediaFound?.Invoke(payload);
                break;
            case "MdmShare":
                ShareRequested?.Invoke(payload);
                break;
            case "MdmLog":
                if (ForensicStore.Instance.RecordFromJson(payload, Scope))
                {
                    MdmDebug.Log("forensic recorded");
                    break;
                }
                if (ForensicStore.Instance.TryCompleteEval(payload, out var id, out var result))
                {
                    lock (_pendingEvals)
                    {
                        if (_pendingEvals.TryGetValue(id, out var tcs))
                        {
                            _pendingEvals.Remove(id);
                            tcs.TrySetResult(result);
                        }
                    }
                    break;
                }
                // Log halaman — dibuang di UI (tidak ada konsol di app).
                break;
            case "MdmDevTools":
                DevToolsMessage?.Invoke(payload);
                break;
        }
    }

    private void OnDrawn(object sender, DrawnArgs e)
    {
        byte[] pixels;
        int w, h;
        byte[] popup;
        CefRectangle popupRect;
        bool popupVisible;
        lock (_pixelsLock)
        {
            pixels = _pixels;
            w = _pixelsWidth;
            h = _pixelsHeight;
            popup = _popupPixels;
            popupRect = _popupRect;
            popupVisible = _popupVisible;
        }
        var cr = e.Cr;
        if (pixels.Length > 0 && w > 0 && h > 0)
        {
            using var surface = new ImageSurface(pixels, Format.ARGB32, w, h, w * 4);
            cr.SetSourceSurface(surface, 0, 0);
            cr.Paint();
        }
        if (popupVisible && popup.Length > 0 && popupRect.Width > 0 && popupRect.Height > 0)
        {
            using var surface = new ImageSurface(popup, Format.ARGB32, popupRect.Width, popupRect.Height, popupRect.Width * 4);
            cr.SetSourceSurface(surface, popupRect.X, popupRect.Y);
            cr.Paint();
        }
    }

    private static CefMouseEvent ToMouseEvent(EventButton e) => new()
    {
        X = (int)e.X,
        Y = (int)e.Y,
        Modifiers = ToModifiers(e.State),
    };

    private static CefMouseEvent ToMouseEvent(EventMotion e) => new()
    {
        X = (int)e.X,
        Y = (int)e.Y,
        Modifiers = ToModifiers(e.State),
    };

    private static CefMouseEvent ToMouseEvent(EventScroll e) => new()
    {
        X = (int)e.X,
        Y = (int)e.Y,
        Modifiers = ToModifiers(e.State),
    };

    private static CefEventFlags ToModifiers(ModifierType state)
    {
        var flags = CefEventFlags.None;
        if (state.HasFlag(ModifierType.ShiftMask)) flags |= CefEventFlags.ShiftDown;
        if (state.HasFlag(ModifierType.ControlMask)) flags |= CefEventFlags.ControlDown;
        if (state.HasFlag(ModifierType.Mod1Mask)) flags |= CefEventFlags.AltDown;
        if (state.HasFlag(ModifierType.Button1Mask)) flags |= CefEventFlags.LeftMouseButton;
        if (state.HasFlag(ModifierType.Button2Mask)) flags |= CefEventFlags.MiddleMouseButton;
        if (state.HasFlag(ModifierType.Button3Mask)) flags |= CefEventFlags.RightMouseButton;
        return flags;
    }

    private void SendMouseClick(EventButton e, bool mouseUp)
    {
        var host = _browser?.GetHost();
        if (host == null) return;
        var type = e.Button switch
        {
            1 => CefMouseButtonType.Left,
            2 => CefMouseButtonType.Middle,
            3 => CefMouseButtonType.Right,
            _ => CefMouseButtonType.Left,
        };
        var clickCount = e.Type switch
        {
            EventType.DoubleButtonPress => 2,
            EventType.TripleButtonPress => 3,
            _ => 1,
        };
        host.SendMouseClickEvent(ToMouseEvent(e), type, mouseUp, clickCount);
    }

    private void SendMouseWheel(EventScroll e)
    {
        var host = _browser?.GetHost();
        if (host == null) return;
        // GDK delta ~1.0 per notch; CEF pakai satuan WHEEL_DELTA (120/notch).
        var dx = (int)(e.DeltaX * 120);
        var dy = (int)(e.DeltaY * 120);
        if (dx == 0 && dy == 0)
        {
            (dx, dy) = e.Direction switch
            {
                ScrollDirection.Up => (0, 120),
                ScrollDirection.Down => (0, -120),
                ScrollDirection.Left => (120, 0),
                ScrollDirection.Right => (-120, 0),
                _ => (0, 0),
            };
        }
        host.SendMouseWheelEvent(ToMouseEvent(e), dx, dy);
    }

    private void SendKey(EventKey e, bool isDown)
    {
        var host = _browser?.GetHost();
        if (host == null) return;
        var keyval = (uint)e.Key;
        var vk = ToWindowsKeyCode(keyval);
        var ch = (char)Keyval.ToUnicode(keyval);
        if (isDown)
        {
            host.SendKeyEvent(new CefKeyEvent
            {
                EventType = CefKeyEventType.RawKeyDown,
                WindowsKeyCode = vk,
                NativeKeyCode = e.HardwareKeycode,
                Modifiers = ToModifiers(e.State),
            });
            if (ch != '\0')
            {
                host.SendKeyEvent(new CefKeyEvent
                {
                    EventType = CefKeyEventType.Char,
                    WindowsKeyCode = vk,
                    NativeKeyCode = e.HardwareKeycode,
                    Modifiers = ToModifiers(e.State),
                    Character = ch,
                    UnmodifiedCharacter = ch,
                });
            }
        }
        else
        {
            host.SendKeyEvent(new CefKeyEvent
            {
                EventType = CefKeyEventType.KeyUp,
                WindowsKeyCode = vk,
                NativeKeyCode = e.HardwareKeycode,
                Modifiers = ToModifiers(e.State),
            });
        }
    }

    /// <summary>GDK keyval → Windows virtual-key code. Huruf a-z (keyval
    /// = kode Unicode huruf kecil) dipetakan ke VK huruf besar; angka
    /// sama; sisanya tabel tombol khusus yang umum.</summary>
    private static int ToWindowsKeyCode(uint keyval) => keyval switch
    {
        >= 0x61 and <= 0x7a => (int)(keyval - 0x20), // a-z → A-Z
        0xff08 => 8,    // BackSpace
        0xff09 => 9,    // Tab
        0xff0d => 13,   // Return
        0xff1b => 27,   // Escape
        0xff50 => 36,   // Home
        0xff51 => 37,   // Left
        0xff52 => 38,   // Up
        0xff53 => 39,   // Right
        0xff54 => 40,   // Down
        0xff55 => 33,   // Prior (PageUp)
        0xff56 => 34,   // Next (PageDown)
        0xff57 => 35,   // End
        0xff63 => 45,   // Insert
        0xffff => 46,   // Delete
        >= 0xffbe and <= 0xffc9 => (int)(keyval - 0xffbe + 112), // F1-F12
        _ => (int)keyval,
    };

    internal void NotifyAddress(string url)
    {
        _currentUrl = url;
        try { ForensicStore.Instance.SetHost(url); } catch { }
        AddressChanged?.Invoke(url);
    }
    internal void NotifyLoading(bool isLoading, bool canGoBack, bool canGoForward) =>
        LoadingChanged?.Invoke(isLoading, canGoBack, canGoForward);
}

/// <summary>CefApp aplikasi: render process handler mendaftarkan objek
/// MdmLog/MdmMedia/MdmShare di tiap konteks V8 baru.</summary>
public sealed class MdmApp : CefApp
{
    private readonly MdmRenderProcessHandler _renderHandler = new();

    protected override CefRenderProcessHandler GetRenderProcessHandler() => _renderHandler;

    protected override void OnBeforeCommandLineProcessing(string processType, CefCommandLine commandLine)
    {
        MdmDebug.Log($"OnBeforeCommandLineProcessing processType='{processType}'");
        // /dev/shm kecil (container/sandbox, di sini 794M) bikin renderer
        // mati std::bad_alloc — Chromium pakai /tmp saja untuk shared
        // memory. Di mesin user biasa flag ini tidak berpengaruh.
        commandLine.AppendSwitch("disable-dev-shm-usage");
        // OSR (off-screen rendering) tidak butuh GPU process sama sekali;
        // di headless/Xvfb proses GPU gagal launch berulang (error 1002)
        // lalu CEF FATAL "GPU process isn't usable". Software rendering
        // cukup untuk tab browser MDM.
        commandLine.AppendSwitch("disable-gpu");
        // Zygote TIDAK BOLEH dipakai dari host .NET: zygote adalah proses
        // .NET (apphost + runtime terkelola) dan child process di-fork
        // darinya — fork proses multithread terkelola membuat child
        // (GPU/renderer) crash seketika (launch failed error 1002, FATAL
        // "GPU process isn't usable"). Tanpa zygote, tiap child di-spawn
        // lewat exec baru (Main → ExecuteProcess mengenali --type=).
        commandLine.AppendSwitch("no-zygote");
    }
}

/// <summary>Render process: definisikan window.Mdm* di tiap konteks JS.
/// Satu MdmV8Handler per channel (nama channel disimpan di instance,
/// karena Execute() hanya menerima nama fungsi "postMessage").</summary>
public sealed class MdmRenderProcessHandler : CefRenderProcessHandler
{
    // Handler harus tetap hidup selama render process jalan.
    private readonly MdmV8Handler[] _handlers = BrowserScripts.ChannelNames
        .Select(c => new MdmV8Handler(c)).ToArray();

    protected override void OnContextCreated(CefBrowser browser, CefFrame frame, CefV8Context context)
    {
        MdmDebug.Log($"V8 context created: frame={(frame.IsMain ? "main" : "sub")} {frame.Url}");
        var global = context.GetGlobal();
        for (var i = 0; i < BrowserScripts.ChannelNames.Length; i++)
        {
            var channel = BrowserScripts.ChannelNames[i];
            var obj = CefV8Value.CreateObject(null, null);
            var fn = CefV8Value.CreateFunction("postMessage", _handlers[i]);
            obj.SetValue("postMessage", fn, CefV8PropertyAttribute.None);
            global.SetValue(channel, obj, CefV8PropertyAttribute.None);
        }
    }
}

public sealed class MdmV8Handler : CefV8Handler
{
    private readonly string _channel;

    public MdmV8Handler(string channel) => _channel = channel;

    protected override bool Execute(string name, CefV8Value obj, CefV8Value[] arguments, out CefV8Value returnValue, out string exception)
    {
        returnValue = CefV8Value.CreateUndefined();
        exception = null!;
        if (arguments.Length == 0 || !arguments[0].IsString) return true;
        var payload = arguments[0].GetStringValue();
        var context = CefV8Context.GetCurrentContext();
        var frame = context?.GetFrame();
        if (frame == null) return true;
        var msg = CefProcessMessage.Create(BrowserScripts.ProcessMessageName);
        var args = msg.Arguments;
        if (args == null) return true;
        args.SetSize(2);
        args.SetString(0, _channel);
        args.SetString(1, payload);
        frame.SendProcessMessage(CefProcessId.Browser, msg);
        return true;
    }
}

/// <summary>Task pembuatan browser — harus jalan di UI thread CEF.</summary>
public sealed class CreateBrowserTask : CefTask
{
    private readonly CefWindowInfo _windowInfo;
    private readonly CefClient _client;
    private readonly CefBrowserSettings _settings;
    private readonly string _url;
    private readonly CefRequestContext? _requestContext;

    public CreateBrowserTask(CefWindowInfo windowInfo, CefClient client, CefBrowserSettings settings, string url, CefRequestContext? requestContext = null)
    {
        _windowInfo = windowInfo;
        _client = client;
        _settings = settings;
        _url = url;
        _requestContext = requestContext;
    }

    protected override void Execute()
    {
        MdmDebug.Log("CreateBrowserTask.Execute (UI thread)");
        CefBrowserHost.CreateBrowser(_windowInfo, _client, _settings, _url, null, _requestContext);
    }
}

/// <summary>Handler hasil cari di halaman (v0.6.0).</summary>
public sealed class MdmFindHandler : CefFindHandler
{
    public event Action<int, int>? FindResult;

    protected override void OnFindResult(CefBrowser browser, int identifier, int count, CefRectangle selectionRect, int activeMatchOrdinal, bool finalUpdate)
    {
        if (finalUpdate) FindResult?.Invoke(count, activeMatchOrdinal);
    }
}

/// <summary>Klien minimal untuk browser DevTools (F12): tanpa handler apa pun — CEF yang mengatur jendela popup-nya sendiri.</summary>
public sealed class DevToolsClient : CefClient
{
}

public sealed class MdmClient : CefClient
{
    private readonly CefBrowserView _view;
    private readonly MdmRenderHandler _renderHandler;
    private readonly MdmLoadHandler _loadHandler;
    private readonly MdmLifeSpanHandler _lifeSpanHandler;
    private readonly MdmFindHandler _findHandler;

    public event Action<string, string>? ChannelMessage;
    public event Action<CefBrowser>? BrowserCreated;
    public event Action<int, int>? FindResult;

    public MdmClient(CefBrowserView view)
    {
        _view = view;
        _renderHandler = new MdmRenderHandler(view);
        _loadHandler = new MdmLoadHandler(view);
        _lifeSpanHandler = new MdmLifeSpanHandler(b => BrowserCreated?.Invoke(b));
        _findHandler = new MdmFindHandler();
        _findHandler.FindResult += (count, ordinal) => FindResult?.Invoke(count, ordinal);
    }

    protected override CefRenderHandler GetRenderHandler() => _renderHandler;
    protected override CefLoadHandler GetLoadHandler() => _loadHandler;
    protected override CefLifeSpanHandler GetLifeSpanHandler() => _lifeSpanHandler;
    protected override CefFindHandler GetFindHandler() => _findHandler;

    protected override bool OnProcessMessageReceived(CefBrowser browser, CefFrame frame, CefProcessId sourceProcess, CefProcessMessage message)
    {
        var args = message.Arguments;
        if (message.Name == BrowserScripts.ProcessMessageName && args != null && args.Count >= 2)
        {
            ChannelMessage?.Invoke(args.GetString(0), args.GetString(1));
            return true;
        }
        return false;
    }
}

public sealed class MdmRenderHandler : CefRenderHandler
{
    private readonly CefBrowserView _view;
    private bool _paintLogged;

    public MdmRenderHandler(CefBrowserView view) => _view = view;

    protected override void GetViewRect(CefBrowser browser, out CefRectangle rect)
    {
        var (w, h) = _view.ViewSize;
        rect = new CefRectangle { X = 0, Y = 0, Width = w, Height = h };
    }

    // Anggota abstrak CefRenderHandler lain yang tidak dipakai MDM:
    // kembalikan nilai default / no-op supaya tidak merusak render.
    protected override CefAccessibilityHandler? GetAccessibilityHandler() => null;

    protected override bool GetScreenInfo(CefBrowser browser, CefScreenInfo screenInfo) => false;

    protected override void OnAcceleratedPaint(CefBrowser browser, CefPaintElementType type, CefRectangle[] dirtyRects, IntPtr sharedHandle)
    {
        // Render akselerasi GPU tidak dipakai (software OSR) — abaikan.
    }

    protected override void OnScrollOffsetChanged(CefBrowser browser, double x, double y)
    {
    }

    protected override void OnImeCompositionRangeChanged(CefBrowser browser, CefRange selectedRange, CefRectangle[] characterBounds)
    {
    }

    protected override void OnPaint(CefBrowser browser, CefPaintElementType type, CefRectangle[] dirtyRects, IntPtr buffer, int width, int height)
    {
        if (!_paintLogged)
        {
            _paintLogged = true;
            MdmDebug.Log($"first paint: type={type} {width}x{height}");
        }
        _view.SetPixels(type, buffer, width, height);
    }

    protected override void OnPopupShow(CefBrowser browser, bool show)
    {
        if (!show) _view.SetPopupRect(new CefRectangle(), false);
    }

    protected override void OnPopupSize(CefBrowser browser, CefRectangle rect) =>
        _view.SetPopupRect(rect, true);
}

public sealed class MdmLoadHandler : CefLoadHandler
{
    private readonly CefBrowserView _view;

    public MdmLoadHandler(CefBrowserView view) => _view = view;

    protected override void OnLoadEnd(CefBrowser browser, CefFrame frame, int httpStatusCode)
    {
        if (!frame.IsMain) return;
        MdmDebug.Log($"load end: {frame.Url} status={httpStatusCode}");
        _view.InjectScripts(frame);
        _view.NotifyAddress(frame.Url);
    }

    protected override void OnLoadError(CefBrowser browser, CefFrame frame, CefErrorCode errorCode, string errorText, string failedUrl)
    {
        if (!frame.IsMain) return;
        MdmDebug.Log($"load error: {failedUrl} code={errorCode} {errorText}");
    }

    protected override void OnLoadingStateChange(CefBrowser browser, bool isLoading, bool canGoBack, bool canGoForward) =>
        _view.NotifyLoading(isLoading, canGoBack, canGoForward);
}

public sealed class MdmLifeSpanHandler : CefLifeSpanHandler
{
    private readonly Action<CefBrowser> _onCreated;

    public MdmLifeSpanHandler(Action<CefBrowser> onCreated) => _onCreated = onCreated;

    protected override void OnAfterCreated(CefBrowser browser)
    {
        MdmDebug.Log($"browser created: id={browser.Identifier}");
        _onCreated(browser);
    }
}

/// <summary>
/// Handler muat ekstensi (Batch F v0.7.0): mencatat kegagalan muat unpacked.
/// OnExtensionLoadFailed di CefGlue bersifat protected virtual.
/// </summary>
public sealed class MdmExtensionHandler : CefExtensionHandler
{
    public bool Failed { get; private set; }
    public CefErrorCode LastError { get; private set; }

    protected override void OnExtensionLoadFailed(CefErrorCode errorCode)
    {
        Failed = true;
        LastError = errorCode;
    }
}

/// <summary>
/// Host ekstensi Chrome di Linux (Batch F v0.7.0, port iOS NativeExtensions):
/// LoadExtension API CefGlue memungkinkan muat unpacked langsung tanpa
/// restart; Web Store tetap lewat file "External Extensions" (core).
/// </summary>
public static class ChromeExtensionHost
{
    public sealed record LoadedExtension(
        string Id, string Name, string Version, string Description, bool IsLoaded, string Path);

    /// <summary>Muat ekstensi unpacked dari folder (berisi manifest.json) — langsung aktif.</summary>
    public static (bool Ok, string Error) LoadUnpacked(string dir)
    {
        try
        {
            var manifestPath = System.IO.Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) return (false, "Folder itu tidak berisi manifest.json.");
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
            var dict = ManifestToDict(doc.RootElement);
            var handler = new MdmExtensionHandler();
            CefRequestContext.GetGlobalContext().LoadExtension(dir, dict, handler);
            // LoadExtension bersifat async — beri waktu singkat lalu cek status.
            for (var i = 0; i < 20 && !handler.Failed; i++)
            {
                var ctx = CefRequestContext.GetGlobalContext();
                if (ctx.GetExtensions(out var ids) && ids.Any(id =>
                    ctx.GetExtension(id) is { } e && e.Path == dir && e.IsLoaded))
                    return (true, "");
                Thread.Sleep(100);
            }
            return handler.Failed
                ? (false, "Gagal memuat ekstensi: " + handler.LastError)
                : (false, "Ekstensi tidak terkonfirmasi termuat — coba lagi.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>Daftar ekstensi yang sedang dimuat CEF (id, nama, versi, path).</summary>
    public static List<LoadedExtension> ListLoaded()
    {
        var result = new List<LoadedExtension>();
        try
        {
            var ctx = CefRequestContext.GetGlobalContext();
            if (!ctx.GetExtensions(out var ids)) return result;
            foreach (var id in ids)
            {
                var ext = ctx.GetExtension(id);
                if (ext == null) continue;
                string name = id, version = "", desc = "";
                try
                {
                    var m = ext.GetManifest();
                    if (m != null)
                    {
                        name = m.GetString("name") ?? id;
                        version = m.GetString("version") ?? "";
                        desc = m.GetString("description") ?? "";
                    }
                }
                catch { }
                if (name.StartsWith("__MSG_", StringComparison.Ordinal)) name = id;
                if (desc.StartsWith("__MSG_", StringComparison.Ordinal)) desc = "";
                result.Add(new LoadedExtension(id, name, version, desc, ext.IsLoaded, ext.Path ?? ""));
            }
        }
        catch { }
        return result.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Nonaktifkan ekstensi yang sedang dimuat (Unload). Aktifkan lagi = LoadUnpacked(path).</summary>
    public static bool Unload(string id)
    {
        try
        {
            var ext = CefRequestContext.GetGlobalContext().GetExtension(id);
            if (ext == null) return false;
            ext.Unload();
            return true;
        }
        catch { return false; }
    }

    /// <summary>Atur state aktif/nonaktif lewat preferensi (sama seperti Windows).</summary>
    public static bool SetEnabled(string id, bool enable)
    {
        try
        {
            var v = CefValue.Create();
            v.SetInt(enable ? 1 : 0);
            return CefRequestContext.GetGlobalContext()
                .SetPreference("extensions.settings." + id + ".state", v, out _);
        }
        catch { return false; }
    }

    /// <summary>Konversi manifest.json (System.Text.Json) ke CefDictionaryValue.</summary>
    public static CefDictionaryValue ManifestToDict(System.Text.Json.JsonElement el)
    {
        var dict = CefDictionaryValue.Create();
        if (el.ValueKind != System.Text.Json.JsonValueKind.Object) return dict;
        foreach (var prop in el.EnumerateObject())
            SetValue(dict, prop.Name, prop.Value);
        return dict;
    }

    private static void SetValue(CefDictionaryValue dict, string key, System.Text.Json.JsonElement el)
    {
        switch (el.ValueKind)
        {
            case System.Text.Json.JsonValueKind.String:
                dict.SetString(key, el.GetString() ?? "");
                break;
            case System.Text.Json.JsonValueKind.Number:
                if (el.TryGetInt32(out var i)) dict.SetInt(key, i);
                else dict.SetDouble(key, el.GetDouble());
                break;
            case System.Text.Json.JsonValueKind.True:
            case System.Text.Json.JsonValueKind.False:
                dict.SetBool(key, el.GetBoolean());
                break;
            case System.Text.Json.JsonValueKind.Object:
                dict.SetDictionary(key, ManifestToDict(el));
                break;
            case System.Text.Json.JsonValueKind.Array:
                var list = CefListValue.Create();
                list.SetSize(el.GetArrayLength());
                var idx = 0;
                foreach (var item in el.EnumerateArray())
                    SetListValue(list, idx++, item);
                dict.SetList(key, list);
                break;
            default:
                dict.SetNull(key);
                break;
        }
    }

    private static void SetListValue(CefListValue list, int idx, System.Text.Json.JsonElement el)
    {
        switch (el.ValueKind)
        {
            case System.Text.Json.JsonValueKind.String:
                list.SetString(idx, el.GetString() ?? "");
                break;
            case System.Text.Json.JsonValueKind.Number:
                if (el.TryGetInt32(out var i)) list.SetInt(idx, i);
                else list.SetDouble(idx, el.GetDouble());
                break;
            case System.Text.Json.JsonValueKind.True:
            case System.Text.Json.JsonValueKind.False:
                list.SetBool(idx, el.GetBoolean());
                break;
            case System.Text.Json.JsonValueKind.Object:
                list.SetDictionary(idx, ManifestToDict(el));
                break;
            case System.Text.Json.JsonValueKind.Array:
                var sub = CefListValue.Create();
                sub.SetSize(el.GetArrayLength());
                var j = 0;
                foreach (var item in el.EnumerateArray())
                    SetListValue(sub, j++, item);
                list.SetList(idx, sub);
                break;
            default:
                list.SetNull(idx);
                break;
        }
    }
}
