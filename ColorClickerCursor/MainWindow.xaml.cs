using System.Collections.ObjectModel;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    CancellationTokenSource? countdown; // 버튼으로 시작할 때 3초 카운트다운
    CancellationTokenSource? pixelRun;  // 픽셀 클릭 감시 중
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
        TargetPanel.UseCursorScope();
        PopupPanel.HideRegionCard();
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
            case HK_REGION:
                ShowStatus("커서 버전은 구역을 지정하지 않아요. 검색할 화면 위에 마우스를 두고 F8을 누르세요.");
                break;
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

    // 커서 버전은 팝업 설정 없이 켜기/끄기만 (어둡게 덮는 팝업 → 아래쪽 버튼)
    void UpdatePopupMode()
    {
        ChangeCard.Visibility = PopupPanel.Visibility = Visibility.Collapsed;
        PopupClickText.Text = popupClick is { } p ? $"({p.X}, {p.Y})" : "없음";
    }

    protected override void OnClosed(EventArgs e)
    {
        engine.Stop();
        pixelRun?.Cancel();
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

    // 커서 버전: 지점 대신 버튼 글자를 적어 둠 (위치는 F8 누를 때 찾음)
    void AddStep_Click(object sender, RoutedEventArgs e) => AddKeywordStep(StepKeywordBox, steps, 100);

    void AddPreStep_Click(object sender, RoutedEventArgs e)
    {
        if (AddKeywordStep(PreKeywordBox, preSteps, 300)) PreStepsCheck.IsChecked = true;
    }

    bool AddKeywordStep(TextBox box, ObservableCollection<StepSettings> list, int delay)
    {
        if (TextFinder.Normalize(box.Text).Length == 0) { ShowStatus("버튼에 쓰인 글자를 입력하세요 (예: 좌석선택완료)"); return false; }
        list.Add(new StepSettings { Keyword = box.Text.Trim(), DelayMs = delay });
        box.Text = "";
        SaveSettings();
        return true;
    }

    void KeywordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (sender == StepKeywordBox) AddStep_Click(sender, e);
        else AddPreStep_Click(sender, e);
    }

    // F8 누를 때 읽은 창 글자에서 각 단계의 버튼 위치를 찾음 (창 왼쪽 위 기준).
    // 지금 못 읽는 버튼(비활성이라 흐린 글자 등)은 실행 중에 찾도록 글자만 넘김. 글자 인식 자체가 안 되면 null과 오류
    Step[]? LocateSteps(IEnumerable<StepSettings> list, List<IList<(string Text, Rect Box)>>? lines,
        Int32Rect cap, Int32Rect win, string what, out string? error)
    {
        error = null;
        var result = new List<Step>();
        foreach (var s in list)
        {
            int delay = Math.Max(0, s.DelayMs);
            if (s.Keyword is not { Length: > 0 } k) { result.Add(new Step(s.X - win.X, s.Y - win.Y, delay)); continue; }
            if (!TextFinder.Available) { error = $"{what}: 이 PC는 글자 인식이 없어 버튼 글자로 찾을 수 없어요"; return null; }
            // 같은 글자가 여러 곳이면 창 오른쪽 아래에 가까운 것
            if (lines != null && TextFinder.FindButton(lines, TextFinder.Normalize(k), new Point(cap.Width, cap.Height)) is { } p)
            {
                result.Add(new Step(cap.X + (int)p.X - win.X, cap.Y + (int)p.Y - win.Y, delay));
                AddLog($"'{k}' 버튼 위치 ({cap.X + (int)p.X}, {cap.Y + (int)p.Y})");
            }
            else
            {
                result.Add(new Step(0, 0, delay, TextFinder.Normalize(k)));
                AddLog($"'{k}' 버튼은 지금 글자가 흐려서, 실행 중에 나타나면 찾아서 누릅니다");
            }
        }
        return result.ToArray();
    }

    // 실행 중에 창 글자를 읽어 버튼 찾기 (작업 스레드에서 호출). 창 왼쪽 위 기준 좌표
    static (int X, int Y)? FindTextInWindow(IntPtr window, string keyword)
    {
        var win = Native.WindowBounds(window);
        var vs = Native.VirtualScreen;
        int x0 = Math.Max(win.X, vs.X), y0 = Math.Max(win.Y, vs.Y);
        var cap = new Int32Rect(x0, y0, Math.Min(win.X + win.Width, vs.X + vs.Width) - x0, Math.Min(win.Y + win.Height, vs.Y + vs.Height) - y0);
        if (cap.Width <= 0 || cap.Height <= 0) return null;
        var shot = Native.Capture(cap);
        if (TextFinder.Read(shot, cap.Width, new Int32Rect(0, 0, cap.Width, cap.Height)) is not { } lines) return null;
        if (TextFinder.FindButton(lines, keyword, new Point(cap.Width, cap.Height)) is not { } p) return null;
        return (cap.X + (int)p.X - win.X, cap.Y + (int)p.Y - win.Y);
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

    void Start_Click(object sender, RoutedEventArgs e) => ToggleRun(fromHotkey: false);

    // F8은 그 순간 커서 위치 기준. 버튼으로 시작하면 커서가 이 창 위에 있으니 3초 동안 옮길 시간을 줌
    async void ToggleRun(bool fromHotkey = true)
    {
        if (overlayOpen) return;
        if (countdown != null) { countdown.Cancel(); return; }
        if (pixelRun != null) { pixelRun.Cancel(); return; }
        if (engine.Running) { engine.Stop(); AddLog("■ 정지"); return; }

        bool pixel = Tabs.SelectedItem == PixelTab; // 픽셀 클릭 탭을 열어 두면 색 검색 대신 픽셀 클릭
        string? error = null;
        var target = pixel ? null : TargetPanel.Build("목표", out error);
        if (!pixel && target == null) { Tabs.SelectedIndex = 0; ShowStatus(error!); return; }
        bool usePre = !pixel && PreStepsCheck.IsChecked == true;
        if (usePre && preSteps.Count == 0) { Tabs.SelectedIndex = 1; ShowStatus("검색 전 동작: 클릭 지점을 추가하거나 체크를 끄세요"); return; }

        if (!fromHotkey)
        {
            countdown = new CancellationTokenSource();
            try
            {
                for (int i = 3; i > 0; i--)
                {
                    ShowStatus($"{i}초 뒤 시작 — {(pixel ? "누를 곳에" : "검색할 화면 위에")} 마우스를 올려 두세요 (다시 누르면 취소)");
                    await Task.Delay(1000, countdown.Token);
                }
            }
            catch (TaskCanceledException) { ShowStatus("시작을 취소했어요."); return; }
            finally { countdown = null; }
        }
        if (pixel) { StartPixel(); return; }

        // 커서 아래 창과, 그 창 안에서 커서가 있는 영역(배경이 이어진 범위) 찾기
        var (cx, cy) = Native.CursorPos();
        var window = Native.RootWindowAt(cx, cy);
        if (window == IntPtr.Zero || Native.IsOwnWindow(window))
        {
            ShowStatus("이 프로그램 창 말고, 검색할 화면(예: 좌석판) 위에 마우스를 두고 F8을 누르세요.");
            return;
        }
        var win = Native.WindowBounds(window);
        var vs = Native.VirtualScreen;
        int capX = Math.Max(win.X, vs.X), capY = Math.Max(win.Y, vs.Y);
        var cap = new Int32Rect(capX, capY,
            Math.Min(win.X + win.Width, vs.X + vs.Width) - capX, Math.Min(win.Y + win.Height, vs.Y + vs.Height) - capY);
        if (cap.Width <= 0 || cap.Height <= 0) { ShowStatus("검색할 창이 화면 밖에 있어요."); return; }
        var shot = Native.Capture(cap);
        if (AreaFinder.Find(shot, cap.Width, cap.Height, cx - cap.X, cy - cap.Y) is not { } a)
        {
            ShowStatus("커서 주변에서 검색할 영역을 찾지 못했어요. 좌석판 같은 화면의 빈 배경 위에 마우스를 두고 다시 눌러 주세요.");
            return;
        }
        var area = new Int32Rect(cap.X + a.X, cap.Y + a.Y, a.Width, a.Height); // 화면 좌표
        string title = Native.WindowTitle(window);
        TargetPanel.ShowDetected(area, new CroppedBitmap(Native.ToBitmap(shot, cap.Width, cap.Height), a), title);

        // 검색 전/후속 동작의 버튼 위치를 지금 창 글자에서 미리 찾아 둠 (실행 중엔 글자를 안 읽어서 빠름)
        var stepList = (usePre ? preSteps : Enumerable.Empty<StepSettings>()).Concat(steps);
        var lines = stepList.Any(s => s.Keyword is { Length: > 0 }) ? TextFinder.Read(shot, cap.Width, new Int32Rect(0, 0, cap.Width, cap.Height)) : null;
        var pre = usePre ? LocateSteps(preSteps, lines, cap, win, "검색 전 동작", out error) : [];
        if (pre == null) { Tabs.SelectedIndex = 1; ShowStatus(error!); return; }
        var post = LocateSteps(steps, lines, cap, win, "후속 동작", out error);
        if (post == null) { Tabs.SelectedIndex = 1; ShowStatus(error!); return; }

        // 커서 버전의 오류 팝업: 검색 창 전체를 보다가, 어둡게 덮는 팝업이 뜨면 글자는 안 읽고 아래쪽 버튼(확인)을 바로 누름
        // 덮개 없는 작은 팝업(창의 몇 %만 차지)도 잡히게 변화 기준을 낮게. 팝업인지는 모양으로 따로 판단함
        IPopupWatch? popup = PopupCheck.IsChecked == true ? new ChangeWatch { Region = cap, DimPopupButton = true, MinChangedRatio = 0.012 } : null;

        SaveSettings();
        engine.Start(new RunConfig
        {
            Target = target!,
            Window = window,
            TrackWindow = true,
            Area = new Int32Rect(area.X - win.X, area.Y - win.Y, area.Width, area.Height),
            Anchor = (cx - win.X, cy - win.Y),
            FindText = kw => FindTextInWindow(window, kw),
            Popup = popup,
            PreSteps = pre,
            Steps = post,
            IntervalMs = Ms(IntervalBox, 10, 1),
            VerifyMs = Ms(VerifyBox, 1500, 0),
            RestoreCursor = RestoreCheck.IsChecked == true,
            StopOnSuccess = StopOnSuccessCheck.IsChecked == true,
            WatchMinutes = WatchCheck.IsChecked == true ? Ms(WatchBox, 3, 1) : 0,
        });
        runStart = DateTime.Now;
        ShowStatus("검색 중…");
        AddLog($"▶ 시작 — '{title}' 창, 커서 ({cx}, {cy}) 주변 {area.Width}×{area.Height} 영역");
        UpdateRunUi();
    }

    // 숫자 입력칸 값 (비었거나 잘못되면 기본값), 정리된 값을 다시 표시
    static int Ms(TextBox box, int fallback, int min)
    {
        int v = int.TryParse(box.Text, out int n) ? Math.Clamp(n, min, 600_000) : fallback;
        box.Text = v.ToString();
        return v;
    }

    // ---- 픽셀 클릭: 커서 아래 한 점의 색이 바뀌면 그 자리를 클릭 ----

    const int PixelMoveLimit = 3; // 커서가 이만큼(px) 넘게 움직이면 클릭 없이 멈춤

    void StartPixel()
    {
        var (x, y) = Native.CursorPos();
        if (Native.IsOwnWindow(Native.RootWindowAt(x, y))) { ShowStatus("이 창 말고, 누를 곳에 마우스를 두고 F8을 누르세요."); return; }
        pixelRun = new CancellationTokenSource();
        var token = pixelRun.Token;
        PixelAfter.Background = null;
        PixelResultText.Text = "감시 중…";
        runStart = DateTime.Now;
        ShowStatus($"픽셀 감시 중 ({x}, {y}) — 색이 바뀌면 바로 클릭");
        AddLog($"▶ 픽셀 클릭 시작 ({x}, {y})");
        UpdateRunUi();
        new Thread(() => WatchPixel(x, y, token)) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
    }

    void WatchPixel(int x, int y, CancellationToken token)
    {
        Native.timeBeginPeriod(1); // Sleep(1)이 실제로 1ms 정도가 되도록
        string status, detail = "";
        int before, after = -1;
        long checks = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (var probe = new PixelProbe())
        {
            before = probe.Read(x, y);
            Dispatcher.BeginInvoke(() => PixelBefore.Background = RgbBrush(before));
            while (true)
            {
                if (token.IsCancellationRequested) { status = "■ 픽셀 클릭 정지"; break; }
                var (cx, cy) = Native.CursorPos();
                if (Math.Abs(cx - x) > PixelMoveLimit || Math.Abs(cy - y) > PixelMoveLimit) { status = "마우스가 움직여서 클릭 없이 멈췄어요"; break; }

                int c = probe.Read(x, y);
                checks++;
                if (PixelProbe.Changed(before, c))
                {
                    long seen = System.Diagnostics.Stopwatch.GetTimestamp();
                    Native.Click(x, y, restoreCursor: false);
                    after = c;
                    status = $"✅ 픽셀 바뀜 → 클릭 ({x}, {y})";
                    detail = $"바뀐 걸 본 뒤 {System.Diagnostics.Stopwatch.GetElapsedTime(seen).TotalMilliseconds:0.0}ms 만에 클릭 · ";
                    break;
                }
                Thread.Sleep(1);
            }
        }
        Native.timeEndPeriod(1);
        detail += $"검사 {checks:N0}번, 평균 {clock.Elapsed.TotalMilliseconds / Math.Max(1, checks):0.0}ms 간격";
        Dispatcher.BeginInvoke(() =>
        {
            pixelRun = null;
            UpdateRunUi();
            ShowStatus(status);
            AddLog($"{status} · {detail}");
            PixelResultText.Text = detail;
            if (after >= 0) PixelAfter.Background = RgbBrush(after);
        });
    }

    static SolidColorBrush RgbBrush(int rgb) => new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    void UpdateRunUi()
    {
        bool on = engine.Running || pixelRun != null;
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
        if (!engine.Running && pixelRun == null) return;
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
        Notify($"✅ 실시간 좌석: 클릭 성공 ({x}, {y}) · {DateTime.Now:HH:mm:ss}", SystemSounds.Exclamation);
    }

    void OnPopup(PopupHit ph)
    {
        string what = ph.Click is { } p ? $"{ph.How}로 닫기 클릭 ({p.X}, {p.Y})" : "버튼을 못 찾아 클릭 안 함";
        AddLog("오류 팝업 → " + what + (ph.Timing.Length > 0 ? $" · {ph.Timing}" : ""));
        if (PopupAlertCheck.IsChecked != true || DateTime.Now - lastPopupAlert < TimeSpan.FromSeconds(10)) return; // 같은 팝업 반복 시 알림 폭탄 방지
        lastPopupAlert = DateTime.Now;
        Notify($"⚠️ 실시간 좌석: 오류 팝업 감지 → {what} · {DateTime.Now:HH:mm:ss}", SystemSounds.Asterisk);
    }

    // 안전장치: 화면 이상, 오류로 멈춤
    void OnProblem(string problem)
    {
        ShowStatus(problem);
        AddLog("⚠️ " + problem);
        Notify($"🚨 실시간 좌석: {problem} · {DateTime.Now:HH:mm:ss}", SystemSounds.Hand);
    }

    async void TestNotify_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(WebhookBox.Text)) { ShowStatus("알림 받을 주소를 먼저 입력하세요"); return; }
        ShowStatus("테스트 알림 보내는 중…");
        ShowStatus(await Notifier.Send(WebhookBox.Text, "🔔 실시간 좌석 테스트 알림") is { } err ? "전송 실패: " + err : "테스트 알림을 보냈습니다");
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
