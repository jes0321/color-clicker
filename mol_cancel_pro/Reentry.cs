using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ColorClicker;

public sealed class ReentrySettings
{
    public bool Enabled { get; set; }
    public string Link { get; set; } = "";             // 시작 페이지(날짜 선택) 주소
    public int[]? Window { get; set; }                 // 크롬 창 x, y, 너비, 높이
    public bool WindowMaximized { get; set; }
    public Dictionary<string, int[]> Spots { get; set; } = new(); // 이름 → 점 (x, y) 또는 구역 (x, y, 너비, 높이)
    public int LoadWaitMs { get; set; } = 3000;        // 창을 연 뒤 페이지가 뜰 때까지
    public int StepWaitMs { get; set; } = 1000;        // 날짜 → 두 번째 선택 → 진행 버튼 사이
    public int CycleSeconds { get; set; } = 570;       // 진행 버튼을 누른 뒤 이만큼 지나면 창을 닫고 다시 입장 (10분 제한 전에)
    public List<MouseEvent> Macro { get; set; } = new(); // 그림문자 통과 뒤, 목표 찾기 전에 재생할 마우스 동작
    public string BotToken { get; set; } = "";
    public string ChannelId { get; set; } = "";
}

// 10분 제한 대응: 창을 닫고 링크로 다시 열어 날짜 → 두 번째 선택 → 진행 버튼 → 그림문자(디스코드로 사람이 읽어 줌) → 목표 검색을 반복
// log: 기록만, alert: 기록 + 알림음 + 디스코드 (안전장치)
sealed class Reentry(ReentrySettings s, DiscordBot bot, Engine engine, Func<IntPtr, RunConfig> makeConfig, Action<string> log, Action<string> alert)
{
    public static readonly (string Key, string Label, bool Region, bool Optional)[] SpotList =
    [
        ("date", "날짜", false, false),
        ("time", "두 번째 선택  (필요 없으면 비워 두기)", false, true),
        ("go", "진행 버튼", false, false),
        ("picture", "그림문자 그림  (드래그로 구역)", true, false),
        ("input", "그림문자 입력칸", false, false),
        ("submit", "입력완료 버튼", false, false),
    ];

    // 아래 값은 화면에 실제로 쓰인 글자 그대로라서(글자 인식으로 찾음) 바꾸면 안 됨
    const string PictureWord = "문자를입력";  // 그림문자 창 제목/입력칸 안내 글
    const string WorkWord = "좌석선택";       // 작업 화면 위쪽 안내 글
    const string GoWord = "예매하기";         // 시작 페이지의 진행 버튼
    const string LoginWord = "로그인";        // 로그아웃돼서 넘어간 로그인 화면
    const int PageWaitSec = 15, NextScreenSec = 20, MaxFailStreak = 3;
    const int WorkThenPictureSec = 4;        // 작업 화면이 먼저 보이면 그림문자가 뒤늦게 뜨는지 이만큼 더 봄
    const int ReplyRemindSec = 60;           // 그림문자 답장이 이만큼 없으면 다시 알림
    const int WorkCheckSec = 3, WorkMissingLimit = 2; // 목표 찾는 동안 이 간격으로 작업 화면이 그대로인지 봄, 연속 이만큼 안 보이면 튕긴 것
    const int AfterClickQuietSec = 15;       // 목표를 누른 뒤엔 다음 단계로 넘어가는 중일 수 있어서 이 시간 동안은 안 봄

