# 지정 구역 안에서 지정 색을 찾아 클릭하는 프로그램 (설치 필요 없음, Windows PowerShell)
#
# 단축키 (마우스를 원하는 위치에 두고 누르기)
#   F6  : 구역 왼쪽 위 지정
#   F7  : 구역 오른쪽 아래 지정
#   F8  : 마우스 아래 색을 목표 색으로 지정
#   F9  : 시작 / 정지
#   F10 : 종료

# ---- 기본 설정 (F6~F8로 바꾼 값은 화면에 출력되니 여기 붙여넣으면 다음에도 유지됨) ----
$Left = 0; $Top = 0; $Right = 800; $Bottom = 600
$R = 255; $G = 0; $B = 0
$Tolerance = 10      # 채널별 허용 오차 (0 = 정확히 같은 색만)
$DelayMs   = 10      # 검색 간격(ms). 낮을수록 빠름
# ---------------------------------------------------------------------------------

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class ColorClicker {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    public static int[] CursorPos() { POINT p; GetCursorPos(out p); return new int[] { p.X, p.Y }; }

    public static void Click(int x, int y) {
        SetCursorPos(x, y);
        mouse_event(0x02, 0, 0, 0, UIntPtr.Zero); // left down
        mouse_event(0x04, 0, 0, 0, UIntPtr.Zero); // left up
    }

    // BGRA 버퍼에서 첫 번째로 일치하는 픽셀의 (x, y) 반환, 없으면 null
    public static int[] Find(byte[] buf, int stride, int w, int h, int r, int g, int b, int tol) {
        for (int y = 0; y < h; y++) {
            int row = y * stride;
            for (int x = 0; x < w; x++) {
                int i = row + x * 4;
                if (Math.Abs(buf[i + 2] - r) <= tol && Math.Abs(buf[i + 1] - g) <= tol && Math.Abs(buf[i] - b) <= tol)
                    return new int[] { x, y };
            }
        }
        return null;
    }

    static byte[] Grab(int left, int top, int w, int h, out int stride) {
        using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
            using (Graphics gr = Graphics.FromImage(bmp)) gr.CopyFromScreen(left, top, 0, 0, new Size(w, h));
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            stride = d.Stride;
            byte[] buf = new byte[stride * h];
            Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            bmp.UnlockBits(d);
            return buf;
        }
    }

    public static int[] FindOnScreen(int left, int top, int right, int bottom, int r, int g, int b, int tol) {
        int w = right - left, h = bottom - top, stride;
        byte[] buf = Grab(left, top, w, h, out stride);
        int[] p = Find(buf, stride, w, h, r, g, b, tol);
        return p == null ? null : new int[] { p[0] + left, p[1] + top };
    }

    public static int[] PixelAt(int x, int y) {
        int stride;
        byte[] buf = Grab(x, y, 1, 1, out stride);
        return new int[] { buf[2], buf[1], buf[0] };
    }
}
'@

[void][ColorClicker]::SetProcessDPIAware()  # 화면 배율(125% 등)에서도 좌표가 맞도록

function Pressed($vk) { ([ColorClicker]::GetAsyncKeyState($vk) -band 1) -ne 0 }  # 마지막 확인 이후 눌렸는지
function Show { Write-Host ("구역=({0},{1})-({2},{3})  색=RGB({4},{5},{6})  오차={7}" -f $Left,$Top,$Right,$Bottom,$R,$G,$B,$Tolerance) }

foreach ($k in 0x75..0x79) { [void](Pressed $k) }  # 시작 전 눌린 기록 비우기
Write-Host "F6/F7: 구역 지정  F8: 색 지정  F9: 시작/정지  F10: 종료"
Show
$running = $false

while ($true) {
    if (Pressed 0x79) { break }                                                          # F10
    if (Pressed 0x75) { $p = [ColorClicker]::CursorPos(); $Left = $p[0]; $Top = $p[1]; Show }      # F6
    if (Pressed 0x76) { $p = [ColorClicker]::CursorPos(); $Right = $p[0]; $Bottom = $p[1]; Show }  # F7
    if (Pressed 0x77) { $p = [ColorClicker]::CursorPos(); $c = [ColorClicker]::PixelAt($p[0], $p[1]); $R,$G,$B = $c; Show }  # F8
    if (Pressed 0x78) { $running = -not $running; Write-Host $(if ($running) { "▶ 시작" } else { "■ 정지" }) }  # F9

    if ($running) {
        if ($Right -le $Left -or $Bottom -le $Top) { Write-Host "구역이 잘못됨 (F6=왼쪽 위, F7=오른쪽 아래)"; $running = $false; continue }
        $hit = [ColorClicker]::FindOnScreen($Left, $Top, $Right, $Bottom, $R, $G, $B, $Tolerance)
        if ($hit) { [ColorClicker]::Click($hit[0], $hit[1]) }
    }
    Start-Sleep -Milliseconds $DelayMs
}
Write-Host "종료"
