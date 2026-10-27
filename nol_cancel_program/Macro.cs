using System.Diagnostics;

namespace ColorClicker;

// 마우스 입력 하나: 녹화 시작부터 T ms, Msg = WM_MOUSEMOVE 등, Data = 휠 양
public sealed record MouseEvent(int T, int Msg, int X, int Y, int Data = 0);

// 마우스 매크로: 이동·클릭·드래그·휠을 시간과 함께 녹화하고 같은 속도로 재생 (키보드는 녹화 안 함)
static class Macro
{
    const int MoveGapMs = 8; // 이동은 이 간격으로만 기록 (드래그 모양은 유지, 개수는 줄임)

    // 녹화 시작. 반환된 것을 Dispose하면 끝나고, 녹화된 입력은 events에 쌓임 (UI 스레드에서 호출)
    public static IDisposable Record(List<MouseEvent> events)
    {
        var clock = Stopwatch.StartNew();
        int lastMove = -MoveGapMs;
        return Native.HookMouse((msg, x, y, data) =>
        {
            int t = (int)clock.ElapsedMilliseconds;
            if (msg == Native.WM_MOUSEMOVE) { if (t - lastMove < MoveGapMs) return; lastMove = t; }
            events.Add(new MouseEvent(t, msg, x, y, data));
        });
    }

    // 녹화 앞뒤의 의미 없는 이동(녹화 버튼에서 크롬 창으로 가는 길 등)을 자르고 시간을 0부터로.
    // 첫 클릭/휠 바로 전 이동 하나는 남겨서 커서가 그 자리에서 시작하게 함
    public static List<MouseEvent> Clean(List<MouseEvent> events)
    {
        int first = events.FindIndex(e => e.Msg != Native.WM_MOUSEMOVE);
        if (first < 0) return [];
        int last = events.FindLastIndex(e => e.Msg != Native.WM_MOUSEMOVE);
        int start = Math.Max(0, first - 1);
        int t0 = events[start].T;
        return events.GetRange(start, last - start + 1).Select(e => e with { T = e.T - t0 }).ToList();
    }

    // 녹화한 속도 그대로 재생. 누르기/휠 위치가 allowed가 아니면(다른 창이 가림 등) 멈춤
    public static void Play(IReadOnlyList<MouseEvent> events, Func<int, int, bool> allowed, CancellationToken t)
    {
        Native.timeBeginPeriod(1);
        var held = new Dictionary<int, MouseEvent>(); // 누른 채인 버튼 (뗄 메시지 → 마지막 위치)
        try
        {
            var clock = Stopwatch.StartNew();
            foreach (var e in events)
            {
                int wait = e.T - (int)clock.ElapsedMilliseconds;
                if (t.WaitHandle.WaitOne(Math.Max(0, wait))) throw new OperationCanceledException(t);
                bool press = e.Msg is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN or Native.WM_MOUSEWHEEL or Native.WM_MOUSEHWHEEL;
                if (press && !allowed(e.X, e.Y)) throw new InvalidOperationException($"마우스 동작 재생 중 ({e.X}, {e.Y})를 다른 창이 가리고 있어서 멈췄어요.");
                Native.ReplayMouse(e.Msg, e.X, e.Y, e.Data);
                if (e.Msg is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN) held[e.Msg + 1] = e; // ...UP = DOWN + 1
                else held.Remove(e.Msg);
            }
        }
        finally
        {
            // 중간에 멈췄으면 누른 채인 버튼을 떼어 줌 (드래그 중에 멈춰도 버튼이 눌린 채로 남지 않게)
            foreach (var (up, e) in held) Native.ReplayMouse(up, e.X, e.Y, 0);
            Native.timeEndPeriod(1);
        }
    }
}