    // 끝까지 돌면(성공 또는 검색이 스스로 멈춤) 반환. 정지하면 OperationCanceledException, 문제가 생기면 예외
    public void Run(CancellationToken t)
    {
        IntPtr win = IntPtr.Zero;
        int failStreak = 0; // 다음 화면이 안 떠서 실패한 입장이 연속 몇 번인지

        // 안전장치: 기다려도 다음 화면이 안 뜸 → 알리고 다시 입장. 연속이면 멈춤 (로그아웃·페이지 변경 등).
        // 로그인 화면이 보이면 다시 들어가 봐야 소용없으니 바로 멈춤
        void Fail(string what)
        {
            if (ReadWindow(win) is { } lines && TextFinder.ContainsAny(lines, [LoginWord]) && !TextFinder.ContainsAny(lines, [WorkWord, PictureWord]))
                throw new InvalidOperationException($"{what} — 로그인 화면이 보여요. 로그아웃된 것 같아서 멈췄어요. 다시 로그인한 뒤 시작해 주세요.");
            if (++failStreak >= MaxFailStreak)
                throw new InvalidOperationException($"{what} — {failStreak}번 연속이라 멈췄어요. 로그아웃됐거나 페이지가 바뀌었을 수 있어요.");
            alert($"{what} ({failStreak}번째). 창을 닫고 다시 들어가요.");
        }

        try
        {
            for (int round = 1; ; round++)
            {
                Close(win, t);
                win = Open(t);
                log($"↻ {round}번째 입장 — 창을 열었어요");
                Wait(s.LoadWaitMs, t);
                if (WaitForText(win, [GoWord], PageWaitSec, t) == null)
                    log("시작 페이지에서 '진행 버튼' 글자를 못 읽었지만 그대로 눌러 볼게요");
                Click(win, "date");
                Wait(s.StepWaitMs, t);
                if (s.Spots.ContainsKey("time")) { Click(win, "time"); Wait(s.StepWaitMs, t); }
                Click(win, "go");
                var deadline = DateTime.Now.AddSeconds(s.CycleSeconds);

                // 그림문자 또는 작업 화면이 떠야 함. 작업 화면이 먼저 그려지고 그림문자가 뒤에 뜨기도 해서 잠깐 더 봄
                var next = WaitForNextScreen(win, NextScreenSec, t);
                if (next == WorkWord && WaitForPicture(win, WorkThenPictureSec, t)) next = PictureWord;
                if (next == null)
                {
                    SaveDiag(win, $"진행 버튼을 누르고 {NextScreenSec}초 동안 그림문자·작업 화면 글자를 못 읽음");
                    Fail($"진행 버튼을 누르고 {NextScreenSec}초가 지나도 그림문자가 안 떠요");
                    continue;
                }
                if (next == WorkWord) SaveDiag(win, $"작업 화면 뒤 {WorkThenPictureSec}초 동안 그림문자 글자를 못 읽음");
                if (next == PictureWord)
                {
                    var solved = SolvePicture(win, deadline, t);
                    if (solved == null) continue; // 그림문자를 못 푼 채 시간이 끝남 → 다시 입장
                    if (solved == false) { Fail("그림문자를 통과했는데 작업 화면이 안 보여요"); continue; }
                }
                else alert("작업 화면은 떴는데 그림문자가 안 떴어요. 화면을 확인해 주세요. 일단 목표를 찾아요.");
                failStreak = 0;

                if (s.Macro.Count > 0)
                {
                    // 작업 화면은 로딩 없이 바로 뜨므로 기다리지 않고 바로 재생
                    log($"마우스 동작 재생 ({s.Macro.Count}개, {s.Macro[^1].T / 1000.0:0.0}초)");
                    Macro.Play(s.Macro, (x, y) => Native.RootWindowAt(x, y) == win, t);
                }
                log("목표 검색 시작");
                engine.Start(makeConfig(win));
                bool kicked = WatchWorkScreen(win, deadline, t);
                if (!engine.Running) return; // 성공해서 멈췄거나 문제로 멈춤 (알림은 검색 쪽에서 보냄)
                StopEngine();
                if (kicked) { Fail("목표를 찾는 도중에 작업 화면이 사라졌어요 (튕김·로그아웃?)"); continue; }
                log($"⏰ {s.CycleSeconds}초가 지나서 다시 입장해요");
            }
        }
        finally { StopEngine(); }
    }

    // 목표를 찾는 동안(검색은 자기 스레드에서 따로 돎) 몇 초마다 작업 화면 글자가 그대로인지 확인.
    // 검색이 멈추거나 시간이 끝나면 false, 작업 화면이 연속으로 안 보이면(튕김) true
    bool WatchWorkScreen(IntPtr win, DateTime deadline, CancellationToken t)
    {
        long clicks = engine.Latest.Clicks;
        var lastClick = DateTime.MinValue;
        var nextCheck = DateTime.Now.AddSeconds(WorkCheckSec);
        int missing = 0;
        while (engine.Running && DateTime.Now < deadline)
        {
            Wait(200, t);
            if (engine.Latest.Clicks != clicks) { clicks = engine.Latest.Clicks; lastClick = DateTime.Now; missing = 0; }
            if (DateTime.Now < nextCheck || DateTime.Now - lastClick < TimeSpan.FromSeconds(AfterClickQuietSec)) continue;
            nextCheck = DateTime.Now.AddSeconds(WorkCheckSec);
            missing = WorkShown(win) ? 0 : missing + 1;
            if (missing >= WorkMissingLimit && engine.Running) return true;
        }
        return false;
    }

    void StopEngine()
    {
        engine.Stop();
        for (int i = 0; i < 50 && engine.Running; i++) Thread.Sleep(20);
    }

