using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ColorClicker;

// 디스코드 봇: 채널에 글/사진을 보내고, 그 뒤에 사람이 쓴 답장을 읽음 (작업 스레드에서 호출)
sealed class DiscordBot(string token, string channelId)
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    const string Api = "https://discord.com/api/v10";

    public bool Configured => token.Length > 0 && channelId.Length > 0;

    // 보낸 메시지 id. everyone이면 앞에 @everyone을 붙여 모두에게 알림이 울리게 함 (봇에 '모든 사람 멘션하기' 권한 필요)
    public string Send(string text, byte[]? png = null, bool everyone = false)
    {
        string json = everyone
            ? JsonSerializer.Serialize(new { content = "@everyone " + text, allowed_mentions = new { parse = new[] { "everyone" } } })
            : JsonSerializer.Serialize(new { content = text });
        using var res = Call(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/channels/{channelId}/messages");
            if (png == null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            else
            {
                var file = new ByteArrayContent(png);
                file.Headers.ContentType = new("image/png");
                req.Content = new MultipartFormDataContent
                {
                    { new StringContent(json, Encoding.UTF8, "application/json"), "payload_json" },
                    { file, "files[0]", "picture.png" },
                };
            }
            return req;
        });
        using var doc = JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    // after 메시지 다음에 사람이 쓴 첫 글. 없으면 null
    public (string Id, string Text)? NextReply(string after)
    {
        using var res = Call(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/channels/{channelId}/messages?after={after}&limit=20"));
        using var doc = JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        return PickReply(doc.RootElement);
    }

    // 메시지 목록(최신이 앞)에서 봇이 아닌 사람의 가장 오래된 글
    public static (string Id, string Text)? PickReply(JsonElement messages)
    {
        foreach (var m in messages.EnumerateArray().Reverse())
        {
            if (m.GetProperty("author").TryGetProperty("bot", out var bot) && bot.GetBoolean()) continue;
            string text = m.GetProperty("content").GetString()?.Trim() ?? "";
            if (text.Length == 0)
                throw new InvalidOperationException("답장 글자를 읽을 수 없어요. Developer Portal → Bot에서 'Message Content Intent'를 켜 주세요.");
            return (m.GetProperty("id").GetString()!, text);
        }
        return null;
    }

    // 요청 보내기. 너무 자주 보내서 막히면(429) 기다렸다가 다시. 실패하면 이유를 담아 예외
    HttpResponseMessage Call(Func<HttpRequestMessage> make)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var req = make();
            req.Headers.TryAddWithoutValidation("Authorization", "Bot " + token);
            var res = http.Send(req);
            if (res.StatusCode == HttpStatusCode.TooManyRequests && attempt < 3)
            {
                double wait = res.Headers.RetryAfter?.Delta?.TotalSeconds ?? 1;
                res.Dispose();
                Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(wait, 0.2, 10)));
                continue;
            }
            if (res.IsSuccessStatusCode) return res;
            string why = (int)res.StatusCode switch
            {
                401 => "봇 토큰이 틀렸어요",
                403 => "봇이 그 채널에 글을 쓰거나 읽을 권한이 없어요",
                404 => "채널 ID가 틀렸어요",
                _ => $"HTTP {(int)res.StatusCode}",
            };
            res.Dispose();
            throw new InvalidOperationException("디스코드: " + why);
        }
    }
}
