using System.Diagnostics;
using System.Windows;

namespace ColorClicker;

public static class ColorMath
{
    // HSV 색상각 0~360 (회색이면 0)
    public static double Hue(int r, int g, int b)
    {
        int max = Math.Max(r, Math.Max(g, b)), c = max - Math.Min(r, Math.Min(g, b));
        if (c == 0) return 0;
        double h = max == r ? (g - b) / (double)c : max == g ? (b - r) / (double)c + 2 : (r - g) / (double)c + 4;
        return (h * 60 + 360) % 360;
    }

    public static int Chroma(int r, int g, int b) => Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));

    public static double HueDistance(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    public static (byte R, byte G, byte B) FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = (int)(h / 60) switch { 0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x), 3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x) };
        return ((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    public static string HueName(double h) => h switch
    {
        < 15 => "빨강", < 45 => "주황", < 70 => "노랑", < 160 => "초록", < 200 => "청록",
        < 250 => "파랑", < 290 => "보라", < 335 => "자주·분홍", _ => "빨강",
    };
}

// 한 구역에서 무엇을 찾을지 (record라서 창을 따라갈 때 with로 구역만 바꿔 씀)
public sealed record Detector
{
    public Int32Rect Region { get; init; }
    public int[] Colors { get; init; } = [];   // 0xRRGGBB
    public int Tolerance { get; init; }        // 지정 색과 채널별 허용 오차
    public bool HueEnabled { get; init; }      // 같은 계열(색상각) 색이면 일치
    public double Hue { get; init; }
    public double HueRange { get; init; } = 30; // ±도. 180이면 회색만 빼고 전부
    public int MinChroma { get; init; } = 40;   // 이보다 흐린(회색에 가까운) 색은 계열 판정에서 제외
    public int MinSize { get; init; } = 1;      // 이 크기의 정사각형이 전부 일치해야 인정 (글자 테두리 등 잡티 무시)
    public (int X, int Y)? Priority { get; init; } // 구역 기준 좌표. 있으면 여기서 가장 가까운 것을 고름
    public int MaxDistance { get; init; }          // 우선 지점에서 이 거리(px) 안에 있는 것만. 0이면 제한 없음

    public bool IsMatch(int r, int g, int b)
    {
        if (HueEnabled && ColorMath.Chroma(r, g, b) >= MinChroma
            && (HueRange >= 180 || ColorMath.HueDistance(ColorMath.Hue(r, g, b), Hue) <= HueRange))
            return true;
        foreach (int c in Colors)
            if (Math.Abs(r - (c >> 16 & 0xFF)) <= Tolerance && Math.Abs(g - (c >> 8 & 0xFF)) <= Tolerance && Math.Abs(b - (c & 0xFF)) <= Tolerance)
                return true;
        return false;
    }

    // BGRA 버퍼(구역 크기)에서 일치 영역을 찾아 그 가운데 (구역 기준 좌표). 없으면 null
    // 우선 지점이 없으면 처음 발견한 것, 있으면 우선 지점에서 가장 가까운 것
    public (int X, int Y)? Find(byte[] buf)
    {
        int w = Region.Width, h = Region.Height, s = Math.Max(1, MinSize);
        int bx = -1, by = -1;
        long best = Priority != null && MaxDistance > 0 ? Sq(MaxDistance) + 1 : long.MaxValue;
        for (int y = 0; y + s <= h; y++)
        {
            if (Priority is { } q && y + s / 2 > q.Y && Sq(y + s / 2 - q.Y) > best) break; // 이 아래 줄은 전부 더 멂
            for (int x = 0; x + s <= w; x++)
            {
                if (!Px(buf, w, x, y) || !Square(buf, w, x, y, s)) continue;
                if (Priority is not { } p) return Center(buf, x, y, s);
                long d = Sq(x + s / 2 - p.X) + Sq(y + s / 2 - p.Y);
                if (d < best) { best = d; bx = x; by = y; }
            }
        }
        return bx < 0 ? null : Center(buf, bx, by, s);
    }

    static long Sq(long v) => v * v;

    // 가로로 끝까지 늘려 가운데 열을 잡고, 그 열에서 세로로 늘려 가운데 행을 잡음
    (int X, int Y) Center(byte[] buf, int x, int y, int s)
    {
        int w = Region.Width, h = Region.Height, my = y + s / 2, x0 = x, x1 = x;
        while (x0 > 0 && Px(buf, w, x0 - 1, my)) x0--;
        while (x1 + 1 < w && Px(buf, w, x1 + 1, my)) x1++;
        int cx = (x0 + x1) / 2, y0 = my, y1 = my;
        while (y0 > 0 && Px(buf, w, cx, y0 - 1)) y0--;
        while (y1 + 1 < h && Px(buf, w, cx, y1 + 1)) y1++;
        return (cx, (y0 + y1) / 2);
    }

    bool Px(byte[] buf, int w, int x, int y)
    {
        int i = (y * w + x) * 4;
        return IsMatch(buf[i + 2], buf[i + 1], buf[i]);
    }

    bool Square(byte[] buf, int w, int x, int y, int s)
    {
        for (int j = 0; j < s; j++)
            for (int i = 0; i < s; i++)
                if (!Px(buf, w, x + i, y + j)) return false;
        return true;
    }
}

// Keyword가 있으면 F8 때 못 찾은 버튼 (비활성이라 흐린 글자 등) → 실행 중에 그 글자를 찾아서 클릭
public sealed record Step(int X, int Y, int DelayMs, string? Keyword = null);

// 팝업 감지 결과: 누를 위치(못 찾았으면 null)와 어떻게 찾았는지
// Again: 지난번 클릭 뒤 평소 화면으로 한 번도 안 돌아오고 계속 떠 있는 팝업 / Stuck: 여러 번 눌러도 안 닫힘
public sealed record PopupHit((int X, int Y)? Click, string How, string Timing = "", bool Stuck = false, bool Again = false);

// 오류 팝업 감시: 떠 있으면 PopupHit, 없으면 null
public interface IPopupWatch
{
    PopupHit? Check();
}

// 팝업 버튼 색으로 찾아서 그 버튼을 클릭
public sealed class ColorWatch(Detector d) : IPopupWatch
{
    byte[]? buf;

    public PopupHit? Check()
    {
        buf = Native.Capture(d.Region, buf);
        return d.Find(buf) is { } p ? new PopupHit((d.Region.X + p.X, d.Region.Y + p.Y), "버튼 색") : null;
    }
}

// 처음 화면을 기준으로 기억했다가 구역이 크게 바뀌면(팝업이 뜨면), 바뀐 부분에서 버튼 글자를 읽어 클릭
public sealed class ChangeWatch : IPopupWatch
{
    const int PixelThreshold = 40; // 채널 차이가 이보다 커야 바뀐 픽셀 (화면 미세 노이즈 무시)
    const int MaxHitsInRow = 3;    // 닫아도 계속 바뀐 상태면 페이지 자체가 바뀐 것으로 보고 기준을 갱신
    const int Pad = 8;             // 바뀐 부분 둘레를 조금 넓혀서 글자가 잘리지 않게
    const int SettleMs = 60;       // 팝업이 다 그려질 때까지 잠깐 기다렸다가 글자 인식
    const int ReadTries = 4, ReadRetryMs = 120;

    byte[]? baseline, buf;
    int hitsInRow;

    public Int32Rect Region { get; init; }
    public string[] Keywords { get; init; } = [];      // 누를 버튼 글자 (앞이 우선)
    public string[] ErrorWords { get; init; } = [];    // 있으면, 이 문구가 보일 때만 오류 팝업으로 봄
    public (int X, int Y)? ClickPoint { get; init; }   // 버튼 글자를 못 찾았을 때 누를 위치 (선택)
    public bool CloseX { get; init; }                  // 그래도 없으면 팝업 오른쪽 위 X 누르기
    public double MinChangedRatio { get; init; } = 0.05;
    public bool DimPopupButton { get; init; }          // 단순 모드: 글자는 안 읽고, 팝업 모양(어둡게 덮기/상자/알림창)만 보고 그 안 버튼(확인)을 바로 누름

    const int QuickSettleMs = 40; // 단순 모드: 팝업이 아직 그려지는 중이면 이만큼 뒤 한 번 더 봄
    const int StuckAfter = 5;     // 단순 모드: 같은 팝업을 이만큼 눌러도 안 닫히면 멈춤
    const int MinPopupPixels = 3000; // 단순 모드: 이만큼 바뀌면 팝업인지 확인 (좌석 몇 개 바뀌는 건 안 넘음)
    const int LowThreshold = 15;  // 단순 모드: 연회색 페이지 위 하얀 팝업처럼 작은 색 차이도 바뀐 것으로 봄
    const int Sample = 2;         // 팝업 확인·찾기는 가로세로 2칸에 한 번 (3 이상은 흰 바탕 위 팝업의 1px 테두리를 놓쳐 상자가 조각남)

    public PopupHit? Check()
    {
        buf = Native.Capture(Region, buf);
        if (Evaluate(buf) is null) return null;
        if (DimPopupButton) return QuickCheck();

        // 팝업이 다 그려질 때까지 잠깐 기다리고, 못 읽으면 몇 번 더 읽어 봄. 걸린 시간은 기록에 남김
        var sw = Stopwatch.StartNew();
        int reads = 0;
        PopupHit Hit((int X, int Y)? click, string how) => new(click, how, $"감지→판단 {sw.ElapsedMilliseconds}ms · 글자 읽기 {reads}번");
        bool needText = Keywords.Length > 0 || ErrorWords.Length > 0, isError = ErrorWords.Length == 0;
        Int32Rect popupBox = Int32Rect.Empty;
        for (int i = 0; i < (needText ? ReadTries : 1); i++)
        {
            Thread.Sleep(i == 0 ? SettleMs : ReadRetryMs);
            buf = Native.Capture(Region, buf);
            var (_, b) = Changed(baseline!, buf, Region.Width);
            if (b.IsEmpty) return null; // 그새 사라짐
            b = PopupBox(baseline!, buf, Region.Width, b);
            popupBox = b;
            if (!needText) break;
            var box = new Int32Rect(Math.Max(0, b.X - Pad), Math.Max(0, b.Y - Pad), 0, 0);
            box.Width = Math.Min(Region.Width, b.X + b.Width + Pad) - box.X;
            box.Height = Math.Min(Region.Height, b.Y + b.Height + Pad) - box.Y;
            reads++;
            if (TextFinder.Read(buf, Region.Width, box) is not { } lines) continue;
            if (!isError && !TextFinder.ContainsAny(lines, ErrorWords)) continue; // 아직 덜 그려졌을 수도 있으니 다시 읽음
            isError = true;
            if (TextFinder.Pick(lines, Keywords) is { } t) return Hit((Region.X + (int)t.X, Region.Y + (int)t.Y), "버튼 글자");
        }

        if (!isError)
        {
            // 오류 문구가 끝내 없으면 팝업이 아니라 정상적인 화면 변화(성공 화면 등) → 건드리지 않고 지금 화면을 새 기준으로
            baseline = (byte[])buf!.Clone();
            hitsInRow = 0;
            return null;
        }
        if (ClickPoint is { } c) return Hit(c, "지정한 위치");
        if (CloseX && FindCloseX(buf!, Region.Width, popupBox) is { } x) return Hit((Region.X + x.X, Region.Y + x.Y), "X 버튼");
        return Hit(null, "버튼을 못 찾음");
    }

    // 단순 모드: 글자는 안 읽고 모양만 봄
    //   ① 화면이 어둡게 덮였으면 팝업 → 팝업 상자 안 버튼 (못 찾으면 상자 아래쪽 가운데)
    //   ② 덮개 없이 상자가 새로 뜸(상자만 뜨는 팝업, 브라우저 알림창) → 그 상자 안에 버튼이 있을 때만 팝업
    // 둘 다 아니면 정상적인 화면 변화(버튼 활성화, 다음 페이지 등)로 보고 지금 화면을 새 기준으로
    PopupHit? QuickCheck()
    {
        var sw = Stopwatch.StartNew();
        // 팝업을 계속 찾는데(사이에 평소 화면이 한 번도 없이) 5번을 넘으면 안 닫히는 것
        PopupHit Hit((int X, int Y) p, string how) => new((Region.X + p.X, Region.Y + p.Y), how, $"감지→판단 {sw.ElapsedMilliseconds}ms", hitsInRow > StuckAfter, hitsInRow > 1);
        // 기다리지 않고 바로 봄 (글자 변화, 버튼 활성화 같은 평범한 변화 때마다 기다리면 좌석 클릭이 늦어짐).
        // 상자는 있는데 버튼이 아직 안 보이면 그려지는 중일 수 있어 잠깐 뒤 한 번 더 봄
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(QuickSettleMs);
                buf = Native.Capture(Region, buf);
                if (!BigChange(baseline!, buf, Region.Width)) return null; // 그새 사라짐
            }
            var (box, dimmed) = PopupBoxDim(baseline!, buf!, Region.Width, new Int32Rect(0, 0, Region.Width, Region.Height));
            if (dimmed)
                return FindButtonBlob(buf!, Region.Width, box) is { } b
                    ? Hit(b, "어둡게 덮는 팝업의 버튼")
                    : Hit((box.X + box.Width / 2, box.Y + box.Height * 85 / 100), "어둡게 덮는 팝업 아래쪽");
            if (CompactChange(baseline!, buf!, Region.Width, Region.Height) is not { } c) break; // 팝업 같은 상자가 없음
            if (FindButtonBlob(buf!, Region.Width, c) is { } cb) return Hit(cb, "팝업 상자의 버튼");
        }
        baseline = (byte[])buf!.Clone();
        hitsInRow = 0;
        return null;
    }

    // 덮개 없이 뜬 팝업 찾기: 바뀐 픽셀을 12px 칸으로 묶어, 가장 크게 이어진 칸 덩어리를 상자로 봄.
    // 좌석 색 변화처럼 흩어진 작은 변화나 한 줄짜리 글자 변화는 크기가 작아서 빠짐. 상자 같지 않으면 null
    public static Int32Rect? CompactChange(byte[] a, byte[] b, int width, int height)
    {
        // 작은 색 차이도 바뀐 것으로 봐야 하얀 팝업 안쪽까지 한 덩어리로 잡힘 (글자와 버튼만 따로 잡히지 않게)
        if (LargestCluster(width, height, (x, y) => DiffersBy(a, b, (y * width + x) * 4, LowThreshold)) is not { } c) return null;
        var r = c.Box;
        if (r.Width < 100 || r.Height < 50 || r.Width > width * 0.75 || r.Height > height * 0.75 || c.Density < 0.25) return null;
        return r;
    }

    // 고른 픽셀들을 12px 칸으로 묶고, 2칸(24px) 이내로 붙은 칸끼리 한 덩어리로 봐서 가장 큰 덩어리의 사각형.
    // 흰 팝업이 흰 바탕 위에 뜨면 팝업 안쪽은 안 바뀌어 글자·버튼·테두리만 바뀌므로, 그 사이 빈틈을 이어 주려고 2칸까지 붙임.
    // 멀리 떨어진 다른 변화(위쪽 글자, 다른 좌석)는 다른 덩어리라 빠짐
    static (Int32Rect Box, double Density)? LargestCluster(int width, int height, Func<int, int, bool> selected)
    {
        const int Cell = 12, Reach = 2, MinHits = 2; // 칸마다 건너뛰며 본 36점 중 2점 이상 바뀌면 바뀐 칸
        int cw = (width + Cell - 1) / Cell, ch = (height + Cell - 1) / Cell;
        var cnt = new int[cw * ch];
        for (int py = 0; py < height; py += Sample)
            for (int px = 0; px < width; px += Sample)
                if (selected(px, py)) cnt[py / Cell * cw + px / Cell]++;

        var seen = new bool[cw * ch];
        var queue = new int[cw * ch];
        int bestN = 0, bx0 = 0, by0 = 0, bx1 = 0, by1 = 0;
        for (int s = 0; s < cnt.Length; s++)
        {
            if (seen[s] || cnt[s] < MinHits) continue;
            int head = 0, tail = 0, n = 0, x0 = cw, y0 = ch, x1 = -1, y1 = -1;
            seen[s] = true; queue[tail++] = s;
            while (head < tail)
            {
                int q = queue[head++], qx = q % cw, qy = q / cw;
                n++; x0 = Math.Min(x0, qx); x1 = Math.Max(x1, qx); y0 = Math.Min(y0, qy); y1 = Math.Max(y1, qy);
                for (int dy = -Reach; dy <= Reach; dy++)
                    for (int dx = -Reach; dx <= Reach; dx++)
                    {
                        int nx = qx + dx, ny = qy + dy, r = ny * cw + nx;
                        if (nx < 0 || ny < 0 || nx >= cw || ny >= ch || seen[r] || cnt[r] < MinHits) continue;
                        seen[r] = true; queue[tail++] = r;
                    }
            }
            if (n > bestN) { bestN = n; bx0 = x0; by0 = y0; bx1 = x1; by1 = y1; }
        }
        if (bestN == 0) return null;
        int x = bx0 * Cell, y = by0 * Cell;
        var box = new Int32Rect(x, y, Math.Min((bx1 - bx0 + 1) * Cell, width - x), Math.Min((by1 - by0 + 1) * Cell, height - y));
        return (box, bestN / (double)((bx1 - bx0 + 1) * (by1 - by0 + 1)));
    }

    // 팝업 상자 안에서 버튼 찾기: 상자 아래쪽 65%에서 배경과 다른 색으로 꽉 칠해진 덩어리(가로로 긴 버튼, 작은 버튼 모두) 중 가장 아래쪽.
    // 글자 획처럼 가늘거나 성긴 것, 상자 테두리처럼 상자 전체를 감싸는 것은 빠짐.
    // 상자 자체가 버튼이면(좌석 선택 후 진해진 '선택 완료' 등) 팝업이 아니므로 null
    public static (int X, int Y)? FindButtonBlob(byte[] bgra, int width, Int32Rect box)
    {
        int I(int x, int y) => (y * width + x) * 4;
        // 팝업 배경색 = 상자 안에서 가장 흔한 색 (채널을 16단계로 묶어 셈)
        var counts = new Dictionary<int, (int N, int Index)>();
        for (int y = box.Y; y < box.Y + box.Height; y += 2)
            for (int x = box.X; x < box.X + box.Width; x += 2)
            {
                int i = I(x, y), key = bgra[i] >> 4 | bgra[i + 1] >> 4 << 4 | bgra[i + 2] >> 4 << 8;
                counts[key] = counts.TryGetValue(key, out var v) ? (v.N + 1, v.Index) : (1, i);
            }
        int bg = counts.Values.MaxBy(v => v.N).Index;
        int top = box.Y + box.Height * 35 / 100, rw = box.Width, rh = box.Y + box.Height - top;
        if (rw <= 0 || rh <= 0) return null;
        bool Ink(int x, int y)
        {
            int i = I(x, y);
            return Math.Abs(bgra[i] - bgra[bg]) > 50 || Math.Abs(bgra[i + 1] - bgra[bg + 1]) > 50 || Math.Abs(bgra[i + 2] - bgra[bg + 2]) > 50;
        }

        var seen = new bool[rw * rh];
        var queue = new int[rw * rh];
        (int X, int Y)? best = null;
        int bestBottom = -1, bestArea = 0;
        for (int s = 0; s < seen.Length; s++)
        {
            if (seen[s] || !Ink(box.X + s % rw, top + s / rw)) continue;
            int head = 0, tail = 0, n = 0, x0 = rw, y0 = rh, x1 = -1, y1 = -1;
            seen[s] = true; queue[tail++] = s;
            while (head < tail)
            {
                int q = queue[head++], qx = q % rw, qy = q / rw;
                n++; x0 = Math.Min(x0, qx); x1 = Math.Max(x1, qx); y0 = Math.Min(y0, qy); y1 = Math.Max(y1, qy);
                if (qx > 0) Add(q - 1, qx - 1, qy);
                if (qx + 1 < rw) Add(q + 1, qx + 1, qy);
                if (qy > 0) Add(q - rw, qx, qy - 1);
                if (qy + 1 < rh) Add(q + rw, qx, qy + 1);
            }
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1, area = bw * bh;
            // 버튼 = 어느 정도 크고 꽉 찬 덩어리. 상자를 거의 다 채우면 버튼이 아니라 팝업 자체(배경을 잘못 잡은 경우)
            bool button = bw >= 30 && bh >= 16 && n >= area * 0.55
                && area <= box.Width * box.Height / 2 && box.Height >= bh * 1.8 && bw < box.Width * 0.97;
            if (button && (y1 > bestBottom || (y1 == bestBottom && area > bestArea)))
            {
                bestBottom = y1; bestArea = area;
                best = (box.X + (x0 + x1) / 2, top + (y0 + y1) / 2);
            }

            void Add(int r, int ax, int ay)
            {
                if (seen[r] || !Ink(box.X + ax, top + ay)) return;
                seen[r] = true; queue[tail++] = r;
            }
        }
        return best;
    }

    // 팝업 상자 오른쪽 위 구석에서 X 아이콘 찾기: 구석 배경색과 다른 픽셀 중 맨 오른쪽 덩어리의 가운데.
    // 테두리처럼 구석을 가로/세로로 거의 다 차지하는 선은 건너뜀. 못 찾으면 null
    public static (int X, int Y)? FindCloseX(byte[] bgra, int width, Int32Rect box)
    {
        int size = Math.Min(100, Math.Min(box.Width / 3, box.Height / 2));
        if (size < 8) return null;
        int ox = box.X + box.Width - size, oy = box.Y;
        int I(int x, int y) => ((oy + y) * width + ox + x) * 4;

        // 배경색 = 구석에서 가장 흔한 색 (채널을 16단계로 묶어 셈)
        var counts = new Dictionary<int, (int N, int Index)>();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = I(x, y), key = bgra[i] >> 4 | bgra[i + 1] >> 4 << 4 | bgra[i + 2] >> 4 << 8;
                counts[key] = counts.TryGetValue(key, out var v) ? (v.N + 1, v.Index) : (1, i);
            }
        int bg = counts.Values.MaxBy(v => v.N).Index;
        bool Ink(int x, int y)
        {
            int i = I(x, y);
            return Math.Abs(bgra[i] - bgra[bg]) > 60 || Math.Abs(bgra[i + 1] - bgra[bg + 1]) > 60 || Math.Abs(bgra[i + 2] - bgra[bg + 2]) > 60;
        }

        var col = new int[size]; var row = new int[size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (Ink(x, y)) { col[x]++; row[y]++; }
        bool Border(int n) => n > size * 0.8;
        bool Mark(int x, int y) => !Border(col[x]) && !Border(row[y]) && Ink(x, y);

        // 맨 오른쪽에서 잉크가 있는 열을 찾고, 왼쪽으로 붙어 있는 열(빈칸 2줄까지 허용)을 덩어리로 묶음
        int c1 = -1;
        for (int x = size - 1; x >= 0 && c1 < 0; x--)
            for (int y = 0; y < size; y++) if (Mark(x, y)) { c1 = x; break; }
        if (c1 < 0) return null;
        int c0 = c1, gap = 0;
        for (int x = c1 - 1; x >= 0 && gap <= 2; x--)
        {
            bool any = false;
            for (int y = 0; y < size && !any; y++) any = Mark(x, y);
            if (any) { c0 = x; gap = 0; } else gap++;
        }
        // 그 열들에서 위쪽부터 이어진 줄들
        int r0 = -1, r1 = -1; gap = 0;
        for (int y = 0; y < size; y++)
        {
            bool any = false;
            for (int x = c0; x <= c1 && !any; x++) any = Mark(x, y);
            if (any) { if (r0 < 0) r0 = y; r1 = y; gap = 0; }
            else if (r0 >= 0 && ++gap > 2) break;
        }
        return (ox + (c0 + c1) / 2, oy + (r0 + r1) / 2);
    }

    // 기준과 크게 다르면 바뀐 부분을 감싸는 사각형 (구역 기준), 아니면 null
    public Int32Rect? Evaluate(byte[] frame)
    {
        if (baseline == null) { baseline = (byte[])frame.Clone(); return null; }
        if (DimPopupButton)
        {
            // 단순 모드: 창 크기와 상관없이 팝업 하나(덮개 없는 작은 상자 포함)면 넘도록 픽셀 개수로 봄. 팝업인지는 QuickCheck가 모양으로 판단
            if (!BigChange(baseline, frame, Region.Width)) { hitsInRow = 0; return null; }
            hitsInRow++;
            return new Int32Rect(0, 0, Region.Width, Region.Height);
        }
        var (count, box) = Changed(baseline, frame, Region.Width);
        if (count < MinChangedRatio * (frame.Length / 4)) { hitsInRow = 0; return null; }
        if (++hitsInRow > MaxHitsInRow) { baseline = (byte[])frame.Clone(); hitsInRow = 0; return null; }
        return box;
    }

    // 팝업이 뜨면서 화면 전체가 어둡게 덮이면 "바뀐 부분 = 화면 전체"가 됨.
    // 어두워진 픽셀은 원래 밝기에서 거의 같은 비율로 어두워지므로, 그 비율과 다르게 바뀐 픽셀(하얀 팝업, 글자, 버튼)만 모아 진짜 팝업 상자를 찾음.
    // 덮개가 없으면(바뀐 픽셀 대부분이 같은 비율로 어두워진 게 아니면) 원래 사각형 그대로
    public static Int32Rect PopupBox(byte[] a, byte[] b, int width, Int32Rect changedBox) => PopupBoxDim(a, b, width, changedBox).Box;

    // 위와 같고, 화면을 어둡게 덮는 팝업이었는지(dimmed)도 함께 반환
    public static (Int32Rect Box, bool Dimmed) PopupBoxDim(byte[] a, byte[] b, int width, Int32Rect changedBox)
    {
        static int Luma(byte[] p, int i) => (p[i + 2] * 299 + p[i + 1] * 587 + p[i] * 114) / 1000;
        int height = a.Length / 4 / width;
        var hist = new int[41]; // 밝기 비율 0.00~2.00을 0.05 단위로
        int changed = 0;
        for (int y = 0; y < height; y += Sample) // 팝업은 수만 픽셀이라 가로세로 한 칸씩 건너뛰어 봐도 충분 (4배 빠름)
            for (int x = 0; x < width; x += Sample)
            {
                int i = (y * width + x) * 4;
                if (!Differs(a, b, i)) continue;
                changed++;
                hist[Math.Min(40, (int)((Luma(b, i) + 1.0) / (Luma(a, i) + 1.0) / 0.05))]++;
            }
        int mode = Array.IndexOf(hist, hist.Max());
        double dim = mode * 0.05 + 0.025;
        if (changed == 0 || dim > 0.9 || hist[mode] + (mode > 0 ? hist[mode - 1] : 0) + (mode < 40 ? hist[mode + 1] : 0) < changed / 2)
            return (changedBox, false); // 화면을 어둡게 덮는 팝업이 아님

        // 덮개 비율과 다르게 바뀐 픽셀 중 가장 크게 뭉친 덩어리 = 팝업.
        // (전부를 감싸면 같은 순간 바뀐 다른 곳까지 들어가 상자가 너무 커지고, 그러면 하얀 팝업 전체를 버튼으로 착각함)
        // 덮개가 씌워진 범위(= 웹페이지 화면). 브라우저 주소창·탭처럼 덮개 밖은 안 바뀌므로 여기서 빠짐
        int ox0 = int.MaxValue, oy0 = int.MaxValue, ox1 = -1, oy1 = -1;
        for (int y = 0; y < height; y += Sample)
            for (int x = 0; x < width; x += Sample)
            {
                int i = (y * width + x) * 4;
                if (!Differs(a, b, i) || Math.Abs((Luma(b, i) + 1.0) / (Luma(a, i) + 1.0) - dim) >= 0.15) continue;
                ox0 = Math.Min(ox0, x); ox1 = Math.Max(ox1, x); oy0 = Math.Min(oy0, y); oy1 = Math.Max(oy1, y);
            }

        // 덮개 범위 안에서, 덮개가 씌워졌다면 어두워졌어야 할 밝기와 다르면 팝업이 그 위를 덮은 것
        // (하얀 팝업이 연한 페이지 위에 뜨면 원래 색과는 거의 같아도, 어두워지지 않았으므로 팝업으로 잡힘)
        bool PopupPixel(int x, int y)
        {
            int i = (y * width + x) * 4;
            return x >= ox0 && x <= ox1 && y >= oy0 && y <= oy1 && Math.Abs(Luma(b, i) - Luma(a, i) * dim) > 30;
        }
        return (LargestCluster(width, height, PopupPixel) is { } c ? c.Box : changedBox, true);
    }

    static bool Differs(byte[] a, byte[] b, int i) => DiffersBy(a, b, i, PixelThreshold);

    // 팝업이 떴을 만큼 바뀌었는지: 가로세로 Sample칸에 한 번씩 작은 차이까지 세서, 실제 픽셀 수로 환산해 비교
    static bool BigChange(byte[] a, byte[] b, int width)
    {
        int n = 0, height = a.Length / 4 / width, need = MinPopupPixels / (Sample * Sample);
        for (int y = 0; y < height; y += Sample)
            for (int x = 0; x < width; x += Sample)
                if (DiffersBy(a, b, (y * width + x) * 4, LowThreshold) && ++n >= need) return true; // 넘으면 바로 그만 셈
        return false;
    }

    static bool DiffersBy(byte[] a, byte[] b, int i, int t) =>
        Math.Abs(a[i] - b[i]) > t || Math.Abs(a[i + 1] - b[i + 1]) > t || Math.Abs(a[i + 2] - b[i + 2]) > t;

    public static (int Count, Int32Rect Box) Changed(byte[] a, byte[] b, int width)
    {
        int n = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int i = 0; i < a.Length; i += 4)
            if (Math.Abs(a[i] - b[i]) > PixelThreshold || Math.Abs(a[i + 1] - b[i + 1]) > PixelThreshold || Math.Abs(a[i + 2] - b[i + 2]) > PixelThreshold)
            {
                n++;
                int p = i / 4, x = p % width, y = p / width;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            }
        return (n, n == 0 ? Int32Rect.Empty : new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
    }
}

