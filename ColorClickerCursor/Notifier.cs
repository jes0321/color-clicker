using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ColorClicker;

// 디스코드 웹훅 / 텔레그램 봇 / ntfy 주소로 메시지 전송
static class Notifier
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // 실패하면 오류 메시지, 성공하면 null
    public static async Task<string?> Send(string url, string message)
    {
        url = url.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "https:// 로 시작하는 주소를 입력하세요";
        HttpContent body =
            uri.Host.EndsWith("discord.com") || uri.Host.EndsWith("discordapp.com")
                ? new StringContent(JsonSerializer.Serialize(new { content = message }), Encoding.UTF8, "application/json")
            : uri.Host == "api.telegram.org"
                ? new FormUrlEncodedContent(new Dictionary<string, string> { ["text"] = message })
                : new StringContent(message, Encoding.UTF8, "text/plain"); // ntfy 등: 본문 그대로
        try
        {
            var res = await http.PostAsync(uri, body);
            return res.IsSuccessStatusCode ? null : $"HTTP {(int)res.StatusCode} {res.ReasonPhrase}";
        }
        catch (Exception ex) { return ex.Message; }
    }
}
