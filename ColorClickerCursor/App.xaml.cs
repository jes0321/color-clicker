using System.Windows;

namespace ColorClicker;

public partial class App : Application
{
    Mutex? single; // 프로그램이 끝날 때까지 들고 있어야 중복 실행이 막힘

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--selftest")) { Shutdown(SelfTest.Run() == 0 && SelfTest.AreaTests() && SelfTest.PixelTests() ? 0 : 1); return; }

        // 두 개가 켜지면 단축키(F6~F8)가 먼저 켠 쪽으로만 가서 헷갈리므로 하나만 허용
        single = new Mutex(true, "ColorClickerCursor.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("실시간 좌석 프로그램이 이미 실행 중입니다.", "실시간 좌석 프로그램");
            Shutdown();
            return;
        }
        new MainWindow().Show();
    }
}

static class SelfTest
{
    // 픽셀 클릭: 바뀜 판단, 빠른 한 점 읽기가 기존 캡처와 같은 색인지
    public static bool PixelTests()
    {
        bool ok = !PixelProbe.Changed(0x808080, 0x808080)
               && !PixelProbe.Changed(0x808080, 0x8A8A8A)   // 작은 흔들림은 무시
               && PixelProbe.Changed(0x808080, 0x80B080)    // 초록만 크게 바뀜
               && PixelProbe.Changed(0x808080, 0x9A8080);   // 빨강만 바뀜
        using var probe = new PixelProbe();
        var px = Native.Capture(new Int32Rect(10, 10, 1, 1));
        return ok && probe.Read(10, 10) == (px[0] | px[1] << 8 | px[2] << 16);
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
           && TextFinder.Pick([Line(10, "좌석을", "확인해", "주세요"), Line(80, "확", "인")], keys) == new Point(45, 90)  // 문구보다 단독 버튼, "확 인"처럼 끊겨도
           && TextFinder.Pick([Line(10, "좌석을", "확인해", "주세요")], keys) == new Point(70, 20)                       // 버튼이 없으면 문구 속 글자라도
           && TextFinder.Pick([Line(80, "닫기"), Line(80, "확인")], keys) == new Point(20, 90)                           // 둘 다 버튼이면 앞에 적은 글자
           && TextFinder.Pick([Line(10, "ok")], keys) == new Point(20, 20)                                                // 대소문자 무시
           && TextFinder.Pick([Line(10, "좌석을", "확인해"), Line(80, "확인|")], keys) == new Point(20, 90)                // 기호가 붙어 읽혀도 단독 버튼
           && TextFinder.Pick([Line(10, "취소")], keys) == null
           && TextFinder.ContainsAny([Line(10, "이미", "선택된", "좌석입니다")], ["실패", "선택된"])  // 오류 문구 있음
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
        // 영역 자동 감지: 왼쪽 회색 좌석판(흰 좌석 7px, 간격 2px, 보라 좌석 하나) + 오른쪽 흰 패널(보라 범례)
        const int AW = 600, AH = 400; // 바깥 흰 바탕이 좌석판보다 넓게 (실제 웹페이지처럼)
        var scr = new byte[AW * AH * 4];
        void Fill(int x0, int y0, int w, int h, byte r, byte g, byte b)
        {
            for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) { int i = (y * AW + x) * 4; scr[i] = b; scr[i + 1] = g; scr[i + 2] = r; }
        }
        Fill(0, 0, AW, AH, 255, 255, 255);                 // 페이지 흰 배경
        Fill(10, 10, 270, 220, 138, 138, 138);              // 회색 좌석판 (10..279, 10..229)
        for (int y = 40; y + 7 <= 220; y += 9) for (int x = 30; x + 7 <= 260; x += 9) Fill(x, y, 7, 7, 250, 250, 250);
        Fill(120, 103, 7, 7, 130, 100, 220);                // 좌석판 안 보라 좌석
        Fill(320, 60, 10, 10, 130, 100, 220);               // 오른쪽 패널의 보라 범례
        Int32Rect? board = new Int32Rect(10, 10, 270, 220);
        ok &= AreaFinder.Find(scr, AW, AH, 25, 25) == board  // 회색 바탕 위에서
           && AreaFinder.Find(scr, AW, AH, 33, 43) == board  // 흰 좌석 위에서 눌러도 좌석판 전체
           && AreaFinder.Find(scr, AW, AH, 16, 30) == board  // 좌석판 가장자리 근처라 주변에 흰 바탕이 섞여도
           && AreaFinder.Find(scr, AW, AH, 350, 150) != board; // 오른쪽 패널에서 누르면 다른 영역
        var seats = new Detector { Region = board.Value, HueEnabled = true, Hue = 260, HueRange = 30, MinSize = 3, Priority = (15, 15) };
        var areaBuf = new byte[board.Value.Width * board.Value.Height * 4];
        for (int y = 0; y < board.Value.Height; y++) Buffer.BlockCopy(scr, ((y + 10) * AW + 10) * 4, areaBuf, y * board.Value.Width * 4, board.Value.Width * 4);
        ok &= seats.Find(areaBuf) == (113, 96);              // 좌석판 안 보라 좌석만 (범례는 영역 밖)