    // 떠 있는 그림문자를 디스코드로 보내고 답장을 입력.
    // 통과해서 작업 화면이 보이면 true, 통과했는데 작업 화면이 안 보이면 false, 못 푼 채 시간이 끝나면 null
    bool? SolvePicture(IntPtr win, DateTime deadline, CancellationToken t)
    {
        Wait(300, t); // 그림이 다 그려질 시간

        if (!bot.Configured)
        {
            alert("🔐 그림문자가 떴어요. 디스코드 봇이 없어서 직접 입력하기를 기다려요");
            while (PictureShown(win)) { if (DateTime.Now > deadline) return null; Wait(500, t); }
            for (var until = DateTime.Now.AddSeconds(10); DateTime.Now < until; Wait(100, t))
                if (WorkShown(win)) return true;
            return false;
        }

        log("🔐 그림문자 → 디스코드로 보냈어요. 답장을 기다려요");
        string last = bot.Send("🔐 그림문자가 떴어요. 보이는 글자를 답장해 주세요  ('다시' = 새로 찍어 보내기)", Shot(), everyone: true);
        var waitingSince = DateTime.Now;
        int wrong = 0, readErrors = 0;
        while (DateTime.Now < deadline)
        {
            Wait(1000, t);
            if (DateTime.Now - waitingSince > TimeSpan.FromSeconds(ReplyRemindSec))
            {
                // 안전장치: 답장이 계속 없으면 알림음과 함께 다시 알림
                alert($"⏳ 그림문자 답장을 {(int)(DateTime.Now - waitingSince).TotalSeconds}초째 기다리고 있어요. {(int)(deadline - DateTime.Now).TotalSeconds}초 뒤엔 다시 입장해요.");
                waitingSince = DateTime.Now;
            }

            (string Id, string Text)? reply;
            try { reply = bot.NextReply(last); readErrors = 0; }
            catch (Exception ex) when (ex is not OperationCanceledException || !t.IsCancellationRequested)
            {
                // 잠깐 인터넷이 끊기는 정도는 참고, 계속 안 되면 멈춤
                if (++readErrors >= 15) throw new InvalidOperationException("디스코드 답장을 계속 못 읽어서 멈췄어요: " + ex.Message);
                log("디스코드 답장 읽기 실패, 다시 시도: " + ex.Message);
                continue;
            }
            if (reply is not { } r) continue;
            last = r.Id;
            waitingSince = DateTime.Now;
            if (r.Text == "다시") { last = bot.Send("📷 지금 화면이에요", Shot()); continue; }

            string answer = string.Concat(r.Text.Where(char.IsLetterOrDigit));
            log($"디스코드 답장 '{answer}' 입력");
            Click(win, "input");
            Wait(150, t);
            Native.TypeText(answer);
            Wait(150, t);
            Click(win, "submit");
            if (AfterSubmit(win, t) is { } passed)
            {
                if (passed) Task.Run(() => { try { bot.Send("✅ 통과! 목표 찾는 중이에요"); } catch { /* 알림 실패해도 진행에는 상관없음 */ } });
                return passed;
            }
            last = bot.Send("❌ 통과 못 했어요. 지금 보이는 글자를 다시 보내 주세요", Shot(), everyone: true);
            if (++wrong % 3 == 0) alert($"그림문자를 {wrong}번 연속 통과 못 했어요. 입력칸/입력완료 위치가 맞는지 확인해 주세요.");
        }
        alert("⏰ 그림문자 답장이 없어서 시간이 다 됐어요. 다시 입장할게요.");
        return null;
    }

    // 입력완료 뒤: 고정 대기 없이 계속 읽다가 그림문자 창이 사라지고 작업 화면이 보이는 순간 true.
    // 3초가 지나도 그림문자가 그대로면 null(통과 못 함), 그림문자는 사라졌는데 10초가 지나도 작업 화면이 없으면 false
    bool? AfterSubmit(IntPtr win, CancellationToken t)
    {
        var start = DateTime.Now;
        while (true)
        {
            bool picture = PictureShown(win);
            if (!picture && WorkShown(win)) return true;
            var waited = DateTime.Now - start;
            if (picture && waited > TimeSpan.FromSeconds(3)) return null;
            if (!picture && waited > TimeSpan.FromSeconds(10)) return false;
            Wait(30, t);
        }
    }

    // 그림문자 창은 가운데에 떠서 가운데만 읽음. 창 전체를 읽으면 글자 인식이 탭·주소창 같은 일부 줄만 돌려주고
    // 그림문자 제목을 빠뜨리는 경우가 있음 (다른 PC에서 진단 기록으로 확인, 가운데만 읽으면 매번 찾음)
    static bool PictureShown(IntPtr win) => ReadWindow(win, PictureArea) is { } lines && TextFinder.ContainsAny(lines, [PictureWord]);