public sealed class RunConfig
{
    public required Detector Target { get; init; }
    public IntPtr Window { get; init; }               // 이 창이 아닌 곳은 클릭하지 않음 (0이면 확인 안 함)
    public bool TrackWindow { get; init; }             // 커서 기준 모드: 매번 창 위치에서 구역을 다시 계산 (창을 옮겨도 따라감)
    public Int32Rect Area { get; init; }               // 커서 기준 모드: 자동 감지한 영역 (창 왼쪽 위 기준)
    public (int X, int Y) Anchor { get; init; }        // 커서 기준 모드: 커서 위치 (창 왼쪽 위 기준), 여기서 가까운 것부터
    public Func<string, (int X, int Y)?>? FindText { get; init; } // 창에서 버튼 글자 찾기 (창 왼쪽 위 기준 좌표)
    public IPopupWatch? Popup { get; init; }
    public Step[] PreSteps { get; init; } = []; // 매 검색 전: 클릭 후 DelayMs 대기 (새로고침 등). TrackWindow면 창 기준 좌표
    public Step[] Steps { get; init; } = [];    // 목표 클릭 후: DelayMs 대기 후 클릭. TrackWindow면 창 기준 좌표
    public int IntervalMs { get; init; } = 10;
    public int VerifyMs { get; init; }
    public bool RestoreCursor { get; init; }
    public bool StopOnSuccess { get; init; }
    public int WatchMinutes { get; init; } // 0이면 끔. 이 간격마다 감시 화면이 시작 때와 크게 달라졌는지 점검
}

