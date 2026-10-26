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

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();

    public static int DoubleClickMs => (int)GetDoubleClickTime();

    // h가 target 자신이거나 target이 띄운 창(브라우저 기본 알림창 등)인지
    public static bool IsSameOrOwnedBy(IntPtr h, IntPtr target)
    {
        for (int i = 0; i < 5 && h != IntPtr.Zero; i++, h = GetWindow(h, 4)) // GW_OWNER
            if (h == target) return true;
        return false;
    }

    public static bool IsOwnWindow(IntPtr hWnd) { GetWindowThreadProcessId(hWnd, out uint pid); return pid == Environment.ProcessId; }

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

    static void Send(uint flags, int dx = 0, int dy = 0) =>
        SendInput(1, [new INPUT { mi = new() { dx = dx, dy = dy, dwFlags = flags } }], Marshal.SizeOf<INPUT>());
}
