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
    // 재입장: 키 입력 구조체 크기, 마우스 녹화, 오류 팝업 읽는 순서, 예전 설정 이름
    public static bool ReentryTests()
    {
        bool ok = Native.InputSizesMatch;
        // 마우스 녹화 다듬기: 앞쪽 이동은 첫 누르기 직전 하나만, 뒤쪽 이동은 버림, 시간은 0부터
        const int M = Native.WM_MOUSEMOVE, D = Native.WM_LBUTTONDOWN, U = Native.WM_LBUTTONUP, W = Native.WM_MOUSEWHEEL;
        var cleaned = Macro.Clean([new(100, M, 1, 1), new(200, M, 5, 5), new(250, D, 5, 5), new(300, M, 9, 9), new(320, U, 9, 9), new(400, W, 9, 9, -120), new(900, M, 0, 0)]);
        ok &= cleaned.SequenceEqual([new MouseEvent(0, M, 5, 5), new(50, D, 5, 5), new(100, M, 9, 9), new(120, U, 9, 9), new(200, W, 9, 9, -120)])
              && Macro.Clean([new(0, M, 1, 1), new(10, M, 2, 2)]).Count == 0;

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

        (int, int)? Find(int[] colors, int tol = 10, bool hue = false, double h = 0, double range = 180, int chroma = 40, int min = 1, (int, int)? near = null) =>
            new Detector { Region = region, Colors = colors, Tolerance = tol, HueEnabled = hue, Hue = h, HueRange = range, MinChroma = chroma, MinSize = min, Priority = near }.Find(buf);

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
               && Find([], hue: true, near: (7, 0), min: 2) == (3, 4); // 잡티 무시, 오른쪽 위 기준: 빨강이 보라보다 가까움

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
        string[] keys = ["확인", "닫기", "OK"];
        ok &= TextFinder.Pick([Line(10, "목표를", "확인해", "주세요"), Line(80, "확", "인")], keys) == new Point(45, 90)  // 문구보다 단독 버튼, "확 인"처럼 끊겨도
           && TextFinder.Pick([Line(10, "목표를", "확인해", "주세요")], keys) == null                                   // 문구 속 글자("확인해")는 버튼 아님
           && TextFinder.Pick([Line(80, "취소", "확인")], keys) == new Point(70, 90)                                     // 한 줄에 버튼 둘이면 그 단어
           && TextFinder.Pick([Line(10, "BOOKING")], keys) == null                                                     // 단어 속 "OK"는 아님
           && TextFinder.Pick([Line(10, "예매하기")], ["예"]) == null && TextFinder.Pick([Line(80, "예")], ["예"]) == new Point(20, 90)
           && TextFinder.Pick([Line(80, "닫기"), Line(80, "확인")], keys) == new Point(20, 90)                           // 둘 다 버튼이면 앞에 적은 글자
           && TextFinder.Pick([Line(10, "ok")], keys) == new Point(20, 20)                                                // 대소문자 무시
           && TextFinder.Pick([Line(10, "목표를", "확인해"), Line(80, "확인|")], keys) == new Point(20, 90)                // 기호가 붙어 읽혀도 단독 버튼
           && TextFinder.Pick([Line(10, "취소")], keys) == null
           && TextFinder.ContainsAny([Line(10, "이미", "선택된", "목표입니다")], ["실패", "선택된"])
           && !TextFinder.ContainsAny([Line(10, "결제를", "진행합니다")], ["실패", "이미"]);
        return ok ? 0 : 1;
    }
}