public sealed record Stats(long Clicks, long Popups, long Successes, long Refreshes, double ScanMs);

public sealed class Engine
{
    const int PopupCooldownMs = 100; // 팝업이 사라지는 도중에 또 눌러서 그 밑을 클릭하지 않도록
    const int NoButtonWaitMs = 1000; // 여러 번 읽어도 버튼을 못 찾았으면 잠시 뒤 다시 시도
    const double WatchChangedRatio = 0.3; // 감시 화면이 이만큼 넘게 바뀌면 경고 (좌석 몇 칸 바뀌는 정도는 무시)

    volatile bool running;
    CancellationTokenSource? cts;
    long clicks, popups, successes, refreshes;
    double scanMs;
    byte[]? targetBuf, startShot;
    readonly Stopwatch watchClock = new(), blockedClock = new();
    readonly Dictionary<string, (int X, int Y)> foundSteps = new(); // 실행 중에 찾은 버튼 위치 (창 기준)
    bool stepPopup, stopRequested; // 후속 버튼을 기다리다 팝업을 만났는지 / 멈춰야 하는지
    (int X, int Y)? lastPopupClick;                 // 마지막으로 누른 팝업 버튼 자리
    readonly Stopwatch popupClock = new();          // 그 뒤 지난 시간
    const int FindTextMs = 2000; // F8 때 못 찾은 버튼이 나타나길 기다리는 최대 시간

