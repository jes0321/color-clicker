using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ColorClicker;

public sealed class DetectorSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public List<string> Colors { get; set; } = new();
    public int Tolerance { get; set; } = 10;
    public bool HueEnabled { get; set; }
    public int Hue { get; set; } = 280;
    public int HueRange { get; set; } = 30;
    public int MinChroma { get; set; } = 40;
    public int MinSize { get; set; } = 3;
    public bool PriorityEnabled { get; set; }
    public int? PriorityX { get; set; }   // 화면 좌표
    public int? PriorityY { get; set; }
}

public sealed class StepSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public int DelayMs { get; set; } = 100;
    public string? Keyword { get; set; } // 커서 버전: 이 글자가 쓰인 버튼 (F8 누를 때 창에서 찾음)
    [JsonIgnore] public string Label => Keyword is { Length: > 0 } k ? $"'{k}' 버튼" : $"클릭  ({X}, {Y})";
}

public sealed class Settings
{
    public DetectorSettings Target { get; set; } = new() { HueEnabled = true };
    public DetectorSettings Popup { get; set; } = new();
    public bool PopupEnabled { get; set; }
    public bool PopupByChange { get; set; }      // true: 화면 변화로 감지, false: 버튼 색으로 찾기
    public int? PopupClickX { get; set; }        // 화면 변화 감지 시 클릭할 닫기 버튼 위치
    public int? PopupClickY { get; set; }
    public int PopupChangePercent { get; set; } = 5;
    public string PopupKeywords { get; set; } = "확인, 닫기, OK, 예"; // 글자 인식으로 찾을 버튼 글자 (앞이 우선)
    public bool PopupErrorOnly { get; set; }                          // 오류 문구가 있을 때만 팝업으로 봄
    public string PopupErrorWords { get; set; } = "이미, 실패, 오류, 불가, 초과, 다시";
    public bool PopupCloseX { get; set; }                             // 버튼 글자를 못 찾으면 오른쪽 위 X
    public bool PopupAlert { get; set; } = true;  // 오류 팝업이 뜨면 알림
    public bool PreStepsEnabled { get; set; }
    public List<StepSettings> PreSteps { get; set; } = new(); // 검색 전 동작 (클릭 후 DelayMs 대기)
    public List<StepSettings> Steps { get; set; } = new();
    public int IntervalMs { get; set; } = 10;
    public int VerifyMs { get; set; } = 1500;
    public bool StopOnSuccess { get; set; } = true;
    public bool RestoreCursor { get; set; }
    public string WebhookUrl { get; set; } = "";
    public bool WatchEnabled { get; set; } = true; // 정기 점검 (감시 화면이 크게 달라지면 알림)
    public int WatchMinutes { get; set; } = 3;

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ColorClickerCursor", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); } // 첫 실행이거나 파일이 깨졌으면 기본값
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