    // 진행 버튼 뒤 다음 화면: 그림문자면 PictureWord, 작업 화면이면 WorkWord, 시간이 지나면 null (그림문자 우선)
    string? WaitForNextScreen(IntPtr win, int seconds, CancellationToken t)
    {
        var until = DateTime.Now.AddSeconds(seconds);
        while (true)
        {
            if (PictureShown(win)) return PictureWord;
            if (WorkShown(win)) return WorkWord;
            if (DateTime.Now > until) return null;
            Wait(300, t);
        }
    }

    bool WaitForPicture(IntPtr win, int seconds, CancellationToken t)
    {
        for (var until = DateTime.Now.AddSeconds(seconds); ; Wait(300, t))
        {
            if (PictureShown(win)) return true;
            if (DateTime.Now > until) return false;
        }
    }

    // words 중 하나가 창에 보일 때까지 기다림 (앞에 쓴 글자 우선). 보인 글자, 시간이 지나면 null
    string? WaitForText(IntPtr win, string[] words, int seconds, CancellationToken t)
    {
        var until = DateTime.Now.AddSeconds(seconds);
        while (true)
        {
            if (ReadWindow(win) is { } lines && words.FirstOrDefault(w => TextFinder.ContainsAny(lines, [w])) is { } found) return found;
            if (DateTime.Now > until) return null;
            Wait(300, t);
        }
    }

    // 작업 화면인지: 안내 글자은 창 오른쪽 위에 있어서 거기만 먼저 읽고(빠름), 없으면 창 전체
    static bool WorkShown(IntPtr win) =>
        ReadWindow(win, WorkCorner) is { } corner && TextFinder.ContainsAny(corner, [WorkWord])
        || ReadWindow(win) is { } all && TextFinder.ContainsAny(all, [WorkWord]);

    static readonly Rect WorkCorner = new(0.55, 0, 0.45, 0.3);   // 창 기준 비율: 오른쪽 45%, 위 30%
    static readonly Rect PictureArea = new(0.15, 0.1, 0.7, 0.8); // 그림문자 창은 가운데에 뜸

    // 창 글자 읽기 (part: 창 기준 비율 영역, 없으면 전체). 창이 닫혔으면 멈춤
    static List<IList<(string Text, Rect Box)>>? ReadWindow(IntPtr win, Rect? part = null)
    {
        if (!Native.IsWindow(win)) throw new InvalidOperationException("작업 창이 닫혀서 멈췄어요.");
        var r = Native.WindowBounds(win);
        if (part is { } p)
            r = new Int32Rect(r.X + (int)(r.Width * p.X), r.Y + (int)(r.Height * p.Y), (int)(r.Width * p.Width), (int)(r.Height * p.Height));
        var vs = Native.VirtualScreen;
        int x0 = Math.Max(r.X, vs.X), y0 = Math.Max(r.Y, vs.Y);
        var cap = new Int32Rect(x0, y0, Math.Min(r.X + r.Width, vs.X + vs.Width) - x0, Math.Min(r.Y + r.Height, vs.Y + vs.Height) - y0);
        if (cap.Width <= 0 || cap.Height <= 0) return null;
        return TextFinder.Read(Native.Capture(cap), cap.Width, new Int32Rect(0, 0, cap.Width, cap.Height));
    }

