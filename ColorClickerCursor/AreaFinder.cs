using System.Windows;

namespace ColorClicker;

// 커서가 있는 "화면 영역"(예: 회색 좌석판) 자동 감지.
// 커서 바로 주변에서 가장 많이 보이는 색부터 시험해서, 넓게 이어지는 첫 색을 배경으로 보고
// 그 배경이 이어진 범위를 감싸는 사각형을 반환. 좌석처럼 작게 끊기는 색은 건너뜀.
// (가장 "넓은" 색을 고르면 좌석판보다 큰 바깥 페이지 바탕이 이겨서 범례까지 들어감)
// 배경이 다른 옆 패널(흰 범례 등)은 이어지지 않으므로 빠짐
public static class AreaFinder
{
    const int PatchRadius = 12;  // 커서 주변 이만큼에서 배경 후보 색을 고름
    const int Candidates = 4;    // 가장 흔한 색 몇 개를 시험할지
    const int Tolerance = 12;    // 같은 배경으로 볼 채널별 차이
    const int MinSide = 60;      // 이보다 작게 끊기면 배경이 아님 (좌석 하나 등)

    // bgra: 가로 w, 세로 h 버퍼. (cx, cy): 커서 위치(버퍼 기준). 못 찾으면 null
    public static Int32Rect? Find(byte[] bgra, int w, int h, int cx, int cy)
    {
        if (cx < 0 || cy < 0 || cx >= w || cy >= h) return null;
        int px0 = Math.Max(0, cx - PatchRadius), px1 = Math.Min(w - 1, cx + PatchRadius);
        int py0 = Math.Max(0, cy - PatchRadius), py1 = Math.Min(h - 1, cy + PatchRadius);

        // 주변에서 흔한 색 (채널을 32단계로 묶어 셈) → 각 색마다 커서에서 가장 가까운 픽셀을 시작점으로
        var counts = new Dictionary<int, (int N, int Seed, long Dist)>();
        for (int y = py0; y <= py1; y++)
            for (int x = px0; x <= px1; x++)
            {
                int i = (y * w + x) * 4, key = bgra[i] >> 3 | bgra[i + 1] >> 3 << 5 | bgra[i + 2] >> 3 << 10;
                long d = (long)(x - cx) * (x - cx) + (long)(y - cy) * (y - cy);
                counts[key] = counts.TryGetValue(key, out var v)
                    ? (v.N + 1, d < v.Dist ? y * w + x : v.Seed, Math.Min(d, v.Dist))
                    : (1, y * w + x, d);
            }

        var visited = new bool[w * h];
        var queue = new int[w * h];
        foreach (var (_, seed, _) in counts.Values.OrderByDescending(v => v.N).Take(Candidates))
        {
            Array.Clear(visited);
            var (_, box) = Fill(bgra, w, h, seed, visited, queue);
            if (box.Width >= MinSide && box.Height >= MinSide) return box;
        }
        return null;
    }

    // seed 색과 비슷한 픽셀이 상하좌우로 이어진 범위: 개수와 감싸는 사각형
    static (int Count, Int32Rect Box) Fill(byte[] bgra, int w, int h, int seed, bool[] visited, int[] queue)
    {
        int s = seed * 4, b0 = bgra[s], g0 = bgra[s + 1], r0 = bgra[s + 2];
        bool Same(int p) { int i = p * 4; return Math.Abs(bgra[i] - b0) <= Tolerance && Math.Abs(bgra[i + 1] - g0) <= Tolerance && Math.Abs(bgra[i + 2] - r0) <= Tolerance; }

        int head = 0, tail = 0, x0 = w, y0 = h, x1 = -1, y1 = -1;
        visited[seed] = true;
        queue[tail++] = seed;
        while (head < tail)
        {
            int p = queue[head++], x = p % w, y = p / w;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            if (x > 0 && !visited[p - 1] && Same(p - 1)) { visited[p - 1] = true; queue[tail++] = p - 1; }
            if (x + 1 < w && !visited[p + 1] && Same(p + 1)) { visited[p + 1] = true; queue[tail++] = p + 1; }
            if (y > 0 && !visited[p - w] && Same(p - w)) { visited[p - w] = true; queue[tail++] = p - w; }
            if (y + 1 < h && !visited[p + w] && Same(p + w)) { visited[p + w] = true; queue[tail++] = p + w; }
        }
        return (tail, new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
    }
}