    public bool Running => running;
    public Stats Latest { get; private set; } = new(0, 0, 0, 0, 0);
    public string? Error { get; private set; }
    public event Action<int, int>? Succeeded;     // 작업 스레드에서 호출됨
    public event Action<PopupHit>? PopupDetected; // 작업 스레드에서 호출됨
    public event Action<string>? Problem;         // 작업 스레드에서 호출됨 (화면 이상, 오류로 멈춤)

    public void Start(RunConfig c)
    {
        if (running) return;
        running = true;
        Error = null;
        clicks = popups = successes = refreshes = 0;
        Latest = new(0, 0, 0, 0, 0);
        startShot = null;
        blockedClock.Reset();
        foundSteps.Clear();
        stopRequested = false;
        lastPopupClick = null;
        var token = (cts = new CancellationTokenSource()).Token;
        new Thread(() => Loop(c, token)) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
    }

    public void Stop() => cts?.Cancel();

    void Loop(RunConfig c, CancellationToken t)
    {
        Native.timeBeginPeriod(1); // 대기 해상도를 기본 ~15.6ms에서 1ms로
        try
        {
            while (!t.IsCancellationRequested)
            {
                if (CurrentTarget(c) is not { } target)
                {
                    Problem?.Invoke("검색하던 창이 닫혔거나 최소화돼서 멈췄어요.");
                    break;
                }
                if (c.Popup?.Check() is { } ph)
                {
                    // 오류 팝업이 떠 있으면 먼저 닫기
                    if (HandlePopup(ph, c, t)) break;
                }
                else if (!RunPreSteps(c, t)) break;
                else if (Scan(target, ref targetBuf) is { } hit && Click(c, hit.X, hit.Y))
                {
                    clicks++;
                    bool popupShown = false;
                    foreach (var s in c.Steps)
                    {
                        if (t.WaitHandle.WaitOne(s.DelayMs)) break;
                        // 누르기 직전에 오류 팝업 확인: 떠 있으면 후속 동작은 멈추고, 닫은 뒤 다시 검색으로
                        if (c.Popup?.Check() is { } ph2) { HandlePopup(ph2, c, t); popupShown = true; break; }
                        stepPopup = false;
                        if (StepPos(c, s, t) is not { } sp) { popupShown = stepPopup; break; }
                        Click(c, sp.X, sp.Y);
                    }
                    if (stopRequested) break;
                    if (!popupShown && !t.IsCancellationRequested && Verify(c, t))
                    {
                        successes++;
                        Publish();
                        Succeeded?.Invoke(hit.X, hit.Y);
                        if (c.StopOnSuccess) break;
                    }
                }
                Watch(c, target);
                Publish();
                if (t.WaitHandle.WaitOne(c.IntervalMs)) break;
            }
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Problem?.Invoke("오류로 멈췄어요: " + ex.Message);
        }
        finally
        {
            Publish();
            Native.timeEndPeriod(1);
            running = false;
        }
    }

