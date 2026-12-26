using System.Windows;
using CrossForge.App.Helpers;
using CrossForge.App.Services;
using CrossForge.App.ViewModels;
using CrossForge.Core.Interfaces;
using CrossForge.CrosshairEngine;
using CrossForge.GameDetection;
using CrossForge.Infrastructure;
using CrossForge.Overlay;
using CrossForge.ProfileManager;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CrossForge.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "CrossForge_SingleInstance_Mutex_v1";
    private const string RestoreWindowEventName = "CrossForge_RestoreWindow_Event_v1";

    private ServiceProvider? _services;
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _restoreEvent;
    private RegisteredWaitHandle? _restoreWaitRegistration;
    private TrayIconService? _trayIcon;
    private MainWindow? _mainWindow;
    private MainViewModel? _mainVm;
    private CrossForgeCoordinator? _coordinator;
    private bool _isShuttingDown;

    public bool IsSystemSessionEnding { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Signal the running background/tray instance to restore its MainWindow cleanly
            try
            {
                using var evt = EventWaitHandle.OpenExisting(RestoreWindowEventName);
                evt.Set();
            }
            catch
            {
                // Fallback if restore event is unavailable
            }
            Shutdown(0);
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        SessionEnding += OnSessionEnding;

        _restoreEvent = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreWindowEventName);
        _restoreWaitRegistration = ThreadPool.RegisterWaitForSingleObject(
            _restoreEvent,
            static (state, timedOut) =>
            {
                if (timedOut || state is not App app) return;
                app.Dispatcher.BeginInvoke(app.ShowMainWindow);
            },
            this,
            Timeout.Infinite,
            executeOnlyOnce: false);

        var collection = new ServiceCollection();
        ConfigureServices(collection);
        _services = collection.BuildServiceProvider();

        var logger = _services.GetRequiredService<IAppLogger>();
        DispatcherUnhandledException += (_, args) =>
        {
            logger.Error("UI", "Unhandled WPF dispatcher exception", args.Exception);
            args.Handled = true;
            MessageBox.Show(
                $"เกิดข้อผิดพลาดที่ไม่คาดคิด:\n{args.Exception.Message}",
                "CrossForge",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        };

        _mainVm = _services.GetRequiredService<MainViewModel>();
        _coordinator = _services.GetRequiredService<CrossForgeCoordinator>();
        _mainVm.ExitForUpdateRequested += (_, _) => ShutdownCleanly();

        _mainWindow = new MainWindow(_mainVm, _coordinator);
        MainWindow = _mainWindow;

        bool startMinimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        if (!startMinimized)
        {
            _mainWindow.Show();
        }

        await _mainVm.InitializeAsync();
        ThemeManager.ApplyTheme(_coordinator.Settings.AppTheme);

        if (startMinimized || _coordinator.Settings.StartMinimizedToTray)
        {
            _mainWindow.Hide();
            _mainVm.SuspendUiForTray();
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, MemoryTrimmer.TrimForBackgroundTray);
        }

        _trayIcon = new TrayIconService
        {
            StateProvider = () => new TrayMenuSnapshot(
                _coordinator.Settings.OverlayEnabled,
                _coordinator.Settings.CrosshairVisible,
                _coordinator.ActiveProfile?.Name ?? "-",
                _coordinator.Settings.Language)
        };
        _trayIcon.Initialize("CrossForge — Universal Crosshair Overlay");
        _trayIcon.ShowWindowRequested += (_, _) => ShowMainWindow();
        _trayIcon.ToggleOverlayRequested += async (_, _) => await _coordinator.ToggleOverlayAsync();
        _trayIcon.ToggleVisibilityRequested += async (_, _) => await _coordinator.ToggleVisibilityAsync();
        _trayIcon.OpenSettingsRequested += (_, _) =>
        {
            ShowMainWindow();
            _mainVm.NavigateCommand.Execute(AppPage.Settings);
        };
        _trayIcon.ExitRequested += (_, _) => ShutdownCleanly();

        _coordinator.StateChanged += (_, _) => UpdateTrayTooltip();
        UpdateTrayTooltip();

        // Check for updates quietly on startup without blocking initial UI rendering
        _ = _mainVm.CheckForUpdatesOnStartupAsync();
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon is null || _coordinator is null) return;
        string state = !_coordinator.Settings.OverlayEnabled
            ? "Off"
            : !_coordinator.Settings.CrosshairVisible
                ? "Hidden"
                : "Active";
        string profile = _coordinator.ActiveProfile?.Name ?? "-";
        _trayIcon.UpdateTooltip($"CrossForge [{state}] — {profile}");
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        IsSystemSessionEnding = true;
        ShutdownCleanly();
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null || _isShuttingDown) return;
        if (!_mainWindow.IsVisible) _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _mainWindow.Focus();
    }

    public void HideToTray()
    {
        _mainWindow?.Hide();
        _coordinator?.NotifyHiddenToTray();
    }

    public void ShutdownCleanly()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        _mainWindow?.AllowClose();
        if (_mainWindow is { IsVisible: true })
        {
            _mainWindow.Close();
        }

        Shutdown(0);
    }

    public void ShutdownFromWindowClose()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _restoreWaitRegistration?.Unregister(null);
        _restoreEvent?.Dispose();
        _trayIcon?.Dispose();
        _coordinator?.Dispose();
        _services?.Dispose();
        SqliteConnection.ClearAllPools();

        if (_singleInstanceMutex is not null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { /* ignore */ }
            _singleInstanceMutex.Dispose();
        }

        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IAppLogger>(_ => new FileAppLogger());
        services.AddSingleton(_ => new SqliteDatabaseInitializer());
        services.AddSingleton<ICrosshairRepository, SqliteCrosshairRepository>();
        services.AddSingleton<IGameProfileRepository, SqliteGameProfileRepository>();
        services.AddSingleton<ISettingsService>(_ => new JsonSettingsService());
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IStartupService, WindowsStartupService>();
        services.AddSingleton<IVcrdbProvider, WebVcrdbProvider>();
        services.AddSingleton<IUpdateService, GitHubUpdateService>();

        services.AddSingleton<SkiaCrosshairRenderer>();
        services.AddSingleton<IMonitorService, MonitorService>();
        services.AddSingleton<IOverlayController, OverlayController>();
        services.AddSingleton<IGlobalHotkeyService, GlobalHotkeyService>();
        services.AddSingleton<IGameDetector, WinEventGameDetector>();

        services.AddSingleton<CrossForgeCoordinator>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<ImportCodeViewModel>();
        services.AddSingleton<DesignerViewModel>();
        services.AddSingleton<GameProfilesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AboutViewModel>();
        services.AddSingleton<MainViewModel>();
    }
}
