using System.Net.Http;
using System.Text;

namespace ColorClicker;

// ntfy 주소로 알림 보내기 (휴대폰 ntfy 앱에서 같은 이름을 구독)
static class Notifier
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // 실패하면 오류 메시지, 성공하면 null. urgent면 휴대폰에서 가장 크게 울림
    public static async Task<string?> Send(string url, string message, bool urgent = false)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "https:// 로 시작하는 ntfy 주소를 넣어 주세요 (예: https://ntfy.sh/내이름)";
        using var req = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(message, Encoding.UTF8, "text/plain") };
        if (urgent) req.Headers.Add("Priority", "urgent");
        try
        {
            using var res = await http.SendAsync(req);
            return res.IsSuccessStatusCode ? null : $"HTTP {(int)res.StatusCode} {res.ReasonPhrase}";
        }
        catch (Exception ex) { return ex.Message; }
    }
}