        // 후속 버튼 찾기: 같은 글자가 여러 곳이면 단독 버튼 우선, 그다음 오른쪽 아래에 가까운 것
        IList<(string, Rect)> L(double x, double y, params string[] words) =>
            words.Select((w, i) => (w, new Rect(x + i * 60, y, 50, 20))).ToList();
        var corner = new Point(800, 600);
        ok &= TextFinder.FindButton([L(10, 10, "좌석선택완료"), L(600, 500, "좌석선택완료")], "좌석선택완료", corner) == new Point(625, 510)
           && TextFinder.FindButton([L(600, 500, "좌석선택완료를", "누르세요"), L(100, 100, "좌석선택", "완료")], "좌석선택완료", corner) == new Point(155, 110)
           && TextFinder.FindButton([L(10, 10, "확인")], "좌석선택완료", corner) == null
           && TextFinder.FindButton([L(600, 10, "개는", "이미", "선택됨", "선택", "완료", "오류")], "선택완료", corner) == null // 긴 문장 속 글자는 버튼 아님
           && TextFinder.FindButton([L(600, 500, "선택", "완료|")], "선택완료", corner) == new Point(655, 510)                // 기호 군더더기는 허용
           && TextFinder.FindButton([L(600, 10, "선택", "완료", "오류")], "선택완료", corner) == null                          // 글자가 더 붙으면 버튼 아님
           && TextFinder.Normalize(" 좌석 선택 완료! ") == "좌석선택완료";

        // 화면 전체가 어둡게 덮이고 가운데에 하얀 팝업: 팝업 상자만 찾아야 함
        const int PW = 200, PH = 120;
        var before = new byte[PW * PH * 4];
        var after = new byte[PW * PH * 4];
        for (int y = 0; y < PH; y++)
            for (int x = 0; x < PW; x++)
            {
                int i = (y * PW + x) * 4;
                byte v = (byte)(x < 100 ? 190 : 160);            // 원래 화면: 왼쪽 밝은 회색, 오른쪽 짙은 회색
                before[i] = before[i + 1] = before[i + 2] = v;
                bool inPopup = x >= 60 && x < 140 && y >= 30 && y < 90;
                byte w = inPopup ? (byte)(y >= 70 && y < 80 && x >= 80 && x < 120 ? 30 : 255) : (byte)(v * 0.55); // 팝업 안 검은 버튼
                after[i] = after[i + 1] = after[i + 2] = w;
            }
        var pbox = ChangeWatch.PopupBox(before, after, PW, new Int32Rect(0, 0, PW, PH)); // 12px 칸 단위라 조금 넉넉함
        ok &= pbox.X <= 60 && pbox.Y <= 30 && pbox.X + pbox.Width >= 140 && pbox.Y + pbox.Height >= 90 && pbox.Width <= 100 && pbox.Height <= 84;
        // 덮개 없이 팝업만 뜨면 원래 사각형 그대로
        var plain = (byte[])before.Clone();
        for (int y = 30; y < 90; y++) for (int x = 60; x < 140; x++) { int i = (y * PW + x) * 4; plain[i] = plain[i + 1] = plain[i + 2] = 255; }
        ok &= ChangeWatch.PopupBox(before, plain, PW, new Int32Rect(60, 30, 80, 60)) == new Int32Rect(60, 30, 80, 60);
        ok &= ChangeWatch.PopupBoxDim(before, after, PW, new Int32Rect(0, 0, PW, PH)).Dimmed    // 어둡게 덮는 팝업
           && !ChangeWatch.PopupBoxDim(before, plain, PW, new Int32Rect(60, 30, 80, 60)).Dimmed; // 덮개 없음 (다음 페이지 등)

