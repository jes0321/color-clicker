using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ColorClicker;

static class Native
{
    public const int WM_HOTKEY = 0x0312, WM_DPICHANGED = 0x02E0;
    public const uint MOD_NOREPEAT = 0x4000;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public MOUSEINPUT mi; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out RECT value, int size);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder s, int n);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    // 화면 좌표 (x, y)를 덮고 있는 맨 위 창 (최상위 창 핸들)
    public static IntPtr RootWindowAt(int x, int y) => GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2); // GA_ROOT

    // 창이 실제로 보이는 영역 (그림자/투명 테두리 제외)
    public static Int32Rect WindowBounds(IntPtr hWnd)
    {
        if (DwmGetWindowAttribute(hWnd, 9, out var r, 16) != 0) GetWindowRect(hWnd, out r); // DWMWA_EXTENDED_FRAME_BOUNDS
        return new Int32Rect(r.L, r.T, Math.Max(0, r.R - r.L), Math.Max(0, r.B - r.T));
    }

    public static bool IsOwnWindow(IntPtr hWnd) { GetWindowThreadProcessId(hWnd, out uint pid); return pid == Environment.ProcessId; }

    // ---- 크롬 창 열고 닫기, 글자 입력 (재입장용) ----

    delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    public const int SW_MAXIMIZE = 3, SW_RESTORE = 9;
    public const uint WM_CLOSE = 0x0010;

    // 보이는 크롬 창 전부
    public static HashSet<IntPtr> ChromeWindows()
    {
        var set = new HashSet<IntPtr>();
        var cls = new System.Text.StringBuilder(64);
        EnumWindows((h, _) =>
        {
            cls.Clear();
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() == "Chrome_WidgetWin_1" && IsWindowVisible(h) && WindowTitle(h).Length > 0) set.Add(h);
            return true;
        }, IntPtr.Zero);
        return set;
    }

    // r 중 화면 안에 있는 부분 (화면 밖은 캡처할 수 없음). 없으면 너비·높이가 0 이하
    public static Int32Rect OnScreen(Int32Rect r)
    {
        var vs = VirtualScreen;
        int x0 = Math.Max(r.X, vs.X), y0 = Math.Max(r.Y, vs.Y);
        return new Int32Rect(x0, y0, Math.Min(r.X + r.Width, vs.X + vs.Width) - x0, Math.Min(r.Y + r.Height, vs.Y + vs.Height) - y0);
    }

    // SetWindowPos에 그대로 넣을 수 있는 창 사각형 (보이지 않는 테두리 포함)
    public static Int32Rect RawRect(IntPtr hWnd)
    {
        GetWindowRect(hWnd, out var r);
        return new Int32Rect(r.L, r.T, r.R - r.L, r.B - r.T);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct KINPUT { public uint type; public KEYBDINPUT ki; long pad; } // INPUT과 같은 크기가 되도록 채움

    const uint KEYUP = 0x0002, UNICODE = 0x0004;

    [DllImport("user32.dll", EntryPoint = "SendInput")] static extern uint SendKeys(uint count, KINPUT[] inputs, int size);

    static void Key(ushort vk, ushort scan, uint flags) =>
        SendKeys(1, [new KINPUT { type = 1, ki = new() { wVk = vk, wScan = scan, dwFlags = flags } }], Marshal.SizeOf<INPUT>());

    // 지금 포커스된 칸의 글자를 모두 지우고 text 입력
    public static void TypeText(string text)
    {
        const ushort CTRL = 0x11, A = 0x41, BACK = 0x08;
        Key(CTRL, 0, 0); Key(A, 0, 0); Key(A, 0, KEYUP); Key(CTRL, 0, KEYUP);
        Key(BACK, 0, 0); Key(BACK, 0, KEYUP);
        foreach (char ch in text) { Key(0, ch, UNICODE); Key(0, ch, UNICODE | KEYUP); Thread.Sleep(5); }
    }

    public static void PressEnter() { Key(0x0D, 0, 0); Key(0x0D, 0, KEYUP); }

    public static bool InputSizesMatch => Marshal.SizeOf<KINPUT>() == Marshal.SizeOf<INPUT>(); // 자체 테스트용

    public static string WindowTitle(IntPtr hWnd)
    {
        var sb = new System.Text.StringBuilder(256);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);

    public static void UseDarkTitleBar(IntPtr hWnd) { int on = 1; DwmSetWindowAttribute(hWnd, 20, ref on, 4); } // DWMWA_USE_IMMERSIVE_DARK_MODE

    public static (int X, int Y) CursorPos() { GetCursorPos(out var p); return (p.X, p.Y); }

    // 모든 모니터를 합친 영역 (물리 픽셀)
    public static Int32Rect VirtualScreen => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

    // 화면 구역을 BGRA(위→아래) 버퍼로 캡처. buf 크기가 맞으면 재사용
    public static byte[] Capture(Int32Rect r, byte[]? buf = null)
    {
        int size = r.Width * r.Height * 4;
        if (buf == null || buf.Length != size) buf = new byte[size];
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, r.Width, r.Height);
        try
        {
            IntPtr old = SelectObject(mem, bmp);
            BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, 0x00CC0020); // SRCCOPY
            SelectObject(mem, old); // GetDIBits는 DC에서 빠진 비트맵이 필요
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = r.Width, biHeight = -r.Height, biPlanes = 1, biBitCount = 32 };
            GetDIBits(mem, bmp, 0, (uint)r.Height, buf, ref bi, 0);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
        return buf;
    }

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr dc, uint flags);

    // 창 내용을 직접 그려 받음 (위에 뭐가 덮여 있어도 됨). 화면 캡처와 비교하는 진단용. 창 전체(테두리 포함) 크기
    public static (byte[] Bgra, int W, int H)? CaptureWindow(IntPtr hWnd)
    {
        if (!GetWindowRect(hWnd, out var r)) return null;
        int w = r.R - r.L, h = r.B - r.T;
        if (w <= 0 || h <= 0) return null;
        var buf = new byte[w * h * 4];
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        try
        {
            IntPtr old = SelectObject(mem, bmp);
            bool ok = PrintWindow(hWnd, mem, 2); // PW_RENDERFULLCONTENT: 크롬처럼 GPU로 그리는 창도 받음
            SelectObject(mem, old);
            if (!ok) return null;
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            GetDIBits(mem, bmp, 0, (uint)h, buf, ref bi, 0);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
        return (buf, w, h);
    }

    public static BitmapSource ToBitmap(byte[] bgra, int w, int h) =>
        BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bgra, w * 4);

    const uint MOVE = 0x0001, DOWN = 0x0002, UP = 0x0004, VIRTUALDESK = 0x4000, ABSOLUTE = 0x8000;
    const int SettleMs = 2, HoldMs = 8; // 0으로 하면 이동→클릭이나 짧은 누름을 무시하는 프로그램이 있어서 최소한만 둠

    // 실제 마우스 커서를 옮겨서 누르고 뗌 (창에 메시지만 보내는 방식이 아님)
    public static void Click(int x, int y, bool restoreCursor)
    {
        GetCursorPos(out var back);
        MoveTo(x, y);
        Send(DOWN);
        Thread.Sleep(HoldMs);
        Send(UP);
        if (restoreCursor) MoveTo(back.X, back.Y);
    }

    // 실제 마우스 이동 입력을 보낸 뒤, 처리될 시간을 주고 SetCursorPos로 픽셀 위치를 정확히 맞춤
    static void MoveTo(int x, int y)
    {
        var vs = VirtualScreen;
        Send(MOVE | ABSOLUTE | VIRTUALDESK, (int)((x - vs.X + 0.5) * 65536.0 / vs.Width), (int)((y - vs.Y + 0.5) * 65536.0 / vs.Height));
        Thread.Sleep(SettleMs);
        SetCursorPos(x, y);
    }

    static void Send(uint flags, int dx = 0, int dy = 0, int data = 0) =>
        SendInput(1, [new INPUT { mi = new() { dx = dx, dy = dy, mouseData = (uint)data, dwFlags = flags } }], Marshal.SizeOf<INPUT>());

    // ---- 마우스 녹화(저수준 훅) / 재생 ----

    public const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205,
        WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208, WM_MOUSEWHEEL = 0x20A, WM_MOUSEHWHEEL = 0x20E;

    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // 사람이 한 마우스 입력마다 onEvent(메시지, x, y, 휠 양). 프로그램이 보낸 입력(재생 등)은 제외. UI 스레드에서 호출해야 함
    public static IDisposable HookMouse(Action<int, int, int, int> onEvent)
    {
        HookProc proc = (code, w, l) =>
        {
            if (code >= 0)
            {
                var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(l);
                if ((m.flags & 1) == 0) onEvent((int)w, m.pt.X, m.pt.Y, (short)(m.mouseData >> 16)); // LLMHF_INJECTED
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        };
        var h = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0); // WH_MOUSE_LL
        if (h == IntPtr.Zero) throw new InvalidOperationException("마우스 녹화를 시작할 수 없어요.");
        return new MouseHook(h, proc);
    }

    sealed class MouseHook(IntPtr h, HookProc proc) : IDisposable
    {
        public void Dispose() { UnhookWindowsHookEx(h); GC.KeepAlive(proc); } // 훅이 살아 있는 동안 콜백이 수거되지 않게
    }

    // 녹화한 입력 하나를 그대로 보냄 (그 위치로 이동하면서 버튼/휠)
    public static void ReplayMouse(int msg, int x, int y, int data)
    {
        var vs = VirtualScreen;
        uint button = msg switch
        {
            WM_LBUTTONDOWN => DOWN, WM_LBUTTONUP => UP, WM_RBUTTONDOWN => 0x0008, WM_RBUTTONUP => 0x0010,
            WM_MBUTTONDOWN => 0x0020, WM_MBUTTONUP => 0x0040, WM_MOUSEWHEEL => 0x0800, WM_MOUSEHWHEEL => 0x1000, _ => 0,
        };
        Send(MOVE | ABSOLUTE | VIRTUALDESK | button, (int)((x - vs.X + 0.5) * 65536.0 / vs.Width), (int)((y - vs.Y + 0.5) * 65536.0 / vs.Height),
            msg is WM_MOUSEWHEEL or WM_MOUSEHWHEEL ? data : 0);
    }
}