    // 확인 시간 안에 오류 팝업이 뜨면 닫고 실패, 안 뜨면 성공
    bool Verify(RunConfig c, CancellationToken t)
    {
        if (c.Popup == null) return true;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < c.VerifyMs)
        {
            if (c.Popup.Check() is { } ph)
            {
                HandlePopup(ph, c, t);
                return false;
            }
            if (t.WaitHandle.WaitOne(c.IntervalMs)) return false;
        }
        return true;
    }

    // 정기 점검: 감시 화면이 시작할 때와 크게 달라졌으면 경고 (로그아웃, 페이지 이동, 세션 만료 등)
    void Watch(RunConfig c, Detector target)
    {
        if (c.WatchMinutes <= 0 || targetBuf == null) return;
        if (startShot == null) { startShot = (byte[])targetBuf.Clone(); watchClock.Restart(); return; }
        if (watchClock.Elapsed.TotalMinutes < c.WatchMinutes) return;
        watchClock.Restart();
        double ratio = startShot.Length != targetBuf.Length ? 1 // 창 크기가 바뀜
            : ChangeWatch.Changed(startShot, targetBuf, target.Region.Width).Count / (double)(targetBuf.Length / 4);
        if (ratio >= WatchChangedRatio) Problem?.Invoke($"감시 화면이 시작할 때와 많이 달라졌어요 ({ratio:P0} 바뀜). 화면을 확인해 주세요.");
    }

    // 커서 기준 모드면 창의 지금 위치에서 구역을 다시 계산 (창을 옮겨도 따라감). 창이 사라졌으면 null
    Detector? CurrentTarget(RunConfig c)
    {
        if (!c.TrackWindow) return c.Target;
        if (!Native.IsWindow(c.Window) || Native.IsIconic(c.Window)) return null;
        var win = Native.WindowBounds(c.Window);
        int ax = win.X + c.Anchor.X, ay = win.Y + c.Anchor.Y;
        int x0 = Math.Max(win.X, win.X + c.Area.X), y0 = Math.Max(win.Y, win.Y + c.Area.Y);
        int x1 = Math.Min(win.X + win.Width, win.X + c.Area.X + c.Area.Width), y1 = Math.Min(win.Y + win.Height, win.Y + c.Area.Y + c.Area.Height);
        var vs = Native.VirtualScreen; // 화면 밖으로 나간 부분은 캡처할 수 없음
        x0 = Math.Max(x0, vs.X); y0 = Math.Max(y0, vs.Y); x1 = Math.Min(x1, vs.X + vs.Width); y1 = Math.Min(y1, vs.Y + vs.Height);
        if (x1 - x0 < 1 || y1 - y0 < 1) return null;
        return c.Target with { Region = new Int32Rect(x0, y0, x1 - x0, y1 - y0), Priority = (ax - x0, ay - y0) };
    }

    // 커서 버전에서는 단계 좌표가 창 왼쪽 위 기준이라 창의 지금 위치를 더함 (창을 옮겨도 따라감).
    // F8 때 못 찾은 버튼은 지금 창 글자를 읽어 찾고 기억해 둠 (다음부터는 바로 클릭). 끝내 못 찾으면 null
    (int X, int Y)? StepPos(RunConfig c, Step s, CancellationToken t)
    {
        int x = s.X, y = s.Y;
        if (s.Keyword is { } k)
        {
            if (!foundSteps.TryGetValue(k, out var p))
            {
                var sw = Stopwatch.StartNew();
                (int X, int Y)? f;
                while ((f = c.FindText?.Invoke(k)) == null)
                {
                    // 버튼을 기다리는 사이 팝업이 뜨면(좌석이 이미 팔림 등) 버튼은 안 나타나므로 팝업을 닫고 그만둠
                    if (c.Popup?.Check() is { } ph)
                    {
                        stepPopup = true;
                        if (HandlePopup(ph, c, t)) stopRequested = true;
                        return null;
                    }
                    if (sw.ElapsedMilliseconds > FindTextMs || t.WaitHandle.WaitOne(100))
                    {
                        Problem?.Invoke($"'{k}' 버튼을 화면에서 찾지 못해 건너뛰었어요.");
                        return null;
                    }
                }
                foundSteps[k] = p = f.Value;
            }
            (x, y) = p;
        }
        if (!c.TrackWindow) return (x, y);
        var win = Native.WindowBounds(c.Window);
        return (win.X + x, win.Y + y);
    }

    // 검색 창이 아닌 곳(다른 창이 덮고 있는 곳)은 클릭하지 않음. 클릭했으면 true
    bool Click(RunConfig c, int x, int y)
    {
        if (c.Window != IntPtr.Zero && !Native.IsSameOrOwnedBy(Native.RootWindowAt(x, y), c.Window))
        {
            if (!blockedClock.IsRunning || blockedClock.Elapsed.TotalSeconds > 30) // 같은 경고 반복 방지
            {
                blockedClock.Restart();
                Problem?.Invoke($"다른 창이 가리고 있어서 ({x}, {y}) 클릭을 건너뛰었어요.");
            }
            return false;
        }
        Native.Click(x, y, c.RestoreCursor);
        return true;
    }

    // 검색 전 동작: 순서대로 클릭하고 각각 대기 (화면이 새로 그려질 시간). 정지되면 false
    bool RunPreSteps(RunConfig c, CancellationToken t)
    {
        if (c.PreSteps.Length == 0) return true;
        foreach (var s in c.PreSteps)
        {
            if (StepPos(c, s, t) is { } sp) Click(c, sp.X, sp.Y);
            if (t.WaitHandle.WaitOne(s.DelayMs)) return false;
        }
        refreshes++;
        return true;
    }

    // 팝업 알림 후 버튼을 찾았으면 클릭, 잠깐 대기. 정지되면 true
    bool HandlePopup(PopupHit ph, RunConfig c, CancellationToken t)
    {
        if (ph.Stuck)
        {
            // 같은 팝업이 여러 번 눌러도 안 닫힘 → 엉뚱한 클릭을 계속하지 않고 멈춤
            Problem?.Invoke("팝업이 여러 번 눌러도 닫히지 않아서 멈췄어요. 화면을 확인해 주세요.");
            return true;
        }
        PopupDetected?.Invoke(ph);
        if (ph.Click is { } p)
        {
            // 방금 누른 팝업이 사라지지 않고 그대로면 더블클릭 간격이 지난 뒤 다시 누름.
            // 브라우저 기본 알림창은 뜨자마자 오거나 연달아 빨리 오는 클릭을 실수로 보고 무시하기 때문.
            // (닫혔다가 같은 자리에 새로 뜬 팝업은 기다리지 않고 바로 누름)
            if (ph.Again && lastPopupClick is { } last && Math.Abs(last.X - p.X) < 15 && Math.Abs(last.Y - p.Y) < 15)
            {
                int wait = Native.DoubleClickMs + 150 - (int)popupClock.ElapsedMilliseconds;
                if (wait > 0 && t.WaitHandle.WaitOne(wait)) return true;
            }
            if (Click(c, p.X, p.Y)) popups++;
            lastPopupClick = p;
            popupClock.Restart();
        }
        Publish();
        return t.WaitHandle.WaitOne(ph.Click == null ? NoButtonWaitMs : PopupCooldownMs);
    }

    // 찾으면 화면 좌표 반환
    (int X, int Y)? Scan(Detector d, ref byte[]? buf)
    {
        var sw = Stopwatch.StartNew();
        buf = Native.Capture(d.Region, buf);
        var p = d.Find(buf);
        scanMs = sw.Elapsed.TotalMilliseconds;
        return p is { } q ? (d.Region.X + q.X, d.Region.Y + q.Y) : null;
    }

    void Publish() => Latest = new Stats(clicks, popups, successes, refreshes, scanMs);
}
