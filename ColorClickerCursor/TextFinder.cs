using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ColorClicker;

// Windows 내장 글자 인식(OCR)으로 팝업 안의 버튼 글자(확인, 닫기 등) 위치 찾기
static class TextFinder
{
    static readonly OcrEngine? engine =
        OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("ko")) ?? OcrEngine.TryCreateFromUserProfileLanguages();

    public static bool Available => engine != null;

    // 첫 인식은 엔진 준비 때문에 느려서, 앱 시작 때 작은 그림으로 한 번 미리 돌려 둠
    public static void WarmUp()
    {
        if (engine == null) return;
        var px = new byte[64 * 32 * 4];
        Array.Fill(px, (byte)255);
        using var bmp = new SoftwareBitmap(BitmapPixelFormat.Bgra8, 64, 32, BitmapAlphaMode.Premultiplied);
        bmp.CopyFromBuffer(px.AsBuffer());
        engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();
    }

    public static string[] ParseKeywords(string text) =>
        text.Split(',').Select(k => string.Concat(k.Where(c => !char.IsWhiteSpace(c)))).Where(k => k.Length > 0).ToArray();

    // BGRA 버퍼(가로 width)의 box 영역 글자 읽기. 줄마다 단어와 위치 (버퍼 기준 좌표). 인식 불가면 null
    public static List<IList<(string Text, Rect Box)>>? Read(byte[] bgra, int width, Int32Rect box)
    {
        if (engine == null || box.Width <= 0 || box.Height <= 0) return null;
        int k = Math.Max(box.Width, box.Height) * 2 <= OcrEngine.MaxImageDimension ? 2 : 1; // 작은 UI 글자는 2배로 키워야 잘 읽힘
        if (Math.Max(box.Width, box.Height) * k > OcrEngine.MaxImageDimension) return null; // shortcut: 아주 큰 영역은 인식 안 함, 필요하면 나눠서 인식
        int w = box.Width * k, h = box.Height * k;
        var px = new byte[w * h * 4];
        // 부드럽게(선형 보간) 키움. 픽셀을 그대로 늘리면 한글을 잘못 읽음 (예: "이미" → "이다")
        for (int y = 0; y < h; y++)
        {
            double sy = Math.Clamp((y + 0.5) / k - 0.5, 0, box.Height - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, box.Height - 1);
            double fy = sy - y0;
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Clamp((x + 0.5) / k - 0.5, 0, box.Width - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, box.Width - 1);
                double fx = sx - x0;
                int a = Src(x0, y0), b = Src(x1, y0), c = Src(x0, y1), e = Src(x1, y1), d = (y * w + x) * 4;
                for (int ch = 0; ch < 3; ch++)
                    px[d + ch] = (byte)((bgra[a + ch] * (1 - fx) + bgra[b + ch] * fx) * (1 - fy) + (bgra[c + ch] * (1 - fx) + bgra[e + ch] * fx) * fy + 0.5);
                px[d + 3] = 255; // 화면 캡처는 알파가 0이라 불투명으로
            }
        }
        int Src(int x, int y) => ((box.Y + y) * width + box.X + x) * 4;
        using var bmp = new SoftwareBitmap(BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
        bmp.CopyFromBuffer(px.AsBuffer());
        var result = engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();
        return result.Lines.Select(l => (IList<(string, Rect)>)l.Words.Select(wd => (wd.Text, new Rect(
            box.X + wd.BoundingRect.X / k, box.Y + wd.BoundingRect.Y / k, wd.BoundingRect.Width / k, wd.BoundingRect.Height / k))).ToList()).ToList();
    }

    // 읽은 글자 전체(글자·숫자만)에 words 중 하나라도 있는지
    public static bool ContainsAny(IEnumerable<IList<(string Text, Rect Box)>> lines, string[] words)
    {
        string all = string.Concat(lines.SelectMany(l => l).Select(w => w.Text).SelectMany(t => t).Where(char.IsLetterOrDigit));
        return words.Any(w => all.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    // 글자·숫자만 남겨 줄 단위로 비교 (한글은 "확 인"처럼 끊기거나 "확인|"처럼 기호가 붙어 읽히기도 함).
    // 줄 전체가 버튼 글자와 같으면(=버튼) 우선, 다음은 앞에 적은 글자, 다음은 아래쪽
    public static Point? Pick(IEnumerable<IList<(string Text, Rect Box)>> lines, string[] keywords)
    {
        (int Score, int Kw, double Bottom)? bestKey = null;
        Rect bestBox = Rect.Empty;
        foreach (var words in lines)
            for (int kw = 0; kw < keywords.Length; kw++)
            {
                if (Locate(words, keywords[kw]) is not { } m) continue;
                var key = (m.Exact ? 2 : 1, -kw, m.Box.Bottom);
                if (bestKey == null || key.CompareTo(bestKey.Value) > 0) { bestKey = key; bestBox = m.Box; }
                break; // 이 줄은 앞에 적은 글자로 결정
            }
        return bestKey == null ? null : Center(bestBox);
    }

    // 버튼 하나 찾기: 그 글자만 정확히 있는 줄(=버튼)만 인정, 여러 개면 corner(예: 창 오른쪽 아래)에 가까운 것.
    // 긴 문장 속에 섞인 글자(안내문, 설정 문구 등)는 버튼이 아니므로 무시
    public static Point? FindButton(IEnumerable<IList<(string Text, Rect Box)>> lines, string keyword, Point corner)
    {
        (int Score, double Dist)? bestKey = null;
        Rect bestBox = Rect.Empty;
        foreach (var words in lines)
        {
            if (Locate(words, keyword) is not { Exact: true } m) continue; // 기호는 이미 빠져 있으므로 글자가 정확히 같을 때만 ("선택완료오류" 같은 문구는 버튼 아님)
            var key = (m.Exact ? 2 : 1, -(Center(m.Box) - corner).Length);
            if (bestKey == null || key.CompareTo(bestKey.Value) > 0) { bestKey = key; bestBox = m.Box; }
        }
        return bestKey == null ? null : Center(bestBox);
    }

    public static string Normalize(string text) => string.Concat(text.Where(char.IsLetterOrDigit));

    static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    // 한 줄에서 keyword 위치: 그 글자들을 덮는 단어들의 사각형, 줄 전체가 keyword인지, 줄 글자 수
    static (Rect Box, bool Exact, int LineLength)? Locate(IList<(string Text, Rect Box)> words, string keyword)
    {
        var joined = new StringBuilder();
        var owner = new List<int>(); // 글자마다 어느 단어에서 왔는지
        for (int i = 0; i < words.Count; i++)
            foreach (char ch in words[i].Text)
                if (char.IsLetterOrDigit(ch)) { joined.Append(ch); owner.Add(i); }
        string text = joined.ToString();
        int at = text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase);
        if (at < 0 || keyword.Length == 0) return null;
        var box = Rect.Empty;
        for (int c = at; c < at + keyword.Length; c++) box.Union(words[owner[c]].Box);
        return (box, text.Length == keyword.Length, text.Length);
    }
}
