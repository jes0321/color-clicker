using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ColorClicker;

public sealed record ColorItem(Color Color)
{
    public Brush Brush => new SolidColorBrush(Color);
    public string Hex => $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";
    public int Rgb => Color.R << 16 | Color.G << 8 | Color.B;
}

// 감시 구역 + 찾을 색 편집 (목표 / 오류 팝업에 공통 사용)
public partial class TargetEditor : UserControl
{
    readonly ObservableCollection<ColorItem> colors = new();
    Int32Rect region;
    (int X, int Y)? priority; // 화면 좌표

    public event Action? Changed;

    public TargetEditor()
    {
        InitializeComponent();
        ColorList.ItemsSource = colors;
        colors.CollectionChanged += (_, _) => NoColorText.Visibility = colors.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RangeSlider.ValueChanged += (_, _) => UpdateHue();
        ChromaSlider.ValueChanged += (_, _) => UpdateHue();
        Wheel.HueChanged += UpdateHue;
    }

    MainWindow Host => (MainWindow)Window.GetWindow(this);

    public Int32Rect Region => region;

    // 화면 변화 감지에서는 구역만 쓰므로 색/우선 지점 설정을 숨김
    public bool RegionOnly
    {
        set => ColorCard.Visibility = PriorityRow.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
    }

    // 커서 버전의 목표: 구역은 F8 누를 때 자동으로 잡으므로 구역 선택/우선 지점을 숨김
    public bool CursorScope { get; private set; }

    public void UseCursorScope()
    {
        CursorScope = true;
        SelectRegionButton.Visibility = PriorityRow.Visibility = Visibility.Collapsed;
        CursorHint.Visibility = Visibility.Visible;
        RegionEmpty.Text = "F8을 누르면 잡힌 범위가 여기 표시됩니다";
    }

    // 커서 버전의 오류 팝업: 구역 없이 검색 창 전체를 보므로 구역 카드를 숨김
    public void HideRegionCard() => RegionCard.Visibility = Visibility.Collapsed;

    // 자동으로 잡은 범위를 미리보기에 표시 (저장하지 않음)
    public void ShowDetected(Int32Rect r, BitmapSource preview, string windowTitle)
    {
        RegionPreview.Source = preview;
        RegionEmpty.Visibility = Visibility.Collapsed;
        RegionText.Text = $"{windowTitle}  ·  {r.Width} × {r.Height}";
    }

    public void Load(DetectorSettings s)
    {
        foreach (var hex in s.Colors)
            if (TryParseHex(hex, out var c)) AddColor(c);
        ToleranceSlider.Value = s.Tolerance;
        HueCheck.IsChecked = s.HueEnabled;
        Wheel.Hue = s.Hue;
        RangeSlider.Value = s.HueRange;
        ChromaSlider.Value = s.MinChroma;
        MinSizeSlider.Value = s.MinSize;
        UpdateHue();
        PriorityCheck.IsChecked = s.PriorityEnabled;
        if (s.PriorityX is int px && s.PriorityY is int py) priority = (px, py);
        if (s.Width > 0 && s.Height > 0 && !CursorScope)
        {
            var r = new Int32Rect(s.X, s.Y, s.Width, s.Height);
            SetRegion(r, Native.ToBitmap(Native.Capture(r), r.Width, r.Height));
        }
        UpdatePriority();
    }

    public DetectorSettings Save() => new()
    {
        X = region.X, Y = region.Y, Width = region.Width, Height = region.Height,
        Colors = colors.Select(c => c.Hex).ToList(),
        Tolerance = (int)ToleranceSlider.Value,
        HueEnabled = HueCheck.IsChecked == true,
        Hue = (int)Math.Round(Wheel.Hue) % 360,
        HueRange = (int)RangeSlider.Value,
        MinChroma = (int)ChromaSlider.Value,
        MinSize = (int)MinSizeSlider.Value,
        PriorityEnabled = PriorityCheck.IsChecked == true,
        PriorityX = priority?.X,
        PriorityY = priority?.Y,
    };

    // fallback: 구역을 안 골랐을 때 대신 쓸 구역 (커서 버전에서 오류 팝업 감시 구역을 비워 두면 검색 창 전체)
    public Detector? Build(string name, out string? error, Int32Rect? fallback = null)
    {
        error = null;
        var r = region.Width > 0 ? region : fallback ?? Int32Rect.Empty;
        if (r.Width <= 0 && !CursorScope) error = $"{name}: 감시 구역을 선택하세요 (F6)";
        else if (colors.Count == 0 && HueCheck.IsChecked != true) error = $"{name}: 색 계열을 켜거나 지정 색을 추가하세요";
        else if (!CursorScope && PriorityCheck.IsChecked == true && priority == null) error = $"{name}: 우선 지점을 선택하세요";
        if (error != null) return null;
        return new Detector
        {
            Region = r,
            Colors = colors.Select(c => c.Rgb).ToArray(),
            Tolerance = (int)ToleranceSlider.Value,
            HueEnabled = HueCheck.IsChecked == true,
            Hue = Wheel.Hue,
            HueRange = RangeSlider.Value,
            MinChroma = (int)ChromaSlider.Value,
            MinSize = (int)MinSizeSlider.Value,
            Priority = !CursorScope && PriorityCheck.IsChecked == true && priority is { } p ? (p.X - r.X, p.Y - r.Y) : null,
        };
    }

