using System.IO;
using System.Windows;
using System.Windows.Threading;
using CrossForge.App;
using CrossForge.App.Helpers;
using CrossForge.App.Services;
using CrossForge.App.ViewModels;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using CrossForge.Infrastructure;
using CrossForge.Overlay;
using CrossForge.Overlay.Native;
using CrossForge.ProfileManager;
using Xunit;

namespace CrossForge.Tests;

[Collection("WpfAppDomain")]
public sealed class SystemTrayLifecycleTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "CrossForgeTrayTests", Guid.NewGuid().ToString("N"));

    private sealed class StubDetector : IGameDetector
    {
        public ForegroundWindowInfo? CurrentForeground => null;
        public event EventHandler<ForegroundWindowInfo?>? ForegroundChanged;
        public event EventHandler<ForegroundWindowInfo>? TrackedWindowMovedOrResized { add { } remove { } }
        public void Start() => ForegroundChanged?.Invoke(this, null);
        public void Stop() { }
        public IReadOnlyList<RunningProcessEntry> GetRunningWindowedProcesses() => [];
        public void Dispose() { }
    }

    private sealed class StubStartup : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private sealed class StubUpdateService : IUpdateService
    {
        public Version CurrentVersion => new(1, 2, 0, 0);
        public string RepositoryOwner => "lktktp";
        public string RepositoryName => "CrossForge";
        public string ReleasesPageUrl => "https://github.com/lktktp/CrossForge/releases";
        public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, CurrentVersion, null, "Up to date"));
        public Task<string> DownloadInstallerAsync(UpdateReleaseInfo release, IProgress<UpdateDownloadProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Empty);
        public void LaunchInstallerAndExit(string installerFilePath, Action exitApplication) { }
        public void OpenReleasesPage(string? url = null) { }
    }

    [Fact]
    public async Task CloseToTray_DefaultsTrueOnFirstRunAndLegacySettingsWithoutProperty()
    {
        // 1. First run (no file)
        var settingsPath = Path.Combine(_tempDir, "first_run.json");
        var svc = new JsonSettingsService(settingsPath);
        var loaded = await svc.LoadAsync();
        Assert.True(loaded.CloseToTray);

        // 2. Legacy settings JSON missing closeToTray key -> defaults true while keeping other values
        var legacyPath = Path.Combine(_tempDir, "legacy.json");
        Directory.CreateDirectory(_tempDir);
        await File.WriteAllTextAsync(legacyPath, """
            {
              "overlayEnabled": true,
              "language": "en-US",
              "overlayMode": 1,
              "globalOffsetX": 14
            }
            """);
        var legacySvc = new JsonSettingsService(legacyPath);
        var legacyLoaded = await legacySvc.LoadAsync();
        Assert.True(legacyLoaded.CloseToTray);
        Assert.Equal("en-US", legacyLoaded.Language);
        Assert.Equal(OverlayMode.PerGame, legacyLoaded.OverlayMode);
        Assert.Equal(14, legacyLoaded.GlobalOffsetX);

        // 3. Explicit false persists cleanly
        legacyLoaded.CloseToTray = false;
        await legacySvc.SaveAsync(legacyLoaded);
        var reloaded = await new JsonSettingsService(legacyPath).LoadAsync();
        Assert.False(reloaded.CloseToTray);
    }

    [Fact]
    public void WindowClosePolicy_CoversCloseToTrayExplicitExitAndWindowsShutdown()
    {
        Assert.Equal(WindowCloseAction.HideToTray, WindowClosePolicy.DecideCloseAction(true, false, false));
        Assert.Equal(WindowCloseAction.ExitApplication, WindowClosePolicy.DecideCloseAction(false, false, false));
        Assert.Equal(WindowCloseAction.ExitApplication, WindowClosePolicy.DecideCloseAction(true, true, false));
        Assert.Equal(WindowCloseAction.ExitApplication, WindowClosePolicy.DecideCloseAction(true, false, true));
    }

    [Fact]
    public void CloseWindowToTray_KeepsOverlayAndHotkeysActive_RestoresViaTray_AndExitsCleanlyWithoutGhostOverlay()
    {
        Exception? threadEx = null;
        bool hiddenOnX = false;
        bool overlayStillVisibleWhileHidden = false;
        bool hotkeyWorkedWhileHidden = false;
        bool restoredOnDoubleClick = false;
        bool openedSettingsViaTray = false;
        bool trayPreventedDuplicate = false;
        bool trayDisposed = false;
        bool ghostOverlayExistsAfterExit = true;

        var thread = new Thread(() =>
        {
            var dir = Path.Combine(_tempDir, "live_lifecycle");
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                WpfUiRenderTests.EnsureWpfAppResourcesLoaded();

                var logger = new FileAppLogger(Path.Combine(dir, "logs"));
                var db = new SqliteDatabaseInitializer(Path.Combine(dir, "app.db"));
                var crossRepo = new SqliteCrosshairRepository(db);
                var gameRepo = new SqliteGameProfileRepository(db);
                var settings = new JsonSettingsService(Path.Combine(dir, "settings.json"));
                var monitors = new MonitorService();
                using var renderer = new SkiaCrosshairRenderer();
                using var overlay = new OverlayController(renderer, monitors, logger);
                using var hotkeys = new GlobalHotkeyService();
                var detector = new StubDetector();
                var loc = new LocalizationService();
                var vcrdb = new WebVcrdbProvider(logger);
                var startup = new StubStartup();
                var updateSvc = new StubUpdateService();

                // Use high F20-F23 keys so GlobalHotkeyService uses real Win32 RegisterHotKey safely
                var coordinator = new CrossForgeCoordinator(
                    settings, crossRepo, gameRepo, overlay, detector, hotkeys, monitors, loc, startup, logger);

                var mainVm = new MainViewModel(
                    coordinator,
                    loc,
                    updateSvc,
                    new DashboardViewModel(coordinator, monitors),
                    new LibraryViewModel(coordinator, crossRepo),
                    new ImportCodeViewModel(vcrdb, coordinator),
                    new DesignerViewModel(coordinator),
                    new GameProfilesViewModel(coordinator, detector, monitors),
                    new SettingsViewModel(coordinator, monitors, startup, loc, logger, updateSvc),
                    new AboutViewModel(logger, vcrdb, updateSvc, coordinator, loc));

                var window = new MainWindow(mainVm, coordinator)
                {
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000
                };
                window.Show();

                var initTask = mainVm.InitializeAsync();
                while (!initTask.IsCompleted)
                {
                    Pump(dispatcher);
                    Thread.Sleep(10);
                }
                initTask.GetAwaiter().GetResult();

                // Rebind hotkeys in test to F20-F23 so we verify real Win32 registration without colliding with F8-F11
                var testBindTask = coordinator.UpdateSettingsAsync(s =>
                {
                    s.Hotkeys[HotkeyAction.ToggleOverlay] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, VirtualKey = 0x83 };
                    s.Hotkeys[HotkeyAction.ToggleCrosshairVisibility] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, VirtualKey = 0x84 };
                    s.Hotkeys[HotkeyAction.NextCrosshair] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, VirtualKey = 0x85 };
                    s.Hotkeys[HotkeyAction.PreviousCrosshair] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, VirtualKey = 0x86 };
                }, rebindHotkeys: true);
                while (!testBindTask.IsCompleted) { Pump(dispatcher); Thread.Sleep(10); }
                testBindTask.GetAwaiter().GetResult();

                var tray = new TrayIconService
                {
                    StateProvider = () => new TrayMenuSnapshot(
                        coordinator.Settings.OverlayEnabled,
                        coordinator.Settings.CrosshairVisible,
                        coordinator.ActiveProfile?.Name ?? "-",
                        coordinator.Settings.Language)
                };
                tray.Initialize("CrossForge Test");
                tray.Initialize("CrossForge Duplicate Guard"); // Must not create duplicate
                bool hasShellTray = FindWindow("Shell_TrayWnd", null) != 0;
                trayPreventedDuplicate = tray.IsInitialized && tray.InitializeAttemptCount == 1 && (!hasShellTray || tray.IsAdded);

                tray.ShowWindowRequested += (_, _) =>
                {
                    if (!window.IsVisible) window.Show();
                    window.WindowState = WindowState.Normal;
                    window.Activate();
                };
                tray.OpenSettingsRequested += (_, _) =>
                {
                    if (!window.IsVisible) window.Show();
                    mainVm.NavigateCommand.Execute(AppPage.Settings);
                };
                tray.ExitRequested += (_, _) =>
                {
                    window.AllowClose();
                    window.Close();
                };

                // 4. Simulate clicking X while CloseToTray == true -> Window hides & suspends UI!
                window.Close();
                Pump(dispatcher);
                hiddenOnX = !window.IsVisible && mainVm.IsUiSuspended && mainVm.CurrentPageViewModel is null;

                // 5-6. Real Win32 Overlay remains visible while window is hidden!
                overlayStillVisibleWhileHidden = overlay.IsVisible && overlay.OverlayWindowHandle != 0;

                // 7. Hotkeys / cycling continue working while hidden
                var initialId = coordinator.ActiveProfile?.Id;
                var cycleTask = coordinator.CycleCrosshairAsync(+1);
                while (!cycleTask.IsCompleted) { Pump(dispatcher); Thread.Sleep(10); }
                cycleTask.GetAwaiter().GetResult();
                hotkeyWorkedWhileHidden = coordinator.ActiveProfile?.Id != initialId && overlay.IsVisible;

                // 8. Double-click Tray restores MainWindow & remounts UI
                tray.SimulateDoubleClick();
                Pump(dispatcher);
                restoredOnDoubleClick = window.IsVisible && !mainVm.IsUiSuspended && mainVm.CurrentPageViewModel is not null;

                // 9. Open Settings via Tray
                tray.SimulateOpenSettings();
                Pump(dispatcher);
                openedSettingsViaTray = window.IsVisible && mainVm.SelectedPage == AppPage.Settings;

                // 10-12. Exit via Tray -> clean disposal, no ghost overlay window!
                nint overlayHwndBeforeDispose = overlay.OverlayWindowHandle;
                tray.SimulateExit();
                Pump(dispatcher);
                tray.Dispose();
                coordinator.Dispose();

                trayDisposed = !tray.IsAdded && tray.IsDisposed;
                ghostOverlayExistsAfterExit = overlayHwndBeforeDispose != 0 && IsWindow(overlayHwndBeforeDispose);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.True(hiddenOnX, "Pressing X should hide MainWindow when CloseToTray=true.");
        Assert.True(overlayStillVisibleWhileHidden, "Win32 Overlay should remain active while hidden in tray.");
        Assert.True(hotkeyWorkedWhileHidden, "Cycling / hotkey updates should keep working while hidden in tray.");
        Assert.True(trayPreventedDuplicate);
        Assert.True(restoredOnDoubleClick, "Double-clicking tray should restore MainWindow.");
        Assert.True(openedSettingsViaTray, "Opening Settings via tray should navigate to Settings page.");
        Assert.True(trayDisposed, "TrayIconService should unregister and mark disposed on exit.");
        Assert.False(ghostOverlayExistsAfterExit, "No ghost Win32 overlay window should remain after exit.");
    }

    [Fact]
    public void LazyPageSuspension_ClearsPageHostInTrayAndRemountsOnRestore()
    {
        Exception? threadEx = null;
        bool mountedInitially = false;
        bool suspendedCleanly = false;
        bool remountedCleanly = false;

        var thread = new Thread(() =>
        {
            var dir = Path.Combine(_tempDir, "lazy_suspend");
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                WpfUiRenderTests.EnsureWpfAppResourcesLoaded();

                var logger = new FileAppLogger(Path.Combine(dir, "logs"));
                var db = new SqliteDatabaseInitializer(Path.Combine(dir, "app.db"));
                var crossRepo = new SqliteCrosshairRepository(db);
                var gameRepo = new SqliteGameProfileRepository(db);
                var settings = new JsonSettingsService(Path.Combine(dir, "settings.json"));
                var monitors = new MonitorService();
                using var renderer = new SkiaCrosshairRenderer();
                using var overlay = new OverlayController(renderer, monitors, logger);
                using var hotkeys = new GlobalHotkeyService();
                var detector = new StubDetector();
                var loc = new LocalizationService();
                var vcrdb = new WebVcrdbProvider(logger);
                var startup = new StubStartup();
                var updateSvc = new StubUpdateService();

                using var coordinator = new CrossForgeCoordinator(
                    settings, crossRepo, gameRepo, overlay, detector, hotkeys, monitors, loc, startup, logger);

                var mainVm = new MainViewModel(
                    coordinator,
                    loc,
                    updateSvc,
                    new DashboardViewModel(coordinator, monitors),
                    new LibraryViewModel(coordinator, crossRepo),
                    new ImportCodeViewModel(vcrdb, coordinator),
                    new DesignerViewModel(coordinator),
                    new GameProfilesViewModel(coordinator, detector, monitors),
                    new SettingsViewModel(coordinator, monitors, startup, loc, logger, updateSvc),
                    new AboutViewModel(logger, vcrdb, updateSvc, coordinator, loc));

                var window = new MainWindow(mainVm, coordinator)
                {
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000
                };
                window.Show();

                var initTask = mainVm.InitializeAsync();
                while (!initTask.IsCompleted) { Pump(dispatcher); Thread.Sleep(10); }
                initTask.GetAwaiter().GetResult();

                mountedInitially = !mainVm.IsUiSuspended && mainVm.CurrentPageViewModel is DashboardViewModel;

                window.Close();
                Pump(dispatcher);
                suspendedCleanly = !window.IsVisible && mainVm.IsUiSuspended && mainVm.CurrentPageViewModel is null && overlay.IsVisible;

                window.Show();
                Pump(dispatcher);
                remountedCleanly = window.IsVisible && !mainVm.IsUiSuspended && mainVm.CurrentPageViewModel is DashboardViewModel;

                window.AllowClose();
                window.Close();
                Pump(dispatcher);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.True(mountedInitially, "MainWindow should lazily mount DashboardViewModel on startup.");
        Assert.True(suspendedCleanly, "Hiding to tray should clear PageHost and suspend ViewModels while overlay remains visible.");
        Assert.True(remountedCleanly, "Restoring MainWindow should resume ViewModels and remount CurrentPageViewModel.");
    }

    private static void Pump(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(DispatcherPriority.Background, new DispatcherOperationCallback(_ =>
        {
            frame.Continue = false;
            return null;
        }), null);
        Dispatcher.PushFrame(frame);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindow(string lpClassName, string? lpWindowName);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }
}