    // 진단: 감지에 실패한 순간 프로그램이 본 화면(screen.png)과 창을 직접 찍은 화면(window.png), 각각 읽은 글자를
    // 실행 파일 옆 diag 폴더에 남김. 실패 원인(빈 화면 / 옛날 화면 / 글자 오인식)을 가리려는 용도라 오류는 무시
    void SaveDiag(IntPtr win, string why)
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "diag", DateTime.Now.ToString("MMdd_HHmmss"));
            Directory.CreateDirectory(dir);
            var text = new System.Text.StringBuilder();
            var r = Native.WindowBounds(win);
            var fg = Native.GetForegroundWindow();
            text.AppendLine(why);
            text.AppendLine($"창 {r.X},{r.Y} {r.Width}x{r.Height} / 전체 화면 {Native.VirtualScreen}");
            text.AppendLine($"맨 앞 창: {(fg == win ? "작업 창" : Native.WindowTitle(fg))}");

            var vs = Native.VirtualScreen;
            int x0 = Math.Max(r.X, vs.X), y0 = Math.Max(r.Y, vs.Y);
            var cap = new Int32Rect(x0, y0, Math.Min(r.X + r.Width, vs.X + vs.Width) - x0, Math.Min(r.Y + r.Height, vs.Y + vs.Height) - y0);
            if (cap.Width > 0 && cap.Height > 0)
            {
                var px = Native.Capture(cap);
                SavePng(Path.Combine(dir, "screen.png"), px, cap.Width, cap.Height);
                AppendRead(text, "화면 캡처", TextFinder.Read(px, cap.Width, new Int32Rect(0, 0, cap.Width, cap.Height)));
                AppendRead(text, "화면 캡처 가운데", ReadWindow(win, PictureArea));
            }
            if (Native.CaptureWindow(win) is { } w)
            {
                SavePng(Path.Combine(dir, "window.png"), w.Bgra, w.W, w.H);
                AppendRead(text, "창 직접 캡처", TextFinder.Read(w.Bgra, w.W, new Int32Rect(0, 0, w.W, w.H)));
            }
            else text.AppendLine("\n[창 직접 캡처] 실패");
            File.WriteAllText(Path.Combine(dir, "ocr.txt"), text.ToString());
            log($"진단 기록 저장: diag\\{Path.GetFileName(dir)}");
        }
        catch (Exception e) { log("진단 기록 실패: " + e.Message); }

        static void AppendRead(System.Text.StringBuilder sb, string name, List<IList<(string Text, Rect Box)>>? lines)
        {
            sb.AppendLine($"\n[{name}] 문자를입력={(lines != null && TextFinder.ContainsAny(lines, [PictureWord]))} 목표선택={(lines != null && TextFinder.ContainsAny(lines, [WorkWord]))}");
            if (lines == null) { sb.AppendLine("(글자 인식 불가)"); return; }
            foreach (var l in lines) sb.AppendLine(string.Join(" ", l.Select(x => x.Text)));
        }

        static void SavePng(string path, byte[] bgra, int w, int h)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Native.ToBitmap(bgra, w, h)));
            using var f = File.Create(path);
            enc.Save(f);
        }
    }

    byte[] Shot()
    {
        var a = s.Spots["picture"];
        var r = new Int32Rect(a[0], a[1], a[2], a[3]);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Native.ToBitmap(Native.Capture(r), r.Width, r.Height)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    // 링크로 크롬 새 창을 열고, 등록한 위치·크기로 옮김
    IntPtr Open(CancellationToken t)
    {
        var before = Native.ChromeWindows();
        Process.Start(new ProcessStartInfo("chrome.exe", $"--new-window \"{s.Link}\"") { UseShellExecute = true });
        for (int i = 0; i < 50; i++)
        {
            Wait(200, t);
            var added = Native.ChromeWindows();
            added.ExceptWith(before);
            if (added.Count == 0) continue;
            var h = added.First();
            var r = s.Window!;
            Native.ShowWindow(h, Native.SW_RESTORE);
            Native.SetWindowPos(h, IntPtr.Zero, r[0], r[1], r[2], r[3], 0x0004); // SWP_NOZORDER
            if (s.WindowMaximized) Native.ShowWindow(h, Native.SW_MAXIMIZE);
            Native.SetForegroundWindow(h);
            return h;
        }
        throw new InvalidOperationException("크롬 새 창이 열리지 않았어요.");
    }

    // 이전 창 닫기. "사이트에서 나가시겠습니까?"가 뜨면 Enter(나가기)
    static void Close(IntPtr h, CancellationToken t)
    {
        if (h == IntPtr.Zero || !Native.IsWindow(h)) return;
        Native.PostMessage(h, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        for (int i = 0; i < 15 && Native.IsWindow(h); i++) Wait(200, t);
        if (!Native.IsWindow(h)) return;
        Native.SetForegroundWindow(h);
        Native.PressEnter();
        for (int i = 0; i < 15 && Native.IsWindow(h); i++) Wait(200, t);
        if (Native.IsWindow(h)) throw new InvalidOperationException("이전 작업 창이 닫히지 않았어요. 화면을 확인해 주세요.");
    }

    // 등록한 지점 클릭. 다른 창이 가리고 있으면 멈춤 (엉뚱한 곳을 누르지 않게)
    void Click(IntPtr win, string key)
    {
        var p = s.Spots[key];
        if (Native.RootWindowAt(p[0], p[1]) != win)
            throw new InvalidOperationException($"'{SpotList.First(x => x.Key == key).Label}' 위치를 다른 창이 가리고 있어서 멈췄어요.");
        Native.Click(p[0], p[1], restoreCursor: false);
    }

    static void Wait(int ms, CancellationToken t)
    {
        if (t.WaitHandle.WaitOne(ms)) throw new OperationCanceledException(t);
    }
}
