using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shapes = System.Windows.Shapes;

namespace ColorClicker;

// Win+Shift+S처럼 멈춘 화면을 전체에 덮고, 드래그로 구역 선택 또는 클릭으로 지점/색 선택
public sealed class OverlayWindow : Window
{
    public enum Mode { Region, Point }

    const int LoupePixels = 15, LoupeSize = 135;

    readonly Mode mode;
    readonly Int32Rect vs = Native.VirtualScreen;
    readonly byte[] pixels;
    readonly BitmapSource shot;
    readonly Grid root = new();
    readonly RectangleGeometry full = new(), hole = new();
    readonly Shapes.Rectangle outline = new() { Stroke = Brushes.White, StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
    readonly Border sizeTag;
    readonly TextBlock sizeText = new() { Foreground = Brushes.White, FontSize = 12 };
    readonly Border loupe;
    readonly Image loupeImage = new() { Width = LoupeSize, Height = LoupeSize, Stretch = Stretch.Fill };
    readonly Border loupeSwatch = new() { Width = 16, Height = 16, BorderBrush = Brushes.White, BorderThickness = new(1), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock loupeText = new() { Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontSize = 12, Margin = new(6, 0, 0, 0) };
    (int X, int Y)? dragStart;

    public Int32Rect? SelectedRegion { get; private set; }
    public Color? SelectedColor { get; private set; }
    public (int X, int Y)? SelectedPoint { get; private set; }

    public OverlayWindow(Mode mode, string hint)
    {
        this.mode = mode;
        pixels = Native.Capture(vs);
        shot = Native.ToBitmap(pixels, vs.Width, vs.Height);

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0; Top = 0; Width = 1; Height = 1; // 실제 위치/크기는 OnSourceInitialized에서 물리 픽셀로 지정
        Background = Brushes.Black;
        Cursor = Cursors.Cross;

        var dark = new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x1C, 0x21));
        root.Children.Add(new Image { Source = shot, Stretch = Stretch.Fill });
        if (mode == Mode.Region)
            root.Children.Add(new Shapes.Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)),
                Data = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { full, hole } },
            });

        var layer = new Canvas { IsHitTestVisible = false };
        root.Children.Add(layer);
        layer.Children.Add(outline);

        sizeTag = new Border { Background = dark, CornerRadius = new(4), Padding = new(6, 2, 6, 2), Child = sizeText, Visibility = Visibility.Collapsed };
        layer.Children.Add(sizeTag);

        RenderOptions.SetBitmapScalingMode(loupeImage, BitmapScalingMode.NearestNeighbor);
        double cell = (double)LoupeSize / LoupePixels;
        var loupeGrid = new Grid { Width = LoupeSize, Height = LoupeSize, Children = { loupeImage,
            new Shapes.Rectangle { Width = cell, Height = cell, Stroke = Brushes.Red, StrokeThickness = 1.5 } } };
        loupe = new Border
        {
            Background = dark, BorderBrush = Brushes.White, BorderThickness = new(1),
            Child = new StackPanel { Children = { loupeGrid,
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new(6), Children = { loupeSwatch, loupeText } } } },
        };
        layer.Children.Add(loupe);

        root.Children.Add(new Border
        {
            Background = dark, CornerRadius = new(8), Padding = new(16, 10, 16, 10), Margin = new(0, 24, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Child = new TextBlock
            {
                Foreground = Brushes.White, FontSize = 14, FontFamily = new FontFamily("Malgun Gothic"),
                Text = hint + "   ·   Esc 취소",
            },
        });

        root.SizeChanged += (_, _) => full.Rect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        Content = root;
        Loaded += (_, _) => { Activate(); Focus(); UpdateLoupe(Local()); };
    }

    public BitmapSource Crop(Int32Rect r) => new CroppedBitmap(shot, new Int32Rect(r.X - vs.X, r.Y - vs.Y, r.Width, r.Height));

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        // 배율이 다른 모니터에 걸쳐도 WPF가 창 크기를 바꾸지 않도록 무시
        HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == Native.WM_DPICHANGED) handled = true;
            return IntPtr.Zero;
        });
        Native.SetWindowPos(hwnd, new IntPtr(-1), vs.X, vs.Y, vs.Width, vs.Height, 0);
    }

    // 커서 위치 (캡처 이미지 기준 물리 픽셀). 이벤트가 있으면 이벤트 발생 시점 위치를 사용
    (int X, int Y) Local(MouseEventArgs? e = null)
    {
        int x, y;
        if (e != null) { var p = e.GetPosition(root); x = (int)(p.X / Sx); y = (int)(p.Y / Sy); }
        else { var c = Native.CursorPos(); x = c.X - vs.X; y = c.Y - vs.Y; }
        return (Math.Clamp(x, 0, vs.Width - 1), Math.Clamp(y, 0, vs.Height - 1));
    }

    double Sx => root.ActualWidth / vs.Width;
    double Sy => root.ActualHeight / vs.Height;

    Color PixelAt(int x, int y)
    {
        int i = (y * vs.Width + x) * 4;
        return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    static Int32Rect Normalize((int X, int Y) a, (int X, int Y) b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);

    void UpdateLoupe((int X, int Y) p)
    {
        const int half = LoupePixels / 2;
        var small = new byte[LoupePixels * LoupePixels * 4];
        for (int j = 0; j < LoupePixels; j++)
            for (int i = 0; i < LoupePixels; i++)
            {
                int sx = p.X + i - half, sy = p.Y + j - half;
                if (sx < 0 || sy < 0 || sx >= vs.Width || sy >= vs.Height) continue; // 화면 밖은 검정
                Buffer.BlockCopy(pixels, (sy * vs.Width + sx) * 4, small, (j * LoupePixels + i) * 4, 4);
            }
        loupeImage.Source = Native.ToBitmap(small, LoupePixels, LoupePixels);

        var c = PixelAt(p.X, p.Y);
        loupeSwatch.Background = new SolidColorBrush(c);
        loupeText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}   {p.X + vs.X}, {p.Y + vs.Y}";

        // 커서 오른쪽 아래에 두되 화면 끝이면 반대편으로
        loupe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = loupe.DesiredSize;
        double lx = p.X * Sx + 20, ly = p.Y * Sy + 20;
        if (lx + size.Width > root.ActualWidth) lx = p.X * Sx - 20 - size.Width;
        if (ly + size.Height > root.ActualHeight) ly = p.Y * Sy - 20 - size.Height;
        Canvas.SetLeft(loupe, lx);
        Canvas.SetTop(loupe, ly);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = Local(e);
        UpdateLoupe(p);
        if (dragStart is not { } s) return;

        var r = Normalize(s, p);
        var d = new Rect(r.X * Sx, r.Y * Sy, r.Width * Sx, r.Height * Sy);
        hole.Rect = d;
        Canvas.SetLeft(outline, d.X); Canvas.SetTop(outline, d.Y);
        outline.Width = d.Width; outline.Height = d.Height;
        outline.Visibility = Visibility.Visible;
        sizeText.Text = $"{r.Width} × {r.Height}";
        Canvas.SetLeft(sizeTag, d.X); Canvas.SetTop(sizeTag, Math.Max(0, d.Y - 26));
        sizeTag.Visibility = Visibility.Visible;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = Local(e);
        if (mode == Mode.Point)
        {
            SelectedColor = PixelAt(p.X, p.Y);
            SelectedPoint = (p.X + vs.X, p.Y + vs.Y);
            Close();
            return;
        }
        dragStart = p;
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (dragStart is not { } s) return;
        ReleaseMouseCapture();
        dragStart = null;
        var r = Normalize(s, Local(e));
        if (r.Width < 3 || r.Height < 3)
        {
            // 너무 작으면 그냥 클릭으로 보고 다시 드래그 대기
            hole.Rect = Rect.Empty;
            outline.Visibility = sizeTag.Visibility = Visibility.Collapsed;
            return;
        }
        SelectedRegion = new Int32Rect(r.X + vs.X, r.Y + vs.Y, r.Width, r.Height);
        Close();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => Close();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