    void PriorityCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdatePriority();
        Changed?.Invoke();
    }

    async void PickPriority_Click(object sender, RoutedEventArgs e)
    {
        var ov = await Host.RunOverlay(OverlayWindow.Mode.Point, "이 지점에서 가까운 것부터 클릭합니다");
        if (ov?.SelectedPoint is not { } p) return;
        priority = p;
        PriorityCheck.IsChecked = true;
        UpdatePriority();
        Changed?.Invoke();
    }

    // 미리보기 위에 우선 지점을 원으로 표시
    void UpdatePriority()
    {
        PriorityText.Text = priority is { } p ? $"({p.X}, {p.Y})" : "지점 없음";
        bool show = PriorityCheck.IsChecked == true && priority != null && region.Width > 0;
        PriorityMarker.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        double size = Math.Max(12, Math.Max(region.Width, region.Height) / 8.0); // 미리보기가 축소돼도 보이는 크기
        PriorityMarker.Width = PriorityMarker.Height = size;
        PriorityMarker.StrokeThickness = size / 6;
        Canvas.SetLeft(PriorityMarker, priority!.Value.X - region.X - size / 2);
        Canvas.SetTop(PriorityMarker, priority.Value.Y - region.Y - size / 2);
    }

    void UpdateHue()
    {
        Wheel.SetRange(RangeSlider.Value, ChromaSlider.Value);
        var (r, g, b) = ColorMath.FromHsv(Wheel.Hue, 1, 1);
        HueSwatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        HueText.Text = RangeSlider.Value >= 180 ? "회색 빼고 모든 색" : $"{ColorMath.HueName(Wheel.Hue)} 계열  {Wheel.Hue:0}°";
    }

    void SelectRegion_Click(object sender, RoutedEventArgs e) => SelectRegion();
    void PickExact_Click(object sender, RoutedEventArgs e) => PickExact();
    void PickHue_Click(object sender, RoutedEventArgs e) => PickHue();

    // F7: 계열이 켜져 있으면 계열 추출, 아니면 지정 색 추출
    public void PickColor()
    {
        if (HueCheck.IsChecked == true) PickHue();
        else PickExact();
    }

    async void PickHue()
    {
        var ov = await Host.RunOverlay(OverlayWindow.Mode.Point, "클릭한 색의 계열을 잡습니다");
        if (ov?.SelectedColor is not Color c) return;
        if (ColorMath.Chroma(c.R, c.G, c.B) < 20) { Host.ShowStatus("회색에 가까운 색이라 계열을 정할 수 없습니다. 지정 색으로 추가하세요"); return; }
        Wheel.Hue = ColorMath.Hue(c.R, c.G, c.B);
        UpdateHue();
        Changed?.Invoke();
    }

    public async void SelectRegion()
    {
        var ov = await Host.RunOverlay(OverlayWindow.Mode.Region, "드래그해서 감시할 구역을 선택하세요");
        if (ov?.SelectedRegion is not Int32Rect r) return;
        SetRegion(r, ov.Crop(r));
        Changed?.Invoke();
    }

    async void PickExact()
    {
        var ov = await Host.RunOverlay(OverlayWindow.Mode.Point, "클릭해서 색을 추출하세요");
        if (ov?.SelectedColor is not Color c) return;
        AddColor(c);
        Changed?.Invoke();
    }

    void SetRegion(Int32Rect r, BitmapSource preview)
    {
        region = r;
        RegionPreview.Source = preview;
        RegionEmpty.Visibility = Visibility.Collapsed;
        RegionText.Text = $"X {r.X}, Y {r.Y}  ·  {r.Width} × {r.Height}";
        UpdatePriority();
    }

    void AddColor(Color c)
    {
        var item = new ColorItem(c);
        if (!colors.Contains(item)) colors.Add(item);
    }

    void RemoveColor_Click(object sender, RoutedEventArgs e)
    {
        colors.Remove((ColorItem)((FrameworkElement)sender).Tag);
        Changed?.Invoke();
    }

    void AddHex_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseHex(HexInput.Text, out var c)) { Host.ShowStatus("색은 #RRGGBB 형식으로 입력하세요 (예: #FF0000)"); return; }
        AddColor(c);
        HexInput.Text = "#";
        Changed?.Invoke();
    }

    void HexInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddHex_Click(sender, e);
    }

    static bool TryParseHex(string s, out Color c)
    {
        c = default;
        s = s.Trim().TrimStart('#');
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, null, out int v)) return false;
        c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}
