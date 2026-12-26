using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CrossForge.OverlayTestHost;

public partial class MainWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeFallback = 19;
    private int _hits;
    private bool _borderless;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        LocationChanged += (_, _) => UpdateMetrics();
        SizeChanged += (_, _) => UpdateMetrics();
        Loaded += (_, _) => UpdateMetrics();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        int useDark = 1;
        if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeFallback, ref useDark, sizeof(int));
        }
    }

    private void OnTargetHitClick(object sender, RoutedEventArgs e)
    {
        _hits++;
        TargetHitsText.Text = $"Center Target Hits: {_hits} (Click-Through ทำงานสมบูรณ์!)";
    }

    private void OnResetHitsClick(object sender, RoutedEventArgs e)
    {
        _hits = 0;
        TargetHitsText.Text = "Center Target Hits: 0 (คลิกตรงกลางจอเพื่อทดสอบว่า Overlay ทะลุการคลิกได้จริง)";
    }

    private void OnToggleBorderlessClick(object sender, RoutedEventArgs e)
    {
        _borderless = !_borderless;
        if (_borderless)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
        }
        UpdateMetrics();
    }

    private void UpdateMetrics()
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        WindowMetricsText.Text =
            $"Process: CrossForge.OverlayTestHost.exe | Rect: ({Left:0}, {Top:0}) {ActualWidth:0}x{ActualHeight:0} | DPI Scale: {dpi.DpiScaleX:0.00}x | Borderless: {_borderless}";
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);
}
