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
    public int IntervalMs { get; set; } = 10;
    public int VerifyMs { get; set; } = 1500;
    public bool StopOnSuccess { get; set; } = true;
    public bool RestoreCursor { get; set; }
    public bool WatchEnabled { get; set; } = true; // 정기 점검 (감시 화면이 크게 달라지면 알림)
    public int WatchMinutes { get; set; } = 3;
    public ReentrySettings Reentry { get; set; } = new();

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "mol_cancel_pro", "settings.json");

    // 프로그램 이름을 바꾸기 전에 쓰던 설정 폴더
    static readonly string OldFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "nol_cancel_program", "settings.json");

    // 저장된 설정 → 예전 이름 폴더의 설정 → 실행 파일 옆 settings.json(배포할 때 같이 넣은 설정) → 그것도 없으면 기본값
    public static Settings Load()
    {
        foreach (var path in new[] { FilePath, OldFilePath, Path.Combine(AppContext.BaseDirectory, "settings.json") })
        {
            if (!File.Exists(path)) continue;
            try { return RenameOldSpots(JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new()); }
            catch { /* 깨진 파일이면 다음 후보 */ }
        }
        return new();
    }

    // 예전 이름으로 저장된 위치를 새 이름으로 옮김 (등록해 둔 위치를 다시 지정하지 않아도 되게)
    public static Settings RenameOldSpots(Settings s)
    {
        foreach (var (old, now) in new[] { ("book", "go"), ("captcha", "picture") })
            if (s.Reentry.Spots.Remove(old, out var v)) s.Reentry.Spots.TryAdd(now, v);
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
