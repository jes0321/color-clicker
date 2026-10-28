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

public sealed record Step(int X, int Y, int DelayMs);

// 팝업 감지 결과: 누를 위치(못 찾았으면 null)와 어떻게 찾았는지
public sealed record PopupHit((int X, int Y)? Click, string How, string Timing = "");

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
    const int SettleMs = 150;      // 팝업이 다 그려질 때까지 기다렸다가 글자 인식 (빠르기보다 정확하게)
    const int ReadTries = 5, ReadRetryMs = 200;

    byte[]? baseline, buf;
    int hitsInRow;

    public Int32Rect Region { get; init; }
    public string[] Keywords { get; init; } = [];      // 누를 버튼 글자 (앞이 우선)
    public string[] ErrorWords { get; init; } = [];    // 있으면, 이 문구가 보일 때만 오류 팝업으로 봄
    public (int X, int Y)? ClickPoint { get; init; }   // 버튼 글자를 못 찾았을 때 누를 위치 (선택)
    public bool CloseX { get; init; }                  // 그래도 없으면 팝업 오른쪽 위 X 누르기
    public double MinChangedRatio { get; init; } = 0.05;

    public PopupHit? Check()
    {
        buf = Native.Capture(Region, buf);
        if (Evaluate(buf) is null) return null;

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
            // 팝업은 보통 가운데에 뜨므로 가운데부터 읽고, 거기서 못 찾으면 바뀐 부분 전체
            foreach (var area in CenterFirst(box))
            {
                reads++;
                if (TextFinder.Read(buf, Region.Width, area) is not { } lines) continue;
                if (!isError && !TextFinder.ContainsAny(lines, ErrorWords)) continue; // 아직 덜 그려졌을 수도 있으니 다시 읽음
                isError = true;
                if (TextFinder.Pick(lines, Keywords) is { } t) return Hit((Region.X + (int)t.X, Region.Y + (int)t.Y), "버튼 글자");
            }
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

    // 읽을 영역 순서: 감시 구역 가운데(가로 20~80%, 세로 15~85%)와 겹치는 부분 → box 전체. 겹치는 부분이 box와 같으면 box만
    public IEnumerable<Int32Rect> CenterFirst(Int32Rect box)
    {
        int x0 = Math.Max(box.X, Region.Width / 5), x1 = Math.Min(box.X + box.Width, Region.Width * 4 / 5);
        int y0 = Math.Max(box.Y, Region.Height * 15 / 100), y1 = Math.Min(box.Y + box.Height, Region.Height * 85 / 100);
        var center = new Int32Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        if (center.Width > 0 && center.Height > 0 && center != box) yield return center;
        yield return box;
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
        var (count, box) = Changed(baseline, frame, Region.Width);
        if (count < MinChangedRatio * (frame.Length / 4)) { hitsInRow = 0; return null; }
        if (++hitsInRow > MaxHitsInRow) { baseline = (byte[])frame.Clone(); hitsInRow = 0; return null; }
        return box;
    }

    // 팝업이 뜨면서 화면 전체가 어둡게 덮이면 "바뀐 부분 = 화면 전체"가 됨.
    // 어두워진 픽셀은 원래 밝기에서 거의 같은 비율로 어두워지므로, 그 비율과 다르게 바뀐 픽셀(하얀 팝업, 글자, 버튼)만 모아 진짜 팝업 상자를 찾음.
    // 덮개가 없으면(바뀐 픽셀 대부분이 같은 비율로 어두워진 게 아니면) 원래 사각형 그대로
    public static Int32Rect PopupBox(byte[] a, byte[] b, int width, Int32Rect changedBox)
    {
        static int Luma(byte[] p, int i) => (p[i + 2] * 299 + p[i + 1] * 587 + p[i] * 114) / 1000;
        var hist = new int[41]; // 밝기 비율 0.00~2.00을 0.05 단위로
        int changed = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (!Differs(a, b, i)) continue;
            changed++;
            hist[Math.Min(40, (int)((Luma(b, i) + 1.0) / (Luma(a, i) + 1.0) / 0.05))]++;
        }
        int mode = Array.IndexOf(hist, hist.Max());
        double dim = mode * 0.05 + 0.025;
        if (changed == 0 || dim > 0.9 || hist[mode] + (mode > 0 ? hist[mode - 1] : 0) + (mode < 40 ? hist[mode + 1] : 0) < changed / 2)
            return changedBox; // 화면을 어둡게 덮는 팝업이 아님

        int n = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (!Differs(a, b, i)) continue;
            double r = (Luma(b, i) + 1.0) / (Luma(a, i) + 1.0);
            if (Math.Abs(r - dim) < 0.15) continue; // 덮개로 어두워진 픽셀
            n++;
            int p = i / 4, x = p % width, y = p / width;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        return n < 200 ? changedBox : new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    static bool Differs(byte[] a, byte[] b, int i) =>
        Math.Abs(a[i] - b[i]) > PixelThreshold || Math.Abs(a[i + 1] - b[i + 1]) > PixelThreshold || Math.Abs(a[i + 2] - b[i + 2]) > PixelThreshold;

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
    public IPopupWatch? Popup { get; init; }
    public Step[] PreSteps { get; init; } = []; // 매 검색 전: 클릭 후 DelayMs 대기 (새로고침 등)
    public Step[] Steps { get; init; } = [];    // 목표 클릭 후: DelayMs 대기 후 클릭
    public int IntervalMs { get; init; } = 10;
    public int VerifyMs { get; init; }
    public bool RestoreCursor { get; init; }
    public bool StopOnSuccess { get; init; }
    public int WatchMinutes { get; init; } // 0이면 끔. 이 간격마다 감시 화면이 시작 때와 크게 달라졌는지 점검
}

public sealed record Stats(long Clicks, long Popups, long Successes, long Refreshes, double ScanMs);

public sealed class Engine
{
    const int PopupCooldownMs = 200; // 팝업이 사라지는 도중에 또 눌러서 그 밑을 클릭하지 않도록
    const int NoButtonWaitMs = 1000; // 여러 번 읽어도 버튼을 못 찾았으면 잠시 뒤 다시 시도
    const double WatchChangedRatio = 0.3; // 감시 화면이 이만큼 넘게 바뀌면 경고 (목표 몇 칸 바뀌는 정도는 무시)

    volatile bool running;
    CancellationTokenSource? cts;
    long clicks, popups, successes, refreshes;
    double scanMs;
    byte[]? targetBuf, startShot;
    readonly Stopwatch watchClock = new(), blockedClock = new();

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
                        if (c.Popup?.Check() is { } sp) { HandlePopup(sp, c, t); popupShown = true; break; }
                        Click(c, s.X, s.Y);
                    }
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

    // 검색 창이 아닌 곳(다른 창이 덮고 있는 곳)은 클릭하지 않음. 클릭했으면 true
    bool Click(RunConfig c, int x, int y)
    {
        if (c.Window != IntPtr.Zero && Native.RootWindowAt(x, y) != c.Window)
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
            Click(c, s.X, s.Y);
            if (t.WaitHandle.WaitOne(s.DelayMs)) return false;
        }
        refreshes++;
        return true;
    }

    // 팝업 알림 후 버튼을 찾았으면 클릭, 잠깐 대기. 정지되면 true
    bool HandlePopup(PopupHit ph, RunConfig c, CancellationToken t)
    {
        PopupDetected?.Invoke(ph);
        if (ph.Click is { } p && Click(c, p.X, p.Y)) popups++;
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