        // 팝업 아래쪽 확인 버튼: 흰 팝업에 글자 두 줄(듬성듬성) + 아래쪽 검은 띠 버튼
        const int BW = 200, BH = 120;
        var pop2 = new byte[BW * BH * 4];
        Array.Fill(pop2, (byte)255);
        void Dark(int x, int y) { int i = (y * BW + x) * 4; pop2[i] = pop2[i + 1] = pop2[i + 2] = 30; }
        for (int y = 30; y < 38; y++) for (int x = 40; x < 160; x += 3) Dark(x, y);   // 글자 줄 (획만)
        for (int y = 45; y < 53; y++) for (int x = 50; x < 150; x += 3) Dark(x, y);
        for (int y = 85; y < 105; y++) for (int x = 15; x < 185; x++) Dark(x, y);     // 확인 버튼
        ok &= ChangeWatch.FindButtonBlob(pop2, BW, new Int32Rect(0, 0, BW, BH)) == (99, 94);

        // 브라우저 알림창처럼 오른쪽 아래 작은 파란 버튼
        var pop3 = new byte[BW * BH * 4];
        Array.Fill(pop3, (byte)255);
        for (int y = 30; y < 38; y++) for (int x = 20; x < 150; x += 3) { int i = (y * BW + x) * 4; pop3[i] = pop3[i + 1] = pop3[i + 2] = 30; }
        for (int y = 85; y < 109; y++) for (int x = 130; x < 190; x++) { int i = (y * BW + x) * 4; pop3[i] = 230; pop3[i + 1] = 110; pop3[i + 2] = 30; }
        ok &= ChangeWatch.FindButtonBlob(pop3, BW, new Int32Rect(0, 0, BW, BH)) == (159, 96);

        // 상자 자체가 버튼(좌석 선택 후 진해진 '선택 완료')이면 팝업 아님
        var solid = new byte[BW * BH * 4];
        Array.Fill(solid, (byte)40);
        ok &= ChangeWatch.FindButtonBlob(solid, BW, new Int32Rect(10, 10, 180, 60)) == null;

