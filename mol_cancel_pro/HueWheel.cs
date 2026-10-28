using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shapes = System.Windows.Shapes;

namespace ColorClicker;

// 색상환: 클릭/드래그로 계열(색상각) 선택. 잡히는 영역만 밝게, 나머지는 어둡게 표시
public sealed class HueWheel : Grid
{
    const int Px = 360; // 고배율 화면에서도 선명하도록 표시 크기보다 크게 그림

    readonly WriteableBitmap bmp = new(Px, Px, 96, 96, PixelFormats.Pbgra32, null);
    readonly byte[] pixels = new byte[Px * Px * 4];
    readonly Shapes.Ellipse marker = new()
    {
        Width = 16, Height = 16, Stroke = Brushes.White, StrokeThickness = 2.5, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };
    double hue = 280, range = 30, minChroma = 40;

    public event Action? HueChanged;

    public HueWheel()
    {
        Background = Brushes.Transparent; // 원 바깥 모서리도 클릭 받기
        Cursor = Cursors.Hand;
        Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform });
        Children.Add(marker);
        SizeChanged += (_, _) => PlaceMarker();
        Render();
    }

    public double Hue
    {
        get => hue;
        set { hue = (value % 360 + 360) % 360; Render(); PlaceMarker(); }
    }

    public void SetRange(double range, double minChroma)
    {
        this.range = range;
        this.minChroma = minChroma;
        Render();
    }

    void Render()
    {
        const double c = Px / 2.0;
        for (int y = 0; y < Px; y++)
            for (int x = 0; x < Px; x++)
            {
                int i = (y * Px + x) * 4;
                double dx = x + 0.5 - c, dy = c - (y + 0.5), r = Math.Sqrt(dx * dx + dy * dy) / c;
                double a = Math.Clamp((1 - r) * c + 0.5, 0, 1); // 테두리 부드럽게
                if (a <= 0) { pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = 0; continue; }
                double h = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360, s = Math.Min(r, 1);
                var (R, G, B) = ColorMath.FromHsv(h, s, 1);
                bool caught = s * 255 >= minChroma && (range >= 180 || ColorMath.HueDistance(h, hue) <= range);
                double k = (caught ? 1 : 0.2) * a; // 안 잡히는 부분은 어둡게 (Pbgra32는 알파를 곱한 값)
                pixels[i] = (byte)(B * k); pixels[i + 1] = (byte)(G * k); pixels[i + 2] = (byte)(R * k); pixels[i + 3] = (byte)(255 * a);
            }
        bmp.WritePixels(new Int32Rect(0, 0, Px, Px), pixels, Px * 4, 0);
        var (mr, mg, mb) = ColorMath.FromHsv(hue, 1, 1);
        marker.Fill = new SolidColorBrush(Color.FromRgb(mr, mg, mb));
    }

    void PlaceMarker()
    {
        double radius = Math.Min(ActualWidth, ActualHeight) / 2 * 0.82, rad = hue * Math.PI / 180;
        marker.Margin = new Thickness(
            ActualWidth / 2 + Math.Cos(rad) * radius - marker.Width / 2,
            ActualHeight / 2 - Math.Sin(rad) * radius - marker.Height / 2, 0, 0);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Pick(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Pick(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    void Pick(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        double dx = p.X - ActualWidth / 2, dy = ActualHeight / 2 - p.Y;
        if (dx == 0 && dy == 0) return;
        Hue = Math.Atan2(dy, dx) * 180 / Math.PI;
        HueChanged?.Invoke();
    }
}
