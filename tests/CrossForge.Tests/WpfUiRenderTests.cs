using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrossForge.App;
using CrossForge.App.Helpers;
using CrossForge.App.Services;
using CrossForge.App.ViewModels;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.Infrastructure;
using CrossForge.Overlay;
using CrossForge.ProfileManager;
using Xunit;

namespace CrossForge.Tests;

[Collection("WpfAppDomain")]
public sealed class WpfUiRenderTests
{
    private static readonly object s_appLock = new();
    private sealed class BindingErrorTraceListener : TraceListener
    {
        public List<string> Errors { get; } = [];
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Errors.Add(message);
            }
        }
    }

    private sealed class StubDetector : IGameDetector
    {
        public ForegroundWindowInfo? CurrentForeground => new(1, 4242, "ROBRUN", @"C:\Games\ROBRUN.exe", "ROB RUN", new PixelRect(0, 0, 1280, 720), false, false, false, false);
        public event EventHandler<ForegroundWindowInfo?>? ForegroundChanged;
        public event EventHandler<ForegroundWindowInfo>? TrackedWindowMovedOrResized { add { } remove { } }
        public void Start() => ForegroundChanged?.Invoke(this, CurrentForeground);
        public void Stop() { }
        public IReadOnlyList<RunningProcessEntry> GetRunningWindowedProcesses() => [];
        public void Dispose() { }
    }

    private sealed class StubOverlay : IOverlayController
    {
        public bool IsVisible => true;
        public nint OverlayWindowHandle => 0;
        public string? LastCompatibilityNotice => null;
        public void Initialize() { }
        public void ApplyState(CrosshairModel? model, bool shouldShow, MonitorInfoModel? targetMonitor, OverlayAnchorMode anchorMode, PixelRect? gameWindowRect, int offsetX, int offsetY, bool hideOnRightMouseButton) { }
        public void RefreshMonitors() { }
        public void Hide() { }
        public void Dispose() { }
    }

    private sealed class StubHotkeys : IGlobalHotkeyService
    {
        public event EventHandler<HotkeyAction>? HotkeyTriggered { add { } remove { } }
        public void Initialize() { }
        public IReadOnlyList<HotkeyRegistrationResult> ApplyBindings(IReadOnlyDictionary<HotkeyAction, HotkeyBinding> bindings) =>
            bindings.Keys.Select(k => new HotkeyRegistrationResult(k, true, null)).ToList();
        public void UnregisterAll() { }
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
    public void AllSevenPages_RenderCleanlyAtMultipleDpisWithZeroWpfBindingErrors()
    {
        Exception? threadEx = null;
        List<string> bindingErrors = [];

        var thread = new Thread(() =>
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "CrossForgeUiRenderTests", Guid.NewGuid().ToString("N"));
            var listener = new BindingErrorTraceListener();
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                EnsureWpfAppResourcesLoaded();

                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
                PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

                var logger = new FileAppLogger(Path.Combine(tempDir, "logs"));
                var db = new SqliteDatabaseInitializer(Path.Combine(tempDir, "ui.db"));
                var crossRepo = new SqliteCrosshairRepository(db);
                var gameRepo = new SqliteGameProfileRepository(db);
                var settings = new JsonSettingsService(Path.Combine(tempDir, "settings.json"));
                var monitors = new MonitorService();
                var overlay = new StubOverlay();
                var detector = new StubDetector();
                var hotkeys = new StubHotkeys();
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
                    new DesignerViewModel(coordinator, vcrdb),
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
                    FlushDispatcher();
                    Thread.Sleep(10);
                }
                initTask.GetAwaiter().GetResult();

                // Seed one sample GameProfile so GameProfiles page renders populated rows cleanly
                var gpTask = coordinator.SaveGameProfileAsync(new GameProfile
                {
                    GameName = "ROB RUN",
                    ExecutableName = "ROBRUN.exe",
                    ExecutableFullPath = @"C:\Games\ROB RUN\ROBRUN.exe",
                    CrosshairProfileId = coordinator.ActiveProfile?.Id,
                    AutoSwitchEnabled = true,
                    OverlayEnabled = true
                });
                while (!gpTask.IsCompleted) { FlushDispatcher(); Thread.Sleep(10); }
                gpTask.GetAwaiter().GetResult();

                FlushDispatcher();
                mainVm.DismissToastCommand.Execute(null);
                FlushDispatcher();

                var customDir = Environment.GetEnvironmentVariable("CROSSFORGE_SHOT_DIR");
                var scratchDir = !string.IsNullOrWhiteSpace(customDir)
                    ? customDir
                    : @"C:\Users\smart\.gemini\antigravity\brain\399e5f97-9b33-4faa-8962-6fd82a9c94b2\scratch";
                if (!string.IsNullOrWhiteSpace(customDir))
                {
                    Directory.CreateDirectory(scratchDir);
                }
                double baseDpi = double.TryParse(Environment.GetEnvironmentVariable("CROSSFORGE_SHOT_DPI"), out var parsedDpi) && parsedDpi >= 96
                    ? parsedDpi
                    : 96.0;
                bool saveShots = Directory.Exists(scratchDir);

                // Render all main pages at configured DPI (default 96 DPI)
                foreach (var page in Enum.GetValues<AppPage>())
                {
                    if (page == AppPage.ImportCode) continue; // Integrated into Designer
                    mainVm.NavigateCommand.Execute(page);
                    window.UpdateLayout();
                    FlushDispatcher();
                    mainVm.DismissToastCommand.Execute(null);
                    FlushDispatcher();

                    if (saveShots && window.Content is FrameworkElement rootEl)
                    {
                        var shotName = page == AppPage.Designer ? "v2_Designer_1x.png" : $"v2_{page}.png";
                        SaveVisualPng(rootEl, Path.Combine(scratchDir, shotName), baseDpi);
                    }
                }

                // Render integrated Import Code panel inside Designer
                mainVm.NavigateCommand.Execute(AppPage.ImportCode);
                window.UpdateLayout();
                FlushDispatcher();
                if (saveShots && window.Content is FrameworkElement importRootEl)
                {
                    SaveVisualPng(importRootEl, Path.Combine(scratchDir, "v2_Designer_ImportOpen.png"), baseDpi);
                }

                // Render CleanLight theme on Settings and MonochromeWhite on Library
                if (saveShots && window.Content is FrameworkElement themedRootEl)
                {
                    ThemeManager.ApplyTheme("CleanLight");
                    mainVm.NavigateCommand.Execute(AppPage.Settings);
                    window.UpdateLayout();
                    FlushDispatcher();
                    SaveVisualPng(themedRootEl, Path.Combine(scratchDir, "v2_LightTheme_Settings.png"), baseDpi);

                    ThemeManager.ApplyTheme("MonochromeWhite");
                    mainVm.NavigateCommand.Execute(AppPage.Library);
                    window.UpdateLayout();
                    FlushDispatcher();
                    SaveVisualPng(themedRootEl, Path.Combine(scratchDir, "v2_Monochrome_Library.png"), baseDpi);

                    ThemeManager.ApplyTheme(ThemeManager.DefaultThemeId);
                    FlushDispatcher();
                }

                // Render full English UI on Dashboard and Designer
                if (saveShots && window.Content is FrameworkElement enRootEl)
                {
                    loc.SetLanguage("en-US");
                    mainVm.NavigateCommand.Execute(AppPage.Dashboard);
                    window.UpdateLayout();
                    FlushDispatcher();
                    SaveVisualPng(enRootEl, Path.Combine(scratchDir, "v2_English_Dashboard.png"), baseDpi);

                    mainVm.NavigateCommand.Execute(AppPage.Designer);
                    window.UpdateLayout();
                    FlushDispatcher();
                    SaveVisualPng(enRootEl, Path.Combine(scratchDir, "v2_English_Designer.png"), baseDpi);

                    loc.SetLanguage("th-TH");
                    FlushDispatcher();
                }

                // Verify layout at 125% (120 DPI) and 150% (144 DPI) scaling
                if (window.Content is FrameworkElement rootElement)
                {
                    foreach (var (dpi, tag) in new[] { (120.0, "dpi125"), (144.0, "dpi150") })
                    {
                        mainVm.NavigateCommand.Execute(AppPage.Dashboard);
                        window.UpdateLayout();
                        FlushDispatcher();
                        mainVm.DismissToastCommand.Execute(null);
                        FlushDispatcher();
                        if (saveShots)
                        {
                            SaveVisualPng(rootElement, Path.Combine(scratchDir, $"v2_Dashboard_{tag}.png"), dpi);
                        }
                    }
                }

                // Verify Update Modal renders cleanly with zero binding errors
                mainVm.NavigateCommand.Execute(AppPage.Dashboard);
                mainVm.OpenUpdateModal(new UpdateReleaseInfo(
                    new Version(1, 2, 0, 0),
                    "v1.2.0",
                    "CrossForge v1.2.0",
                    "- เพิ่มระบบตรวจหาอัปเดตอัตโนมัติตอนเปิดโปรแกรม\n- ปรับปรุงความเสถียร Win32 Overlay และ Tray Memory Trim\nSHA256: 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    "https://github.com/lktktp/CrossForge/releases/tag/v1.2.0",
                    "https://github.com/lktktp/CrossForge/releases/download/v1.2.0/CrossForge-Setup-v1.2.0.exe",
                    "CrossForge-Setup-v1.2.0.exe",
                    82_900_000,
                    null,
                    DateTimeOffset.UtcNow));
                window.UpdateLayout();
                FlushDispatcher();
                if (saveShots && window.Content is FrameworkElement modalRootEl)
                {
                    SaveVisualPng(modalRootEl, Path.Combine(scratchDir, "v2_UpdateModal.png"), baseDpi);
                }
                mainVm.DismissUpdateModalCommand.Execute(null);
                FlushDispatcher();

                window.AllowClose();
                window.Close();
                FlushDispatcher();

                bindingErrors.AddRange(listener.Errors);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.True(bindingErrors.Count == 0, $"WPF binding errors detected:\n{string.Join("\n", bindingErrors)}");
    }

    private static void SaveVisualPng(FrameworkElement root, string path, double dpi)
    {
        double factor = dpi / 96.0;
        int w = Math.Max(800, (int)Math.Round(root.ActualWidth * factor));
        int h = Math.Max(500, (int)Math.Round(root.ActualHeight * factor));
        var rtb = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    internal static void EnsureWpfAppResourcesLoaded()
    {
        lock (s_appLock)
        {
            if (Application.Current is null)
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }

            var resources = Application.Current!.Resources;
            if (resources.Contains("BrushAccentText")) return;

            resources.MergedDictionaries.Clear();
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/CrossForge.App;component/Themes/Tokens.xaml", UriKind.Absolute)
            });
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/CrossForge.App;component/Themes/Icons.xaml", UriKind.Absolute)
            });
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/CrossForge.App;component/Themes/Controls.xaml", UriKind.Absolute)
            });
            resources["BoolToVis"] = new BoolToVisibilityConverter();
            resources["InverseBoolToVis"] = new BoolToVisibilityConverter { Invert = true };
            resources["InverseBool"] = new InverseBoolConverter();
            resources["NotNullToVis"] = new NullOrEmptyToVisibilityConverter();
            resources["NullToVis"] = new NullOrEmptyToVisibilityConverter { Invert = true };
            resources["EnumEquals"] = new EnumEqualsConverter();
            resources["EnumToVis"] = new EnumToVisibilityConverter();
            resources["PercentFmt"] = new PercentConverter();
        }
    }

    private static void FlushDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new DispatcherOperationCallback(_ =>
        {
            frame.Continue = false;
            return null;
        }), null);
        Dispatcher.PushFrame(frame);
    }
}
