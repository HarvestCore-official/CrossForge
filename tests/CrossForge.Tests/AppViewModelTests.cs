using System.IO;
using CrossForge.App.Services;
using CrossForge.App.ViewModels;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using CrossForge.Infrastructure;
using CrossForge.Overlay;
using CrossForge.ProfileManager;
using Xunit;

namespace CrossForge.Tests;

[Collection("WpfAppDomain")]
public sealed class AppViewModelTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "CrossForgeVmTests", Guid.NewGuid().ToString("N"));

    private sealed class StubDetector : IGameDetector
    {
        public ForegroundWindowInfo? CurrentForeground => null;
        public event EventHandler<ForegroundWindowInfo?>? ForegroundChanged;
        public event EventHandler<ForegroundWindowInfo>? TrackedWindowMovedOrResized
        {
            add { }
            remove { }
        }
        public void Start() => ForegroundChanged?.Invoke(this, null);
        public void Stop() { }
        public IReadOnlyList<RunningProcessEntry> GetRunningWindowedProcesses() => [];
        public void Dispose() { }
    }

    private sealed class StubOverlay : IOverlayController
    {
        public bool IsVisible { get; private set; }
        public nint OverlayWindowHandle => 0;
        public string? LastCompatibilityNotice => null;
        public CrosshairModel? LastAppliedModel { get; private set; }
        public void Initialize() { }
        public void ApplyState(CrosshairModel? model, bool shouldShow, MonitorInfoModel? targetMonitor, OverlayAnchorMode anchorMode, PixelRect? gameWindowRect, int offsetX, int offsetY, bool hideOnRightMouseButton)
        {
            IsVisible = shouldShow && model is not null;
            LastAppliedModel = model;
        }
        public void RefreshMonitors() { }
        public void Hide() => IsVisible = false;
        public void Dispose() { }
    }

    private sealed class StubHotkeys : IGlobalHotkeyService
    {
        public event EventHandler<HotkeyAction>? HotkeyTriggered;
        public void Initialize() { }
        public IReadOnlyList<HotkeyRegistrationResult> ApplyBindings(IReadOnlyDictionary<HotkeyAction, HotkeyBinding> bindings) =>
            bindings.Keys.Select(k => new HotkeyRegistrationResult(k, true, null)).ToList();
        public void UnregisterAll() { }
        public void Trigger(HotkeyAction action) => HotkeyTriggered?.Invoke(this, action);
        public void Dispose() { }
    }

    private sealed class StubStartup : IStartupService
    {
        private bool _enabled;
        public bool IsStartupEnabled() => _enabled;
        public void SetStartupEnabled(bool enabled) => _enabled = enabled;
    }

    [Fact]
    public async Task CoordinatorAndViewModels_ImportSaveAndApplyUpdatesLiveOverlay()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "app.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings.json"));
        var monitors = new MonitorService();
        var overlay = new StubOverlay();
        var detector = new StubDetector();
        var hotkeys = new StubHotkeys();
        var loc = new LocalizationService();
        var vcrdb = new WebVcrdbProvider(logger);

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, overlay, detector, hotkeys, monitors, loc, new StubStartup(), logger);

        await coordinator.InitializeAsync();
        Assert.True(overlay.IsVisible);
        Assert.Equal(12, coordinator.Crosshairs.Count);

        // Test ImportCodeViewModel -> Validate -> Save & Apply
        var importVm = new ImportCodeViewModel(vcrdb, coordinator);
        importVm.RawInput = "0;P;c;5;h;0;f;0;0l;3;0o;1;0a;1;0f;0;1b;0";
        importVm.ProfileName = "Smoke Imported Cyan";

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!importVm.IsValid && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(importVm.IsValid, importVm.ErrorMessage);
        Assert.NotNull(importVm.PreviewModel);
        await importVm.SaveAndApplyCommand.ExecuteAsync(null);

        Assert.Equal("Smoke Imported Cyan", coordinator.ActiveProfile?.Name);
        Assert.Equal("#00FFFF", overlay.LastAppliedModel?.ColorHex);

        // Test Hotkey toggle off/on (instant state update)
        hotkeys.Trigger(HotkeyAction.ToggleOverlay);
        deadline = DateTime.UtcNow.AddSeconds(2);
        while (overlay.IsVisible && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
        Assert.False(overlay.IsVisible);

        hotkeys.Trigger(HotkeyAction.ToggleOverlay);
        deadline = DateTime.UtcNow.AddSeconds(2);
        while (!overlay.IsVisible && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
        Assert.True(overlay.IsVisible);

        // Test DesignerViewModel edit & live persistence
        var designerVm = new DesignerViewModel(coordinator);
        designerVm.LoadProfile(coordinator.ActiveProfile!);
        designerVm.ColorHex = "#FF00FF";
        await designerVm.SaveChangesCommand.ExecuteAsync(null);
        Assert.Equal("#FF00FF", overlay.LastAppliedModel?.ColorHex);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }
}
