using System.Collections.ObjectModel;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ColorClicker;

public partial class MainWindow : Window
{
    const int HK_REGION = 1, HK_COLOR = 2, HK_RUN = 3;

    readonly Engine engine = new();
    bool overlayOpen;
    (int X, int Y)? popupClick; // 화면 변화 감지에서 글자를 못 찾았을 때 누를 위치
    DateTime lastPopupAlert, runStart;
    bool wasRunning;
    readonly ObservableCollection<string> logItems = new();
    ReentrySettings reentry = new();
    CancellationTokenSource? reentryRun; // 재입장 반복 중
    readonly Dictionary<string, TextBlock> spotTexts = new();

    public MainWindow()
    {
        InitializeComponent();
        TargetPanel.Changed += SaveSettings;
        PopupPanel.Changed += SaveSettings;
        engine.Succeeded += (x, y) => Dispatcher.BeginInvoke(() => OnSuccess(x, y));
        engine.PopupDetected += ph => Dispatcher.BeginInvoke(() => OnPopup(ph));
        engine.Problem += msg => Dispatcher.BeginInvoke(() => OnProblem(msg));
        LogList.ItemsSource = logItems;
        Task.Run(() => { try { TextFinder.WarmUp(); } catch { /* 미리 돌리기 실패해도 실제 인식 때 다시 준비됨 */ } });

        var s = Settings.Load();
        TargetPanel.Load(s.Target);
        PopupPanel.Load(s.Popup);
        PopupCheck.IsChecked = s.PopupEnabled;
        PopupChangeRadio.IsChecked = s.PopupByChange;
        PopupColorRadio.IsChecked = !s.PopupByChange;
        if (s.PopupClickX is int cx && s.PopupClickY is int cy) popupClick = (cx, cy);
        ChangeSlider.Value = s.PopupChangePercent;
        KeywordsBox.Text = s.PopupKeywords;
        ErrorOnlyCheck.IsChecked = s.PopupErrorOnly;
        ErrorWordsBox.Text = s.PopupErrorWords;
        CloseXCheck.IsChecked = s.PopupCloseX;
        PopupAlertCheck.IsChecked = s.PopupAlert;
        OcrStatusText.Text = TextFinder.Available
            ? "이 PC에서 글자 인식을 쓸 수 있습니다."
            : "이 PC에는 Windows 글자 인식(한국어)이 없어 '못 찾으면 누를 위치'만 사용합니다. 설정 → 시간 및 언어 → 언어에서 한국어 기능을 추가하면 쓸 수 있습니다.";
        UpdatePopupMode();
        IntervalBox.Text = s.IntervalMs.ToString();
        VerifyBox.Text = s.VerifyMs.ToString();
        StopOnSuccessCheck.IsChecked = s.StopOnSuccess;
        RestoreCheck.IsChecked = s.RestoreCursor;
        WatchCheck.IsChecked = s.WatchEnabled;
        WatchBox.Text = s.WatchMinutes.ToString();
        reentry = s.Reentry;
        ReentryCheck.IsChecked = reentry.Enabled;
        LinkBox.Text = reentry.Link;
        LoadWaitBox.Text = reentry.LoadWaitMs.ToString();
        StepWaitBox.Text = reentry.StepWaitMs.ToString();
        CycleBox.Text = reentry.CycleSeconds.ToString();
        TokenBox.Password = reentry.BotToken;
        ChannelBox.Text = reentry.ChannelId;
        BuildSpotRows();
        UpdateReentryTexts();
        UpdateRunUi();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => { UpdateRunUi(); UpdateStatus(); };
        timer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd).AddHook(WndProc);
        Native.UseDarkTitleBar(hwnd);
        bool ok = Native.RegisterHotKey(hwnd, HK_REGION, Native.MOD_NOREPEAT, 0x75)  // F6
                & Native.RegisterHotKey(hwnd, HK_COLOR, Native.MOD_NOREPEAT, 0x76)   // F7
                & Native.RegisterHotKey(hwnd, HK_RUN, Native.MOD_NOREPEAT, 0x77);    // F8
        if (!ok) ShowStatus("일부 단축키(F6~F8)를 다른 프로그램이 사용 중이라 등록하지 못했습니다");
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_HOTKEY) return IntPtr.Zero;
        switch (wParam.ToInt32())
        {
            case HK_REGION: ActiveEditor.SelectRegion(); break;
            case HK_COLOR:
                if (ActiveEditor == PopupPanel && ChangeMode) PickPopupClick();
                else ActiveEditor.PickColor();
                break;
            case HK_RUN: ToggleRun(); break;
            case HK_MACRO: if (recording != null) StopRecording(); break;
        }
        handled = true;
        return IntPtr.Zero;
    }

    // 오류 팝업은 목표 찾는 구역을 그대로 감시하므로 F6/F7은 항상 목표 설정에 적용
    TargetEditor ActiveEditor => TargetPanel;

    bool ChangeMode => true; // 오류 팝업은 항상 화면 변화 + 글자 인식

    // ---- 오류 팝업 감지 방식 ----

    void PopupMode_Click(object sender, RoutedEventArgs e)
    {
        UpdatePopupMode();
        SaveSettings();
    }

    void PickPopupClick_Click(object sender, RoutedEventArgs e) => PickPopupClick();

    void ClearPopupClick_Click(object sender, RoutedEventArgs e)
    {
        popupClick = null;
        UpdatePopupMode();
        SaveSettings();
    }

    async void PickPopupClick()
    {
        var ov = await RunOverlay(OverlayWindow.Mode.Point, "팝업의 닫기(확인) 버튼을 클릭하세요");
        if (ov?.SelectedPoint is not { } p) return;
        popupClick = p;
        UpdatePopupMode();
        SaveSettings();
    }

    void UpdatePopupMode()
    {
        ChangeCard.Visibility = ChangeMode ? Visibility.Visible : Visibility.Collapsed;
        PopupPanel.RegionOnly = ChangeMode;
        PopupClickText.Text = popupClick is { } p ? $"({p.X}, {p.Y})" : "없음";
    }

    protected override void OnClosed(EventArgs e)
    {
        recording?.Dispose();
        reentryRun?.Cancel();
        engine.Stop();
        SaveSettings();
        base.OnClosed(e);
    }

    public void ShowStatus(string text) => StatusText.Text = text;

    public async Task<OverlayWindow?> RunOverlay(OverlayWindow.Mode mode, string hint)
    {
        if (overlayOpen || engine.Running) return null;
        overlayOpen = true;
        try
        {
            Hide();
            await Task.Delay(200); // 이 창이 화면에서 완전히 사라진 뒤 캡처
            var ov = new OverlayWindow(mode, hint);
            ov.ShowDialog();
            return ov;
        }
        finally
        {
            Show();
            Activate();
            overlayOpen = false;
        }
    }

    void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);

    // ---- 실행 ----

    void Start_Click(object sender, RoutedEventArgs e) => ToggleRun();

    void ToggleRun()
    {
        if (overlayOpen) return;
        if (reentryRun != null) { reentryRun.Cancel(); AddLog("■ 정지"); return; }
        if (engine.Running) { engine.Stop(); AddLog("■ 정지"); return; }

        var target = TargetPanel.Build("목표", out var error);
        if (target == null) { Tabs.SelectedIndex = 0; ShowStatus(error!); return; }
        // 재입장 때마다 새로 만들어야 해서(팝업 감시는 시작 화면을 기억함) 만드는 함수로 둠
        Func<IPopupWatch>? makePopup = null;
        if (PopupCheck.IsChecked == true)
        {
            if (!ChangeMode)
                makePopup = PopupPanel.Build("오류 팝업", out error) is { } d ? () => new ColorWatch(d) : null;
            else
            {
                var keywords = TextFinder.Available ? TextFinder.ParseKeywords(KeywordsBox.Text) : [];
                var errorWords = ErrorOnlyCheck.IsChecked == true ? TextFinder.ParseKeywords(ErrorWordsBox.Text) : [];
                bool closeX = CloseXCheck.IsChecked == true;
                if (keywords.Length == 0 && popupClick == null && !closeX) error = "오류 팝업: 버튼 글자, 누를 위치, X 버튼 중 하나는 있어야 합니다";
                else if (ErrorOnlyCheck.IsChecked == true && !TextFinder.Available) error = "오류 팝업: 이 PC는 글자 인식이 없어 '오류 문구 확인'을 쓸 수 없습니다";
                else if (ErrorOnlyCheck.IsChecked == true && errorWords.Length == 0) error = "오류 팝업: 오류 문구를 입력하거나 체크를 끄세요";
                else
                {
                    var region = target.Region; // 목표 찾는 구역 = 오류 팝업 감시 구역
                    var click = popupClick;
                    double ratio = ChangeSlider.Value / 100;
                    makePopup = () => new ChangeWatch
                    {
                        Region = region, Keywords = keywords, ErrorWords = errorWords,
                        ClickPoint = click, CloseX = closeX, MinChangedRatio = ratio,
                    };
                }
            }
            if (makePopup == null) { Tabs.SelectedItem = PopupTab; ShowStatus(error!); return; }
        }

        int interval = Ms(IntervalBox, 10, 1), verify = Ms(VerifyBox, 1500, 0);
        int watch = WatchCheck.IsChecked == true ? Ms(WatchBox, 3, 1) : 0;
        bool restore = RestoreCheck.IsChecked == true;
        Detector tgt = target;
        RunConfig Make(IntPtr window, bool stopOnSuccess) => new()
        {
            Target = tgt,
            Window = window,
            Popup = makePopup?.Invoke(),
            IntervalMs = interval,
            VerifyMs = verify,
            RestoreCursor = restore,
            StopOnSuccess = stopOnSuccess,
            WatchMinutes = watch,
        };

        SaveSettings();
        // 재입장: 성공 뒤에 창을 닫으면 안 되므로 성공하면 항상 멈춤
        if (ReentryCheck.IsChecked == true) { StartReentry(w => Make(w, stopOnSuccess: true)); return; }

        // 감시 구역 가운데에 있는 창 = 검색할 창. 다른 창이 덮은 곳은 누르지 않음
        var r = target.Region;
        var window = Native.RootWindowAt(r.X + r.Width / 2, r.Y + r.Height / 2);
        if (Native.IsOwnWindow(window)) { ShowStatus("이 프로그램 창이 감시 구역을 가리고 있어요. 창을 옆으로 옮겨 주세요."); return; }

        engine.Start(Make(window, StopOnSuccessCheck.IsChecked == true));
        runStart = DateTime.Now;
        ShowStatus("검색 중…");
        AddLog($"▶ 시작 — 검색 창: {Native.WindowTitle(window)}");
        UpdateRunUi();
    }

    // 숫자 입력칸 값 (비었거나 잘못되면 기본값), 정리된 값을 다시 표시
    static int Ms(TextBox box, int fallback, int min)
    {
        int v = int.TryParse(box.Text, out int n) ? Math.Clamp(n, min, 600_000) : fallback;
        box.Text = v.ToString();
        return v;
    }

    // ---- 재입장 (10분 제한 대응) ----

    DiscordBot Bot => new(TokenBox.Password.Trim(), ChannelBox.Text.Trim());

    void StartReentry(Func<IntPtr, RunConfig> make)
    {
        var r = reentry;
        string? missing = r.Link.Length == 0 ? "시작 페이지 링크를 넣어 주세요"
            : r.Window == null ? "크롬 창을 등록해 주세요"
            : Reentry.SpotList.FirstOrDefault(x => !x.Optional && !r.Spots.ContainsKey(x.Key)) is { Key: not null } m ? $"'{m.Label}' 위치를 지정해 주세요"
            : !TextFinder.Available ? "이 PC는 글자 인식이 없어서 그림문자 창을 알아볼 수 없어요"
            : null;
        if (missing != null) { Tabs.SelectedItem = ReentryTab; ShowStatus("재입장: " + missing); return; }

        var cts = reentryRun = new CancellationTokenSource();
        var runner = new Reentry(r, Bot, engine, make,
            log: msg => Dispatcher.BeginInvoke(() => { AddLog(msg); ShowStatus(msg); }),
            alert: msg => Dispatcher.BeginInvoke(() => OnProblem(msg)));
        runStart = DateTime.Now;
        AddLog("▶ 시작 — 재입장 모드");
        UpdateRunUi();
        var th = new Thread(() =>
        {
            string? problem = null;
            try { runner.Run(cts.Token); }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception ex) { problem = ex.Message; }
            Dispatcher.BeginInvoke(() =>
            {
                reentryRun = null;
                UpdateRunUi();
                if (problem != null) OnProblem(problem);
            });
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA); // 그림문자 사진(PNG) 만들 때 WPF 이미지 사용
        th.Start();
    }

    void BuildSpotRows()
    {
        foreach (var (key, label, region, optional) in Reentry.SpotList)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var pick = new Button { Content = "지정", Margin = new Thickness(8, 0, 0, 0) };
            pick.Click += (_, _) => PickSpot(key, label.Split("  (")[0], region);
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            if (optional)
            {
                var clear = new Button { Content = "지우기", Style = (Style)FindResource("IconButton"), Margin = new Thickness(8, 0, 0, 0) };
                clear.Click += (_, _) => { reentry.Spots.Remove(key); UpdateReentryTexts(); SaveSettings(); };
                DockPanel.SetDock(clear, Dock.Right);
                row.Children.Add(clear);
            }
            row.Children.Add(new TextBlock { Text = label, Width = 330, VerticalAlignment = VerticalAlignment.Center });
            var text = new TextBlock { Foreground = (Brush)FindResource("SubBrush"), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(text);
            spotTexts[key] = text;
            SpotPanel.Children.Add(row);
        }
    }

    async void PickSpot(string key, string name, bool region)
    {
        var ov = await RunOverlay(region ? OverlayWindow.Mode.Region : OverlayWindow.Mode.Point,
            region ? $"{name}: 그림 부분을 드래그하세요" : $"{name}: 누를 위치를 클릭하세요");
        if (region && ov?.SelectedRegion is { Width: > 0 } r) reentry.Spots[key] = [r.X, r.Y, r.Width, r.Height];
        else if (!region && ov?.SelectedPoint is { } p) reentry.Spots[key] = [p.X, p.Y];
        else return;
        UpdateReentryTexts();
        SaveSettings();
    }

    async void PickWindow_Click(object sender, RoutedEventArgs e)
    {
        var ov = await RunOverlay(OverlayWindow.Mode.Point, "작업할 크롬 창의 아무 곳이나 클릭하세요");
        if (ov?.SelectedPoint is not { } p) return;
        Hide(); // 다시 나타난 이 창이 그 자리를 가리지 않게 잠깐 숨기고 확인
        await Task.Delay(150);
        var h = Native.RootWindowAt(p.X, p.Y);
        Show();
        if (h == IntPtr.Zero || Native.IsOwnWindow(h)) { ShowStatus("크롬 창을 클릭해 주세요"); return; }
        var r = Native.RawRect(h);
        reentry.Window = [r.X, r.Y, r.Width, r.Height];
        reentry.WindowMaximized = Native.IsZoomed(h);
        UpdateReentryTexts();
        SaveSettings();
        ShowStatus("크롬 창 등록: " + Native.WindowTitle(h));
    }

    // ---- 마우스 동작 녹화 ----

    const int HK_MACRO = 4;
    IDisposable? recording;
    List<MouseEvent> recorded = new();

    void RecordMacro_Click(object sender, RoutedEventArgs e)
    {
        if (recording != null) { StopRecording(); return; }
        if (engine.Running || reentryRun != null) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!Native.RegisterHotKey(hwnd, HK_MACRO, Native.MOD_NOREPEAT, 0x78)) { ShowStatus("F9를 다른 프로그램이 쓰고 있어서 녹화를 끝낼 수 없어요"); return; } // F9
        recorded = new();
        try { recording = Macro.Record(recorded); }
        catch (Exception ex) { Native.UnregisterHotKey(hwnd, HK_MACRO); ShowStatus(ex.Message); return; }
        RecordButton.Content = "■ 녹화 끝 (F9)";
        ShowStatus("녹화 중 — 크롬 창에서 마우스로 동작한 뒤 F9를 누르세요");
    }

    void StopRecording()
    {
        recording?.Dispose();
        recording = null;
        Native.UnregisterHotKey(new WindowInteropHelper(this).Handle, HK_MACRO);
        RecordButton.Content = "녹화 시작";
        reentry.Macro = Macro.Clean(recorded);
        UpdateReentryTexts();
        SaveSettings();
        ShowStatus(reentry.Macro.Count > 0 ? "녹화를 저장했어요" : "클릭이나 휠 동작이 없어서 녹화하지 않았어요");
    }

    async void PlayMacro_Click(object sender, RoutedEventArgs e)
    {
        if (reentry.Macro.Count == 0 || recording != null || engine.Running || reentryRun != null) return;
        var cts = reentryRun = new CancellationTokenSource(); // 재생하는 동안 F8로 멈출 수 있게
        UpdateRunUi();
        try
        {
            for (int i = 3; i > 0; i--) { ShowStatus($"{i}초 뒤 재생 — 크롬 창을 등록한 위치에 두세요 (F8 = 멈춤)"); await Task.Delay(1000, cts.Token); }
            ShowStatus("재생 중…");
            var events = reentry.Macro;
            await Task.Run(() => Macro.Play(events, (x, y) => !Native.IsOwnWindow(Native.RootWindowAt(x, y)), cts.Token));
            ShowStatus("재생 끝");
        }
        catch (OperationCanceledException) { ShowStatus("재생을 멈췄어요"); }
        catch (Exception ex) { ShowStatus(ex.Message); }
        finally { reentryRun = null; UpdateRunUi(); }
    }

    void ClearMacro_Click(object sender, RoutedEventArgs e)
    {
        reentry.Macro = new();
        UpdateReentryTexts();
        SaveSettings();
    }

    void UpdateReentryTexts()
    {
        MacroText.Text = reentry.Macro.Count == 0 ? "없음"
            : $"동작 {reentry.Macro.Count}개 · {reentry.Macro[^1].T / 1000.0:0.0}초 (클릭 {reentry.Macro.Count(m => m.Msg is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN)}번, 휠 {reentry.Macro.Count(m => m.Msg is Native.WM_MOUSEWHEEL or Native.WM_MOUSEHWHEEL)}번)";
        WindowText.Text = reentry.Window is { } w ? $"({w[0]}, {w[1]})  {w[2]}×{w[3]}{(reentry.WindowMaximized ? "  최대화" : "")}" : "없음";
        foreach (var (key, text) in spotTexts)
            text.Text = !reentry.Spots.TryGetValue(key, out var a) ? "없음" : a.Length == 4 ? $"({a[0]}, {a[1]})  {a[2]}×{a[3]}" : $"({a[0]}, {a[1]})";
    }

    async void TestBot_Click(object sender, RoutedEventArgs e)
    {
        var bot = Bot;
        if (!bot.Configured) { ShowStatus("봇 토큰과 채널 ID를 먼저 입력하세요"); return; }
        ShowStatus("디스코드로 보내는 중…");
        ShowStatus(await Task.Run(() => { try { bot.Send("🔔 mol_cancel_pro 연결 테스트"); return "디스코드로 보냈어요"; } catch (Exception ex) { return ex.Message; } }));
        SaveSettings();
    }

    void UpdateRunUi()
    {
        bool on = engine.Running || reentryRun != null;
        Tabs.IsEnabled = !on;
        StartButton.Content = on ? "■  정지   (F8)" : "▶  시작   (F8)";
        StartButton.Background = (Brush)FindResource(on ? "DangerBrush" : "AccentBrush");
        StateText.Text = on ? "실행 중" : "대기 중";
        StateDot.Fill = on ? new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x8C)) : (Brush)FindResource("SubBrush");
        if (wasRunning && !on && engine.Error == null) ShowStatus("멈춰 있습니다. 시작을 누르면 다시 검색합니다.");
        wasRunning = on;
    }

    void UpdateStatus()
    {
        var s = engine.Latest;
        ClicksText.Text = s.Clicks.ToString("N0");
        SuccessText.Text = s.Successes.ToString("N0");
        PopupsText.Text = s.Popups.ToString("N0");
        RefreshText.Text = s.Refreshes.ToString("N0");
        if (!engine.Running && reentryRun == null) return;
        if (engine.Running) ScanText.Text = $"화면 검사 시간 {s.ScanMs:F1}ms";
        ElapsedText.Text = (DateTime.Now - runStart).ToString(@"hh\:mm\:ss");
    }

    void ClearLog_Click(object sender, RoutedEventArgs e) => logItems.Clear();

    // 최근 기록 (오래 켜 둘 때 무슨 일이 있었는지 보려고). 최신이 위
    void AddLog(string msg)
    {
        logItems.Insert(0, $"{DateTime.Now:HH:mm:ss}   {msg}");
        while (logItems.Count > 300) logItems.RemoveAt(logItems.Count - 1);
    }

    // 알림음 + 디스코드 봇으로 메시지 전송 (봇이 없으면 알림음만). 결과는 기록에 남김
    // everyone: @everyone으로 알림 (목표 클릭 성공, 그림문자가 떴을 때만)
    async void Notify(string msg, SystemSound sound, bool everyone = false)
    {
        sound.Play();
        var bot = Bot;
        if (!bot.Configured) return;
        AddLog(await Task.Run(() => { try { bot.Send(msg, everyone: everyone); return "알림 보냄"; } catch (Exception ex) { return "알림 전송 실패: " + ex.Message; } }));
    }

    void OnSuccess(int x, int y)
    {
        ShowStatus($"클릭 성공 ({x}, {y})");
        AddLog($"✅ 성공 ({x}, {y})");
        Notify($"✅ mol_cancel_pro: 클릭 성공 ({x}, {y}) · {DateTime.Now:HH:mm:ss}", SystemSounds.Exclamation, everyone: true);
    }

    void OnPopup(PopupHit ph)
    {
        string what = ph.Click is { } p ? $"{ph.How}로 닫기 클릭 ({p.X}, {p.Y})" : "버튼을 못 찾아 클릭 안 함";
        AddLog("오류 팝업 → " + what + (ph.Timing.Length > 0 ? $" · {ph.Timing}" : ""));

        // 안전장치: 닫을 버튼을 못 찾았거나, 눌러도 팝업이 계속 뜨면 (짧은 시간에 여러 번) 알림
        popupTimes.Enqueue(DateTime.Now);
        while (DateTime.Now - popupTimes.Peek() > TimeSpan.FromSeconds(StuckWindowSec)) popupTimes.Dequeue();
        string? stuck = ph.Click == null ? "오류 팝업이 떴는데 닫을 버튼을 못 찾았어요. 화면을 확인해 주세요."
            : popupTimes.Count >= StuckCount ? $"오류 팝업을 {StuckWindowSec}초 안에 {popupTimes.Count}번 눌렀는데도 계속 떠요. 화면을 확인해 주세요."
            : null;
        if (stuck != null && DateTime.Now - lastStuckAlert > TimeSpan.FromSeconds(60))
        {
            lastStuckAlert = lastPopupAlert = DateTime.Now;
            OnProblem(stuck);
            return;
        }

        if (PopupAlertCheck.IsChecked != true || DateTime.Now - lastPopupAlert < TimeSpan.FromSeconds(10)) return; // 같은 팝업 반복 시 알림 폭탄 방지
        lastPopupAlert = DateTime.Now;
        Notify($"⚠️ mol_cancel_pro: 오류 팝업 감지 → {what} · {DateTime.Now:HH:mm:ss}", SystemSounds.Asterisk);
    }

    const int StuckCount = 4, StuckWindowSec = 15;
    readonly Queue<DateTime> popupTimes = new();
    DateTime lastStuckAlert;

    // 안전장치: 화면 이상, 오류로 멈춤, 기다려도 안 되는 일
    void OnProblem(string problem)
    {
        ShowStatus(problem);
        AddLog("⚠️ " + problem);
        Notify($"🚨 mol_cancel_pro: {problem} · {DateTime.Now:HH:mm:ss}", SystemSounds.Hand);
    }

    void SaveSettings()
    {
        try
        {
            reentry.Enabled = ReentryCheck.IsChecked == true;
            reentry.Link = LinkBox.Text.Trim();
            reentry.LoadWaitMs = Ms(LoadWaitBox, 3000, 0);
            reentry.StepWaitMs = Ms(StepWaitBox, 1000, 0);
            reentry.CycleSeconds = Ms(CycleBox, 570, 30);
            reentry.BotToken = TokenBox.Password.Trim();
            reentry.ChannelId = ChannelBox.Text.Trim();
            new Settings
            {
                Reentry = reentry,
                Target = TargetPanel.Save(),
                Popup = PopupPanel.Save(),
                PopupEnabled = PopupCheck.IsChecked == true,
                PopupByChange = ChangeMode,
                PopupClickX = popupClick?.X,
                PopupClickY = popupClick?.Y,
                PopupChangePercent = (int)ChangeSlider.Value,
                PopupKeywords = KeywordsBox.Text,
                PopupErrorOnly = ErrorOnlyCheck.IsChecked == true,
                PopupErrorWords = ErrorWordsBox.Text,
                PopupCloseX = CloseXCheck.IsChecked == true,
                PopupAlert = PopupAlertCheck.IsChecked == true,
                IntervalMs = Ms(IntervalBox, 10, 1),
                VerifyMs = Ms(VerifyBox, 1500, 0),
                StopOnSuccess = StopOnSuccessCheck.IsChecked == true,
                RestoreCursor = RestoreCheck.IsChecked == true,
                WatchEnabled = WatchCheck.IsChecked == true,
                WatchMinutes = Ms(WatchBox, 3, 1),
            }.Save();
        }
        catch (Exception ex) { ShowStatus("설정 저장 실패: " + ex.Message); }
    }
}
