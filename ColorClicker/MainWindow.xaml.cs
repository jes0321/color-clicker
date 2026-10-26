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
    readonly ObservableCollection<StepSettings> steps = new();
    readonly ObservableCollection<StepSettings> preSteps = new();
    bool overlayOpen;
    (int X, int Y)? popupClick; // 화면 변화 감지에서 글자를 못 찾았을 때 누를 위치
    DateTime lastPopupAlert, runStart;
    bool wasRunning;
    readonly ObservableCollection<string> logItems = new();

    public MainWindow()
    {
        InitializeComponent();
        StepList.ItemsSource = steps;
        PreStepList.ItemsSource = preSteps;
        steps.CollectionChanged += (_, _) => UpdateStepHint();
        preSteps.CollectionChanged += (_, _) => UpdateStepHint();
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
        foreach (var st in s.Steps) steps.Add(st);
        foreach (var st in s.PreSteps) preSteps.Add(st);
        PreStepsCheck.IsChecked = s.PreStepsEnabled;
        IntervalBox.Text = s.IntervalMs.ToString();
        VerifyBox.Text = s.VerifyMs.ToString();
        StopOnSuccessCheck.IsChecked = s.StopOnSuccess;
        RestoreCheck.IsChecked = s.RestoreCursor;
        WebhookBox.Text = s.WebhookUrl;
        WatchCheck.IsChecked = s.WatchEnabled;
        WatchBox.Text = s.WatchMinutes.ToString();
        UpdateStepHint();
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
        }
        handled = true;
        return IntPtr.Zero;
    }

    // F6/F7은 오류 팝업 탭을 보고 있으면 팝업 설정에, 아니면 목표 설정에 적용
    TargetEditor ActiveEditor => Tabs.SelectedIndex == 2 && PopupCheck.IsChecked == true ? PopupPanel : TargetPanel;

    bool ChangeMode => PopupChangeRadio.IsChecked == true;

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

    // ---- 검색 전 동작 / 후속 동작 ----

    async void AddStep_Click(object sender, RoutedEventArgs e)
    {
        var ov = await RunOverlay(OverlayWindow.Mode.Point, "목표 클릭 후 클릭할 지점을 선택하세요");
        if (ov?.SelectedPoint is not { } p) return;
        steps.Add(new StepSettings { X = p.X, Y = p.Y });
        SaveSettings();
    }

    async void AddPreStep_Click(object sender, RoutedEventArgs e)
    {
        var ov = await RunOverlay(OverlayWindow.Mode.Point, "검색 전에 클릭할 지점을 선택하세요 (새로고침 버튼 등)");
        if (ov?.SelectedPoint is not { } p) return;
        preSteps.Add(new StepSettings { X = p.X, Y = p.Y, DelayMs = 300 });
        PreStepsCheck.IsChecked = true;
        SaveSettings();
    }

    void RemoveStep_Click(object sender, RoutedEventArgs e)
    {
        var item = (StepSettings)((FrameworkElement)sender).Tag;
        if (!steps.Remove(item)) preSteps.Remove(item);
        SaveSettings();
    }

    void UpdateStepHint()
    {
        NoStepText.Visibility = steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoPreStepText.Visibility = preSteps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);

    // ---- 실행 ----

    void Start_Click(object sender, RoutedEventArgs e) => ToggleRun();

    void ToggleRun()
    {
        if (overlayOpen) return;
        if (engine.Running) { engine.Stop(); AddLog("■ 정지"); return; }

        var target = TargetPanel.Build("목표", out var error);
        if (target == null) { Tabs.SelectedIndex = 0; ShowStatus(error!); return; }
        IPopupWatch? popup = null;
        if (PopupCheck.IsChecked == true)
        {
            if (!ChangeMode)
                popup = PopupPanel.Build("오류 팝업", out error) is { } d ? new ColorWatch(d) : null;
            else
            {
                var keywords = TextFinder.Available ? TextFinder.ParseKeywords(KeywordsBox.Text) : [];
                var errorWords = ErrorOnlyCheck.IsChecked == true ? TextFinder.ParseKeywords(ErrorWordsBox.Text) : [];
                bool closeX = CloseXCheck.IsChecked == true;
                if (PopupPanel.Region.Width <= 0) error = "오류 팝업: 감시 구역을 선택하세요 (F6)";
                else if (keywords.Length == 0 && popupClick == null && !closeX) error = "오류 팝업: 버튼 글자, 누를 위치, X 버튼 중 하나는 있어야 합니다";
                else if (ErrorOnlyCheck.IsChecked == true && !TextFinder.Available) error = "오류 팝업: 이 PC는 글자 인식이 없어 '오류 문구 확인'을 쓸 수 없습니다";
                else if (ErrorOnlyCheck.IsChecked == true && errorWords.Length == 0) error = "오류 팝업: 오류 문구를 입력하거나 체크를 끄세요";
                else popup = new ChangeWatch
                {
                    Region = PopupPanel.Region, Keywords = keywords, ErrorWords = errorWords,
                    ClickPoint = popupClick, CloseX = closeX, MinChangedRatio = ChangeSlider.Value / 100,
                };
            }
            if (popup == null) { Tabs.SelectedIndex = 2; ShowStatus(error!); return; }
        }
        bool usePre = PreStepsCheck.IsChecked == true;
        if (usePre && preSteps.Count == 0) { Tabs.SelectedIndex = 1; ShowStatus("검색 전 동작: 클릭 지점을 추가하거나 체크를 끄세요"); return; }

        // 감시 구역 가운데에 있는 창 = 검색할 창. 다른 창이 덮은 곳은 누르지 않음
        var r = target.Region;
        var window = Native.RootWindowAt(r.X + r.Width / 2, r.Y + r.Height / 2);
        if (Native.IsOwnWindow(window)) { ShowStatus("이 프로그램 창이 감시 구역을 가리고 있어요. 창을 옆으로 옮겨 주세요."); return; }

        SaveSettings();
        engine.Start(new RunConfig
        {
            Target = target,
            Window = window,
            Popup = popup,
            PreSteps = usePre ? preSteps.Select(s => new Step(s.X, s.Y, Math.Max(0, s.DelayMs))).ToArray() : [],
            Steps = steps.Select(s => new Step(s.X, s.Y, Math.Max(0, s.DelayMs))).ToArray(),
            IntervalMs = Ms(IntervalBox, 10, 1),
            VerifyMs = Ms(VerifyBox, 1500, 0),
            RestoreCursor = RestoreCheck.IsChecked == true,
            StopOnSuccess = StopOnSuccessCheck.IsChecked == true,
            WatchMinutes = WatchCheck.IsChecked == true ? Ms(WatchBox, 3, 1) : 0,
        });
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

    void UpdateRunUi()
    {
        bool on = engine.Running;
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
        if (!engine.Running) return;
        ScanText.Text = $"화면 검사 시간 {s.ScanMs:F1}ms";
        ElapsedText.Text = (DateTime.Now - runStart).ToString(@"hh\:mm\:ss");
    }

    void ClearLog_Click(object sender, RoutedEventArgs e) => logItems.Clear();

    // 최근 기록 (오래 켜 둘 때 무슨 일이 있었는지 보려고). 최신이 위
    void AddLog(string msg)
    {
        logItems.Insert(0, $"{DateTime.Now:HH:mm:ss}   {msg}");
        while (logItems.Count > 300) logItems.RemoveAt(logItems.Count - 1);
    }

    // 알림음 + 주소가 있으면 메시지 전송. 결과는 기록에 남김
    async void Notify(string msg, SystemSound sound)
    {
        sound.Play();
        if (string.IsNullOrWhiteSpace(WebhookBox.Text)) return;
        AddLog(await Notifier.Send(WebhookBox.Text, msg) is { } err ? "알림 전송 실패: " + err : "알림 보냄");
    }

    void OnSuccess(int x, int y)
    {
        ShowStatus($"클릭 성공 ({x}, {y})");
        AddLog($"✅ 성공 ({x}, {y})");
        Notify($"✅ 구역 지정 대기: 클릭 성공 ({x}, {y}) · {DateTime.Now:HH:mm:ss}", SystemSounds.Exclamation);
    }

    void OnPopup(PopupHit ph)
    {
        string what = ph.Click is { } p ? $"{ph.How}로 닫기 클릭 ({p.X}, {p.Y})" : "버튼을 못 찾아 클릭 안 함";
        AddLog("오류 팝업 → " + what + (ph.Timing.Length > 0 ? $" · {ph.Timing}" : ""));
        if (PopupAlertCheck.IsChecked != true || DateTime.Now - lastPopupAlert < TimeSpan.FromSeconds(10)) return; // 같은 팝업 반복 시 알림 폭탄 방지
        lastPopupAlert = DateTime.Now;
        Notify($"⚠️ 구역 지정 대기: 오류 팝업 감지 → {what} · {DateTime.Now:HH:mm:ss}", SystemSounds.Asterisk);
    }

    // 안전장치: 화면 이상, 오류로 멈춤
    void OnProblem(string problem)
    {
        ShowStatus(problem);
        AddLog("⚠️ " + problem);
        Notify($"🚨 구역 지정 대기: {problem} · {DateTime.Now:HH:mm:ss}", SystemSounds.Hand);
    }

    async void TestNotify_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(WebhookBox.Text)) { ShowStatus("알림 받을 주소를 먼저 입력하세요"); return; }
        ShowStatus("테스트 알림 보내는 중…");
        ShowStatus(await Notifier.Send(WebhookBox.Text, "🔔 구역 지정 대기 테스트 알림") is { } err ? "전송 실패: " + err : "테스트 알림을 보냈습니다");
        SaveSettings();
    }

    void SaveSettings()
    {
        try
        {
            new Settings
            {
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
                Steps = steps.ToList(),
                PreSteps = preSteps.ToList(),
                PreStepsEnabled = PreStepsCheck.IsChecked == true,
                IntervalMs = Ms(IntervalBox, 10, 1),
                VerifyMs = Ms(VerifyBox, 1500, 0),
                StopOnSuccess = StopOnSuccessCheck.IsChecked == true,
                RestoreCursor = RestoreCheck.IsChecked == true,
                WebhookUrl = WebhookBox.Text.Trim(),
                WatchEnabled = WatchCheck.IsChecked == true,
                WatchMinutes = Ms(WatchBox, 3, 1),
            }.Save();
        }
        catch (Exception ex) { ShowStatus("설정 저장 실패: " + ex.Message); }
    }
}
