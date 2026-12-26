using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CrossForge.App.Helpers;
using CrossForge.App.Services;
using CrossForge.App.ViewModels;

namespace CrossForge.App;

public partial class MainWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeFallback = 19;
    private readonly MainViewModel _viewModel;
    private readonly CrossForgeCoordinator _coordinator;
    private bool _allowClose;

    public MainWindow(MainViewModel viewModel, CrossForgeCoordinator coordinator)
    {
        _viewModel = viewModel;
        _coordinator = coordinator;
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += OnIsVisibleChanged;
        StateChanged += OnWindowStateChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, bool isLight)
    {
        ApplyDwmTheme(isLight);
    }

    private void ApplyDwmTheme(bool isLight)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;

        int useDark = isLight ? 0 : 1;
        if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeFallback, ref useDark, sizeof(int));
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        WindowFrameBorder.Padding = WindowState == WindowState.Maximized
            ? new Thickness(7)
            : new Thickness(0);
    }

    private void OnMinimizeWindowClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseWindowClick(object sender, RoutedEventArgs e) =>
        Close();

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is bool visible)
        {
            if (visible)
            {
                if (_viewModel.IsUiSuspended)
                {
                    _viewModel.ResumeUiFromTray();
                }
            }
            else if (!_allowClose)
            {
                _viewModel.SuspendUiForTray();
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, MemoryTrimmer.TrimForBackgroundTray);
            }
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplyDwmTheme(ThemeManager.IsLightTheme(_coordinator.Settings.AppTheme));
    }

    public void AllowClose() => _allowClose = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        var app = Application.Current as App;
        var action = WindowClosePolicy.DecideCloseAction(
            _coordinator.Settings.CloseToTray,
            _allowClose,
            app?.IsSystemSessionEnding == true);

        if (action == WindowCloseAction.HideToTray)
        {
            e.Cancel = true;
            Hide();
            _coordinator.NotifyHiddenToTray();
            return;
        }

        base.OnClosing(e);
        if (!e.Cancel && !_allowClose && app is not null)
        {
            Dispatcher.BeginInvoke(app.ShutdownFromWindowClose);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);
}