        // 덮개 없이 상자만 뜬 팝업: 흰 화면에 테두리+글자+버튼 상자, 멀리 좌석 몇 개 변화 → 팝업 상자만
        const int SW = 480, SH = 360;
        var s0 = new byte[SW * SH * 4];
        Array.Fill(s0, (byte)255);
        var s1 = (byte[])s0.Clone();
        void G(int x, int y, byte v) { int i = (y * SW + x) * 4; s1[i] = s1[i + 1] = s1[i + 2] = v; }
        for (int i = 0; i < 160; i++) { G(160 + i, 120, 120); G(160 + i, 219, 120); }   // 테두리
        for (int i = 0; i < 100; i++) { G(160, 120 + i, 120); G(319, 120 + i, 120); }
        for (int y = 140; y < 150; y++) for (int x = 180; x < 300; x += 2) G(x, y, 30);  // 글자
        for (int y = 185; y < 210; y++) for (int x = 175; x < 305; x++) G(x, y, 30);     // 버튼
        foreach (var (sx, sy) in new[] { (20, 20), (440, 330), (30, 300) })                // 흩어진 좌석 변화
            for (int y = sy; y < sy + 10; y++) for (int x = sx; x < sx + 10; x++) G(x, y, 90);
        // 어둡게 덮는 팝업 + 같은 순간 멀리서 다른 변화(위쪽 글자): 팝업 상자만 잡고 '확인' 정중앙을 눌러야 함 (문구와 버튼 사이 아님)
        var d0 = new byte[SW * SH * 4];
        for (int i = 0; i < d0.Length; i += 4) d0[i] = d0[i + 1] = d0[i + 2] = 237;           // 연회색 페이지
        var d1 = new byte[SW * SH * 4];
        for (int i = 0; i < d1.Length; i += 4) d1[i] = d1[i + 1] = d1[i + 2] = (byte)(237 * 0.55); // 덮개
        void D(int x, int y, byte v) { int i = (y * SW + x) * 4; d1[i] = d1[i + 1] = d1[i + 2] = v; }
        for (int y = 0; y < 30; y++) for (int x = 0; x < SW; x++) D(x, y, 237);                 // 위쪽 브라우저 주소창: 덮개 밖이라 그대로
        for (int y = 110; y < 260; y++) for (int x = 140; x < 340; x++) D(x, y, 255);            // 하얀 팝업 (140..339, 110..259)
        for (int y = 140; y < 150; y++) for (int x = 180; x < 300; x += 2) D(x, y, 30);          // 문구
        for (int y = 200; y < 240; y++) for (int x = 160; x < 320; x++) D(x, y, 31);             // 확인 버튼 (160..319, 200..239)
        for (int y = 40; y < 55; y++) for (int x = 10; x < 300; x += 2) D(x, y, 60);             // 페이지 위쪽 기록 글자 바뀜
        var dbox = ChangeWatch.PopupBox(d0, d1, SW, new Int32Rect(0, 0, SW, SH));
        ok &= dbox.Y >= 96 && ChangeWatch.FindButtonBlob(d1, SW, dbox) == (239, 219);

        // 큰 창(1600x900), 연회색 페이지 위에 덮개 없이 하얀 팝업 상자 + 위쪽 글자 변화: 감지되고 '확인' 정중앙
        const int BWW = 1600, BHH = 900;
        var w0 = new byte[BWW * BHH * 4];
        for (int i = 0; i < w0.Length; i += 4) w0[i] = w0[i + 1] = w0[i + 2] = 237;
        var w1 = (byte[])w0.Clone();
        void Wp(int x, int y, byte v) { int i = (y * BWW + x) * 4; w1[i] = w1[i + 1] = w1[i + 2] = v; }
        for (int y = 350; y < 540; y++) for (int x = 630; x < 970; x++) Wp(x, y, 255);           // 하얀 팝업 (630..969, 350..539)
        for (int i = 630; i < 970; i++) { Wp(i, 350, 223); Wp(i, 539, 223); }                      // 옅은 테두리
        for (int y = 395; y < 405; y++) for (int x = 700; x < 900; x += 2) Wp(x, y, 30);           // 문구
        for (int y = 467; y < 515; y++) for (int x = 654; x < 947; x++) Wp(x, y, 31);              // 확인 버튼 (654..946, 467..514)
        for (int y = 5; y < 20; y++) for (int x = 10; x < 400; x += 2) Wp(x, y, 60);               // 위쪽 글자 변화
        var bigWatch = new ChangeWatch { Region = new Int32Rect(0, 0, BWW, BHH), DimPopupButton = true };
        ok &= bigWatch.Evaluate(w0) == null && bigWatch.Evaluate(w1) != null;                       // 창이 커도 감지됨
        ok &= ChangeWatch.CompactChange(w0, w1, BWW, BHH) is { } wb && wb.X <= 630 && wb.Y <= 350 && wb.X + wb.Width >= 970
           && ChangeWatch.FindButtonBlob(w1, BWW, wb) == (800, 490);

        var cc = ChangeWatch.CompactChange(s0, s1, SW, SH);
        ok &= cc is { } r && r.X <= 160 && r.Y <= 120 && r.X + r.Width >= 320 && r.Y + r.Height >= 220 && r.Width <= 190
           && ChangeWatch.FindButtonBlob(s1, SW, r) == (239, 197);
        return ok;
    }
}
