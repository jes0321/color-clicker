using System.Runtime.InteropServices;

namespace ColorClicker;

// 화면 한 픽셀만 아주 자주 읽기: DC와 비트맵을 한 번만 만들어 두고 매번 1x1만 복사
sealed class PixelProbe : IDisposable
{
    public const int Tolerance = 20; // 채널 하나라도 이만큼 넘게 바뀌면 "바뀜" (글자 번짐 같은 작은 흔들림 무시)

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    readonly IntPtr screen, mem, bmp, old, bits;

    public PixelProbe()
    {
        screen = GetDC(IntPtr.Zero);
        mem = CreateCompatibleDC(screen);
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = 1, biHeight = 1, biPlanes = 1, biBitCount = 32 };
        bmp = CreateDIBSection(mem, ref bi, 0, out bits, IntPtr.Zero, 0);
        old = SelectObject(mem, bmp);
    }

    // 화면 좌표 (x, y)의 색, 0xRRGGBB
    public int Read(int x, int y)
    {
        BitBlt(mem, 0, 0, 1, 1, screen, x, y, 0x00CC0020); // SRCCOPY
        GdiFlush(); // 복사가 끝난 뒤에 메모리를 읽도록
        return Marshal.ReadInt32(bits) & 0xFFFFFF;
    }

    public static bool Changed(int a, int b) =>
        Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) > Tolerance
        || Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) > Tolerance
        || Math.Abs((a & 255) - (b & 255)) > Tolerance;

    public void Dispose()
    {
        SelectObject(mem, old);
        DeleteObject(bmp);
        DeleteDC(mem);
        ReleaseDC(IntPtr.Zero, screen);
    }
}
