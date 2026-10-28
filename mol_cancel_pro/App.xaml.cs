using System.Windows;

namespace ColorClicker;

public partial class App : Application
{
    Mutex? single; // 프로그램이 끝날 때까지 들고 있어야 중복 실행이 막힘

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--selftest")) { Shutdown(SelfTest.Run() == 0 && SelfTest.ReentryTests() ? 0 : 1); return; }

        // 두 개가 켜지면 단축키(F6~F8)가 먼저 켠 쪽으로만 가서 헷갈리므로 하나만 허용
        single = new Mutex(true, "mol_cancel_pro.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("mol_cancel_pro가 이미 실행 중입니다.", "mol_cancel_pro");
            Shutdown();
            return;
        }
        new MainWindow().Show();
    }
}

static class SelfTest
{
    // 재입장: 키 입력 구조체 크기, 디스코드 답장 고르기 (봇 글 건너뜀, 가장 오래된 사람 글, 글자 못 읽으면 안내)
    public static bool ReentryTests()
    {
        static System.Text.Json.JsonElement Msgs(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        var newestFirst = Msgs("""
            [{"id":"3","content":"second","author":{"id":"u"}},
             {"id":"2","content":" XETMXR ","author":{"id":"u"}},
             {"id":"1","content":"bot says hi","author":{"id":"b","bot":true}}]
            """);
        bool ok = Native.InputSizesMatch
               && DiscordBot.PickReply(newestFirst) == ("2", "XETMXR")
               && DiscordBot.PickReply(Msgs("""[{"id":"1","content":"hi","author":{"bot":true}}]""")) == null
               && DiscordBot.PickReply(Msgs("[]")) == null;
        // 마우스 녹화 다듬기: 앞쪽 이동은 첫 누르기 직전 하나만, 뒤쪽 이동은 버림, 시간은 0부터
        const int M = Native.WM_MOUSEMOVE, D = Native.WM_LBUTTONDOWN, U = Native.WM_LBUTTONUP, W = Native.WM_MOUSEWHEEL;
        var cleaned = Macro.Clean([new(100, M, 1, 1), new(200, M, 5, 5), new(250, D, 5, 5), new(300, M, 9, 9), new(320, U, 9, 9), new(400, W, 9, 9, -120), new(900, M, 0, 0)]);
        ok &= cleaned.SequenceEqual([new MouseEvent(0, M, 5, 5), new(50, D, 5, 5), new(100, M, 9, 9), new(120, U, 9, 9), new(200, W, 9, 9, -120)])
              && Macro.Clean([new(0, M, 1, 1), new(10, M, 2, 2)]).Count == 0;

        try { DiscordBot.PickReply(Msgs("""[{"id":"1","content":"","author":{"id":"u"}}]""")); ok = false; }
        catch (InvalidOperationException) { } // Message Content Intent가 꺼져 있으면 글이 비어서 옴

        // 오류 팝업 글자는 가운데부터 읽음: 가운데와 겹치는 부분 → 전체. 이미 가운데 안이거나 안 겹치면 전체만
        var watch = new ChangeWatch { Region = new Int32Rect(0, 0, 1000, 800) };
        ok &= watch.CenterFirst(new Int32Rect(0, 0, 1000, 800)).SequenceEqual([new Int32Rect(200, 120, 600, 560), new Int32Rect(0, 0, 1000, 800)])
              && watch.CenterFirst(new Int32Rect(300, 300, 100, 100)).SequenceEqual([new Int32Rect(300, 300, 100, 100)])
              && watch.CenterFirst(new Int32Rect(0, 0, 100, 50)).SequenceEqual([new Int32Rect(0, 0, 100, 50)]);

        // 예전 위치 이름 → 새 이름 (이미 새 이름이 있으면 그대로 둠)
        var old = new Settings();
        old.Reentry.Spots["book"] = [1, 2];
        old.Reentry.Spots["captcha"] = [3, 4, 5, 6];
        old.Reentry.Spots["date"] = [7, 8];
        var spots = Settings.RenameOldSpots(old).Reentry.Spots;
        ok &= spots.Count == 3 && spots["go"][0] == 1 && spots["picture"].Length == 4 && spots.ContainsKey("date") && !spots.ContainsKey("book");
        return ok;
    }

    // 색 감지 로직 검사. 종료 코드 0 = 통과
    public static int Run()
    {
        const int W = 8, H = 8;
        var buf = new byte[W * H * 4];
        void Set(int x, int y, int r, int g, int b) { int i = (y * W + x) * 4; buf[i] = (byte)b; buf[i + 1] = (byte)g; buf[i + 2] = (byte)r; }
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) Set(x, y, 128, 128, 133);  // 거의 회색 배경
        Set(0, 0, 160, 120, 110);                                                              // 옅은 주황 잡티 1px (색상 12°, 선명도 50)
        for (int y = 3; y < 6; y++) for (int x = 2; x < 5; x++) Set(x, y, 250, 5, 3);          // (2..4, 3..5) 빨강 3x3 (색상 0.5°)
        for (int y = 6; y < 8; y++) for (int x = 6; x < 8; x++) Set(x, y, 150, 60, 200);       // (6..7, 6..7) 보라 2x2 (색상 279°)
        var region = new Int32Rect(0, 0, W, H);

        (int, int)? Find(int[] colors, int tol = 10, bool hue = false, double h = 0, double range = 180, int chroma = 40, int min = 1, (int, int)? near = null, int radius = 0) =>
            new Detector { Region = region, Colors = colors, Tolerance = tol, HueEnabled = hue, Hue = h, HueRange = range, MinChroma = chroma, MinSize = min, Priority = near, MaxDistance = radius }.Find(buf);

        bool ok = Find([0xFF0000]) == (3, 4)                          // 지정 색 → 영역 가운데
               && Find([0xFF0000], tol: 4) == null                    // 오차 밖
               && Find([], hue: true) == (0, 0)                       // 범위 180 = 회색 빼고 전부, 잡티도 잡음
               && Find([], hue: true, min: 3) == (3, 4)               // 최소 크기로 잡티 무시
               && Find([], hue: true, chroma: 60) == (3, 4)           // 선명도 기준을 올리면 옅은 색 무시
               && Find([], hue: true, min: 4) == null                 // 최소 크기보다 작은 영역뿐
               && Find([0x808085], tol: 0) == (4, 1)                  // 회색도 지정하면 찾음
               && Find([], hue: true, h: 0, range: 5) == (3, 4)       // 빨강 계열: 주황 잡티(12°)는 제외
               && Find([], hue: true, h: 280, range: 20) == (6, 6)    // 보라 계열
               && Find([], hue: true, h: 240, range: 20) == null      // 파랑 계열 없음 (보라는 39° 차이)
               && Find([], hue: true, h: 350, range: 15) == (3, 4)    // 360°를 넘어가는 경계
               && Find([], hue: true, near: (7, 7)) == (6, 6)         // 우선 지점에서 가장 가까운 보라
               && Find([], hue: true, near: (0, 7)) == (3, 4)         // 왼쪽 아래 기준이면 빨강이 가장 가까움
               && Find([], hue: true, near: (0, 0)) == (0, 0)         // 왼쪽 위 기준이면 잡티
               && Find([], hue: true, near: (7, 0), min: 2) == (3, 4) // 잡티 무시, 오른쪽 위 기준: 빨강이 보라보다 가까움
               && Find([], hue: true, near: (0, 0), radius: 2) == (0, 0)  // 반경 안의 잡티
               && Find([], hue: true, near: (7, 0), radius: 3) == null    // 반경 3 안에는 아무것도 없음 (빨강까지 √18)
               && Find([], hue: true, near: (7, 0), radius: 5) == (3, 4); // 반경을 넓히면 빨강

        // 화면 변화 감지: 10x10 구역, 5% 이상 바뀌면 바뀐 부분 사각형 반환
        var watch = new ChangeWatch { Region = new Int32Rect(0, 0, 10, 10), MinChangedRatio = 0.05 };
        byte[] Frame(int changedPixels, byte delta = 100)
        {
            var f = new byte[10 * 10 * 4];
            for (int i = 0; i < changedPixels; i++) f[i * 4 + 1] = delta;
            return f;
        }
        Int32Rect? top3 = new Int32Rect(0, 0, 10, 3); // 앞 30픽셀 = 위 3줄
        ok &= watch.Evaluate(Frame(0)) == null         // 첫 화면은 기준으로 기억
           && watch.Evaluate(Frame(4)) == null         // 4% 변화는 무시
           && watch.Evaluate(Frame(5, 30)) == null     // 미세한 색 차이(30)는 바뀐 걸로 안 봄
           && watch.Evaluate(Frame(30)) == top3        // 팝업 → 바뀐 부분
           && watch.Evaluate(Frame(0)) == null         // 닫히면 다시 평소
           && watch.Evaluate(Frame(30)) == top3        // 연속 1
           && watch.Evaluate(Frame(30)) == top3        // 연속 2
           && watch.Evaluate(Frame(30)) == top3        // 연속 3
           && watch.Evaluate(Frame(30)) == null        // 계속 안 돌아오면 지금 화면이 새 기준
           && watch.Evaluate(Frame(30)) == null
           && watch.Evaluate(Frame(0)) == top3;        // 새 기준과 달라지면 다시 감지

        // 글자 인식 결과에서 버튼 고르기 (줄 = 단어 목록)
        IList<(string, Rect)> Line(double y, params string[] words) =>
            words.Select((w, i) => (w, new Rect(i * 50, y, 40, 20))).ToList();
        var keys = TextFinder.ParseKeywords("확인, 닫기 , OK");
        ok &= keys.SequenceEqual(["확인", "닫기", "OK"])
           && TextFinder.Pick([Line(10, "목표를", "확인해", "주세요"), Line(80, "확", "인")], keys) == new Point(45, 90)  // 문구보다 단독 버튼, "확 인"처럼 끊겨도
           && TextFinder.Pick([Line(10, "목표를", "확인해", "주세요")], keys) == null                                   // 문구 속 글자("확인해")는 버튼 아님
           && TextFinder.Pick([Line(80, "취소", "확인")], keys) == new Point(70, 90)                                     // 한 줄에 버튼 둘이면 그 단어
           && TextFinder.Pick([Line(10, "BOOKING")], keys) == null                                                     // 단어 속 "OK"는 아님
           && TextFinder.Pick([Line(10, "예매하기")], ["예"]) == null && TextFinder.Pick([Line(80, "예")], ["예"]) == new Point(20, 90)
           && TextFinder.Pick([Line(80, "닫기"), Line(80, "확인")], keys) == new Point(20, 90)                           // 둘 다 버튼이면 앞에 적은 글자
           && TextFinder.Pick([Line(10, "ok")], keys) == new Point(20, 20)                                                // 대소문자 무시
           && TextFinder.Pick([Line(10, "목표를", "확인해"), Line(80, "확인|")], keys) == new Point(20, 90)                // 기호가 붙어 읽혀도 단독 버튼
           && TextFinder.Pick([Line(10, "취소")], keys) == null
           && TextFinder.ContainsAny([Line(10, "이미", "선택된", "목표입니다")], ["실패", "선택된"])  // 오류 문구 있음
           && !TextFinder.ContainsAny([Line(10, "결제를", "진행합니다")], ["실패", "이미"]);         // 성공 화면은 오류 아님

        // X 버튼 찾기: 60x60 흰 팝업, 회색 테두리, 오른쪽 위 (40..49, 10..19)에 검은 X
        const int S = 60;
        var pop = new byte[S * S * 4];
        void Px(int x, int y, byte v) { int i = (y * S + x) * 4; pop[i] = pop[i + 1] = pop[i + 2] = v; }
        for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) Px(x, y, 255);
        for (int i = 0; i < S; i++) { Px(i, 0, 150); Px(i, S - 1, 150); Px(0, i, 150); Px(S - 1, i, 150); }
        for (int i = 0; i < 10; i++) { Px(40 + i, 10 + i, 30); Px(49 - i, 10 + i, 30); }
        ok &= ChangeWatch.FindCloseX(pop, S, new Int32Rect(0, 0, S, S)) == (44, 14);
        for (int i = 0; i < 10; i++) { Px(40 + i, 10 + i, 255); Px(49 - i, 10 + i, 255); }
        ok &= ChangeWatch.FindCloseX(pop, S, new Int32Rect(0, 0, S, S)) == null;   // X가 없으면 테두리를 X로 착각하지 않음
        return ok ? 0 : 1;
    }

    // 커서 버전 전용 검사 (영역 자동 감지)
    public static bool AreaTests()
    {
        bool ok = true;
        // 영역 자동 감지: 왼쪽 회색 검색 화면(흰 목표 7px, 간격 2px, 보라 목표 하나) + 오른쪽 흰 패널(보라 범례)
        const int AW = 400, AH = 240;
        var scr = new byte[AW * AH * 4];
        void Fill(int x0, int y0, int w, int h, byte r, byte g, byte b)
        {
            for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) { int i = (y * AW + x) * 4; scr[i] = b; scr[i + 1] = g; scr[i + 2] = r; }
        }
        Fill(0, 0, AW, AH, 255, 255, 255);                 // 페이지 흰 배경
        Fill(10, 10, 270, 220, 138, 138, 138);              // 회색 검색 화면 (10..279, 10..229)
        for (int y = 40; y + 7 <= 220; y += 9) for (int x = 30; x + 7 <= 260; x += 9) Fill(x, y, 7, 7, 250, 250, 250);
        Fill(120, 103, 7, 7, 130, 100, 220);                // 검색 화면 안 보라 목표
        Fill(320, 60, 10, 10, 130, 100, 220);               // 오른쪽 패널의 보라 범례
        Int32Rect? board = new Int32Rect(10, 10, 270, 220);
        ok &= AreaFinder.Find(scr, AW, AH, 25, 25) == board  // 회색 바탕 위에서
           && AreaFinder.Find(scr, AW, AH, 33, 43) == board  // 흰 목표 위에서 눌러도 검색 화면 전체
           && AreaFinder.Find(scr, AW, AH, 350, 150) != board; // 오른쪽 패널에서 누르면 다른 영역
        var targets = new Detector { Region = board.Value, HueEnabled = true, Hue = 260, HueRange = 30, MinSize = 3, Priority = (15, 15) };
        var areaBuf = new byte[board.Value.Width * board.Value.Height * 4];
        for (int y = 0; y < board.Value.Height; y++) Buffer.BlockCopy(scr, ((y + 10) * AW + 10) * 4, areaBuf, y * board.Value.Width * 4, board.Value.Width * 4);
        ok &= targets.Find(areaBuf) == (113, 96);              // 검색 화면 안 보라 목표만 (범례는 영역 밖)
        return ok;
    }
}
