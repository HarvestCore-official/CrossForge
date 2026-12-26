using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CrossForge.App.Helpers;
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
public sealed class LibraryDesignerThemeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "CrossForgeLibDesignerTests", Guid.NewGuid().ToString("N"));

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

    private sealed class StubOverlay : IOverlayController
    {
        public bool IsVisible => false;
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

    [Fact]
    public void GalleryCatalog_ContainsAtLeast20ValidGalleryCrosshairs_AndAllRenderNonEmpty()
    {
        var catalog = CrosshairPresets.GetBuiltInGalleryCatalog();
        Assert.True(catalog.Count >= 20, $"Expected >= 20 gallery crosshairs, got {catalog.Count}");

        using var renderer = new SkiaCrosshairRenderer();
        foreach (var item in catalog)
        {
            Assert.True(item.IsBuiltInGalleryItem, $"Gallery item '{item.Id}' must report IsBuiltInGalleryItem == true.");
            int size = renderer.CalculateRequiredOverlaySize(item.Settings);
            using var bmp = renderer.RenderToBitmap(item.Settings, size, size);
            bool hasPixels = false;
            for (int y = 0; y < bmp.Height && !hasPixels; y++)
            {
                for (int x = 0; x < bmp.Width; x++)
                {
                    if (bmp.GetPixel(x, y).Alpha > 0)
                    {
                        hasPixels = true;
                        break;
                    }
                }
            }
            Assert.True(hasPixels, $"Gallery item '{item.Name}' rendered empty bitmap.");
        }
    }

    [Fact]
    public async Task LibraryAndDesigner_StrictlySeparateBuiltInGalleryFromUserSavedCrosshairs()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs1"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib1.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings1.json"));

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, new StubOverlay(), new StubDetector(), new StubHotkeys(),
            new MonitorService(), new LocalizationService(), new StubStartup(), logger);
        await coordinator.InitializeAsync();

        var libVm = new LibraryViewModel(coordinator, crossRepo);
        var designerVm = new DesignerViewModel(coordinator);

        libVm.SelectTabCommand.Execute(LibraryTab.PresetGallery);
        Assert.True(libVm.GalleryCount >= 20);
        Assert.Equal(0, libVm.MyCrosshairsCount);
        Assert.Empty(designerVm.SavedUserProfiles);

        // Save a gallery item into user's own "เป้าของฉัน"
        var firstGallery = libVm.FilteredProfiles.First();
        await libVm.SaveGalleryItemToMyCrosshairsCommand.ExecuteAsync(firstGallery);

        Assert.Equal(1, libVm.MyCrosshairsCount);
        Assert.Single(designerVm.SavedUserProfiles);
        Assert.False(designerVm.SavedUserProfiles[0].IsBuiltInGalleryItem);

        // Verify MyCrosshairs tab displays only the user-saved item
        libVm.SelectTabCommand.Execute(LibraryTab.MyCrosshairs);
        Assert.Single(libVm.FilteredProfiles);
        Assert.Equal(designerVm.SavedUserProfiles[0].Id, libVm.FilteredProfiles[0].Id);

        // Selecting and saving in Designer updates user profiles cleanly + Quick Paste & Randomize work
        designerVm.ApplyQuickPasteCodeCommand.Execute(null); // no-op when empty
        designerVm.QuickPasteCode = "0;P;c;5;h;0;0l;4;0o;2;0a;1;1b;0";
        designerVm.ApplyQuickPasteCodeCommand.Execute(null);
        Assert.Equal("#00FFFF", designerVm.ColorHex);

        designerVm.RandomizeCrosshairCommand.Execute(null);
        Assert.Equal(CrosshairShapeMode.LinesAndDot, designerVm.ShapeMode);

        designerVm.CreateNewCrosshairCommand.Execute(null);
        designerVm.ProfileName = "My Ranked Main";
        await designerVm.SaveChangesCommand.ExecuteAsync(null);

        Assert.Equal(2, designerVm.SavedUserProfiles.Count);
        Assert.Contains(designerVm.SavedUserProfiles, p => p.Name == "My Ranked Main");
    }

    [Fact]
    public async Task ImportCodeViewModel_RequiresNonEmptyProfileNameBeforeSaving()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs2"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib2.db"));
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings2.json"));

        using var coordinator = new CrossForgeCoordinator(
            settings, new SqliteCrosshairRepository(db), new SqliteGameProfileRepository(db),
            new StubOverlay(), new StubDetector(), new StubHotkeys(),
            new MonitorService(), new LocalizationService(), new StubStartup(), logger);
        await coordinator.InitializeAsync();

        var importVm = new ImportCodeViewModel(new WebVcrdbProvider(logger), coordinator);
        importVm.RawInput = "0;P;c;5;h;0;0l;4;0o;2;0a;1;1b;0";

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!importVm.IsValid && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(importVm.IsValid);
        Assert.False(importVm.HasProfileName);
        Assert.False(importVm.CanSave);
        Assert.True(importVm.ShowNameRequiredHint);
        Assert.False(importVm.SaveAndApplyCommand.CanExecute(null));

        importVm.ProfileName = "Custom Ranked Cyan";
        Assert.True(importVm.HasProfileName);
        Assert.True(importVm.CanSave);
        Assert.False(importVm.ShowNameRequiredHint);
        Assert.True(importVm.SaveAndApplyCommand.CanExecute(null));
    }

    [Fact]
    public void ThemeManager_AppliesAllSixThemesLiveWithoutErrors()
    {
        Exception? threadEx = null;
        var accentHexes = new List<string>();
        var canvasHexes = new List<string>();

        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                WpfUiRenderTests.EnsureWpfAppResourcesLoaded();

                Assert.True(ThemeManager.IsLightTheme("CleanLight"));
                Assert.True(ThemeManager.IsLightTheme("MonochromeWhite"));
                Assert.False(ThemeManager.IsLightTheme("CrossForgeCyan"));
                Assert.False(ThemeManager.IsLightTheme("EmeraldSlate"));
                Assert.Equal("CrossForgeCyan", ThemeManager.DefaultThemeId);
                Assert.Equal("CrossForgeCyan", ThemeManager.NormalizeThemeId("MidnightBlue"));
                Assert.Equal("ValorantRed", ThemeManager.NormalizeThemeId("ValorantCrimson"));

                foreach (var theme in ThemeManager.AvailableThemes)
                {
                    ThemeManager.ApplyTheme(theme.Id);
                    var accentBrush = (SolidColorBrush)Application.Current!.Resources["BrushAccent"];
                    var canvasBrush = (SolidColorBrush)Application.Current!.Resources["BrushCanvas"];
                    accentHexes.Add(accentBrush.Color.ToString());
                    canvasHexes.Add(canvasBrush.Color.ToString());
                }

                // Restore default theme
                ThemeManager.ApplyTheme(ThemeManager.DefaultThemeId);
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
        Assert.Equal(6, accentHexes.Count);
        Assert.Equal(6, accentHexes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.True(canvasHexes.Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 5);
    }

    [Fact]
    public async Task UnifiedDesigner_IntegratedImportDeleteAndRedirect_WorkEndToEnd()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs3"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib3.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings3.json"));
        var monitors = new MonitorService();
        var detector = new StubDetector();
        var startup = new StubStartup();
        var loc = new LocalizationService();
        var vcrdb = new WebVcrdbProvider(logger);
        var updateSvc = new StubUpdateService();

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, new StubOverlay(), detector, new StubHotkeys(),
            monitors, loc, startup, logger);

        var designerVm = new DesignerViewModel(coordinator, vcrdb);
        var mainVm = new MainViewModel(
            coordinator,
            loc,
            updateSvc,
            new DashboardViewModel(coordinator, monitors),
            new LibraryViewModel(coordinator, crossRepo),
            new ImportCodeViewModel(vcrdb, coordinator),
            designerVm,
            new GameProfilesViewModel(coordinator, detector, monitors),
            new SettingsViewModel(coordinator, monitors, startup, loc, logger, updateSvc),
            new AboutViewModel(logger, vcrdb, updateSvc, coordinator, loc));

        await mainVm.InitializeAsync();

        mainVm.NavigateCommand.Execute(AppPage.ImportCode);
        Assert.Equal(AppPage.Designer, mainVm.SelectedPage);
        Assert.True(designerVm.IsImportPanelOpen);

        designerVm.ImportRawInput = "0;P;c;5;h;0;0l;4;0o;2;0a;1;1b;0";
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!designerVm.ImportIsValid && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(designerVm.ImportIsValid);
        Assert.True(designerVm.ImportCanSave);
        Assert.Equal("Crosshair 1", designerVm.EffectiveImportProfileName);

        designerVm.ImportProfileName = "Integrated Test Red";
        Assert.True(designerVm.ImportCanSave);
        Assert.Equal("Integrated Test Red", designerVm.EffectiveImportProfileName);
        await designerVm.SaveAndApplyImportedCommand.ExecuteAsync(null);

        Assert.Single(designerVm.SavedUserProfiles);
        Assert.Equal("Integrated Test Red", designerVm.SavedUserProfiles[0].Name);
        Assert.False(designerVm.IsImportPanelOpen);
        Assert.True(designerVm.CanDeleteSelectedProfile);

        designerVm.RequestDeleteSelectedProfileCommand.Execute(null);
        Assert.True(designerVm.IsConfirmingDelete);
        await designerVm.ConfirmDeleteSelectedProfileCommand.ExecuteAsync(null);
        Assert.Empty(designerVm.SavedUserProfiles);
    }

    [Fact]
    public async Task LocalizationService_LiveLanguageSwitch_UpdatesViewModelsWithoutRestart()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs4"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib4.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings4.json"));
        var monitors = new MonitorService();
        var detector = new StubDetector();
        var startup = new StubStartup();
        var loc = new LocalizationService();
        var vcrdb = new WebVcrdbProvider(logger);
        var updateSvc = new StubUpdateService();

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, new StubOverlay(), detector, new StubHotkeys(),
            monitors, loc, startup, logger);

        var dashVm = new DashboardViewModel(coordinator, monitors);
        var settingsVm = new SettingsViewModel(coordinator, monitors, startup, loc, logger, updateSvc);
        var designerVm = new DesignerViewModel(coordinator, vcrdb);
        var mainVm = new MainViewModel(
            coordinator,
            loc,
            updateSvc,
            dashVm,
            new LibraryViewModel(coordinator, crossRepo),
            new ImportCodeViewModel(vcrdb, coordinator),
            designerVm,
            new GameProfilesViewModel(coordinator, detector, monitors),
            settingsVm,
            new AboutViewModel(logger, vcrdb, updateSvc, coordinator, loc));

        await mainVm.InitializeAsync();

        loc.SetLanguage("en-US");
        Assert.Equal("State: Enabled", dashVm.OverlayEnabledLabel);
        Assert.Equal("1:1 Actual Size", designerVm.MultiBgZoomLabel);
        Assert.Equal("Close (X): Hide to Tray", mainVm.CloseToTrayStatus);
        Assert.Contains(settingsVm.HotkeyItems, h => h.ActionLabel == "Toggle Overlay");

        loc.SetLanguage("th-TH");
        Assert.Equal("สถานะ: เปิดใช้งาน", dashVm.OverlayEnabledLabel);
        Assert.Equal("ขนาด 1:1 จริง", designerVm.MultiBgZoomLabel);
    }

    [Fact]
    public async Task Designer_UndoAndRevertToSaved_RestoresOriginalCrosshairAfterEditsDynamicTemplateImportPreviewAndSave()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs5"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib5.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings5.json"));

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, new StubOverlay(), new StubDetector(), new StubHotkeys(),
            new MonitorService(), new LocalizationService(), new StubStartup(), logger);
        await coordinator.InitializeAsync();

        var savedProfile = new CrosshairProfile
        {
            Id = "user-saved-1",
            Name = "Saved Cyan Core",
            Category = "Custom",
            Source = CrosshairSource.Custom,
            Settings = new CrosshairModel
            {
                ShapeMode = CrosshairShapeMode.LinesAndDot,
                ColorHex = "#00FFFF",
                InnerLines = new LineGroupSettings
                {
                    Enabled = true,
                    HorizontalLength = 4,
                    VerticalLength = 4,
                    Thickness = 2,
                    Offset = 2,
                    Opacity = 1
                },
                DynamicEffects = new DynamicEffectSettings
                {
                    ManualDynamicEnabled = false,
                    ExpandOnLeftClick = true,
                    ExpansionPixels = 4,
                    RecoverySpeed = 18
                }
            }
        };
        await coordinator.SaveAndApplyCrosshairAsync(savedProfile, setAsActive: true);

        var designerVm = new DesignerViewModel(coordinator, new WebVcrdbProvider(logger));
        designerVm.LoadProfile(savedProfile);

        Assert.False(designerVm.CanUndo);
        Assert.False(designerVm.CanResetToSaved);
        Assert.False(designerVm.HasUnsavedChanges);
        Assert.True(designerVm.HasExportedValorantCode);

        // 1. Edit length, enable Manual Dynamic, pulse Dynamic preview, pick Circle template, and randomize
        designerVm.InnerLengthH = 11;
        designerVm.ManualDynamicEnabled = true;
        designerVm.PulseDynamicPreviewCommand.Execute(null);
        Assert.True(designerVm.SimulatedDynamicSpread > 0.1);

        var circlePreset = designerVm.Presets.First(p => p.Model.ShapeMode == CrosshairShapeMode.Circle);
        designerVm.SelectPresetCommand.Execute(circlePreset);
        Assert.Equal(CrosshairShapeMode.Circle, designerVm.ShapeMode);
        Assert.Equal(savedProfile.Id, designerVm.EditingProfileId);

        designerVm.RandomizeCrosshairCommand.Execute(null);

        Assert.Equal(savedProfile.Id, designerVm.SelectedSavedProfile?.Id);
        Assert.True(designerVm.CanUndo);
        Assert.True(designerVm.CanResetToSaved);
        Assert.True(designerVm.HasUnsavedChanges);

        // 2. Undo steps backward to Circle template
        designerVm.UndoCommand.Execute(null);
        Assert.Equal(CrosshairShapeMode.Circle, designerVm.ShapeMode);

        // 3. Revert restores exact saved profile + zeroes SimulatedDynamicSpread
        designerVm.ResetToBaselineCommand.Execute(null);
        Assert.Equal("#00FFFF", designerVm.ColorHex);
        Assert.Equal(4, designerVm.InnerLengthH);
        Assert.False(designerVm.ManualDynamicEnabled);
        Assert.Equal(CrosshairShapeMode.LinesAndDot, designerVm.ShapeMode);
        Assert.Equal(0, designerVm.SimulatedDynamicSpread);
        Assert.False(designerVm.HasUnsavedChanges);

        // 4. Opening Import panel and previewing a code restores original saved profile when closed
        designerVm.OpenImportCodePanel();
        designerVm.ImportRawInput = "0;P;c;7;h;0;0l;9;0o;4;0a;1;1b;0";
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!designerVm.ImportIsValid && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }
        Assert.True(designerVm.ImportIsValid);
        Assert.Equal("#FF0000", designerVm.ColorHex);

        designerVm.ToggleImportPanelCommand.Execute(null);
        Assert.False(designerVm.IsImportPanelOpen);
        Assert.Equal("#00FFFF", designerVm.ColorHex);
        Assert.Equal(4, designerVm.InnerLengthH);

        // 5. Overwriting via Save still allows Undo / Revert back to initial pre-session saved settings
        designerVm.ManualDynamicEnabled = true;
        await designerVm.SaveChangesCommand.ExecuteAsync(null);
        Assert.False(designerVm.HasUnsavedChanges);
        Assert.True(designerVm.CanUndo);
        Assert.True(designerVm.CanResetToSaved);

        designerVm.UndoCommand.Execute(null);
        Assert.False(designerVm.ManualDynamicEnabled);
        Assert.True(designerVm.HasUnsavedChanges);

        // Saving again, then Revert restores initial loaded snapshot directly
        designerVm.ManualDynamicEnabled = true;
        await designerVm.SaveChangesCommand.ExecuteAsync(null);
        Assert.True(designerVm.CanResetToSaved);
        designerVm.ResetToBaselineCommand.Execute(null);
        Assert.False(designerVm.ManualDynamicEnabled);
        Assert.True(designerVm.HasUnsavedChanges);
    }

    [Fact]
    public async Task MainViewModel_NavigatingToDesigner_SyncsActiveProfileOnlyWhenClean()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs6"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib6.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings6.json"));
        var monitors = new MonitorService();
        var detector = new StubDetector();
        var startup = new StubStartup();
        var loc = new LocalizationService();
        var vcrdb = new WebVcrdbProvider(logger);
        var updateSvc = new StubUpdateService();

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, new StubOverlay(), detector, new StubHotkeys(),
            monitors, loc, startup, logger);

        var designerVm = new DesignerViewModel(coordinator, vcrdb);
        var mainVm = new MainViewModel(
            coordinator,
            loc,
            updateSvc,
            new DashboardViewModel(coordinator, monitors),
            new LibraryViewModel(coordinator, crossRepo),
            new ImportCodeViewModel(vcrdb, coordinator),
            designerVm,
            new GameProfilesViewModel(coordinator, detector, monitors),
            new SettingsViewModel(coordinator, monitors, startup, loc, logger, updateSvc),
            new AboutViewModel(logger, vcrdb, updateSvc, coordinator, loc));

        await mainVm.InitializeAsync();

        var secondProfile = new CrosshairProfile
        {
            Id = "user-second-2",
            Name = "Second Profile Pink",
            Category = "Custom",
            Source = CrosshairSource.Custom,
            Settings = new CrosshairModel { ColorHex = "#FF00FF" }
        };
        await coordinator.SaveAndApplyCrosshairAsync(secondProfile, setAsActive: false);

        mainVm.NavigateCommand.Execute(AppPage.Designer);
        var firstLoadedId = designerVm.EditingProfileId;
        Assert.NotEqual(secondProfile.Id, firstLoadedId);

        // Apply secondProfile externally while clean -> navigating back to Designer syncs it
        mainVm.NavigateCommand.Execute(AppPage.Library);
        await coordinator.ApplyCrosshairAsync(secondProfile);
        mainVm.NavigateCommand.Execute(AppPage.Designer);
        Assert.Equal(secondProfile.Id, designerVm.EditingProfileId);
        Assert.Equal("#FF00FF", designerVm.ColorHex);

        // Dirty edit in Designer -> applying another profile externally does NOT clobber unsaved edits
        designerVm.ColorHex = "#FFFF00";
        Assert.True(designerVm.HasUnsavedChanges);
        var thirdProfile = new CrosshairProfile
        {
            Id = "user-third-3",
            Name = "Third Profile Green",
            Category = "Custom",
            Source = CrosshairSource.Custom,
            Settings = new CrosshairModel { ColorHex = "#00FF00" }
        };
        await coordinator.SaveAndApplyCrosshairAsync(thirdProfile, setAsActive: true);
        mainVm.NavigateCommand.Execute(AppPage.Library);
        mainVm.NavigateCommand.Execute(AppPage.Designer);

        Assert.Equal(secondProfile.Id, designerVm.EditingProfileId);
        Assert.Equal("#FFFF00", designerVm.ColorHex);
    }

    [Fact]
    public async Task Designer_QuickImportAndNewCrosshair_AutoNameCrosshair1Through5AndSupportEnterSubmit()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs7"));
        var db = new SqliteDatabaseInitializer(Path.Combine(_tempDir, "lib7.db"));
        var crossRepo = new SqliteCrosshairRepository(db);
        var gameRepo = new SqliteGameProfileRepository(db);
        var settings = new JsonSettingsService(Path.Combine(_tempDir, "settings7.json"));

        using var coordinator = new CrossForgeCoordinator(
            settings, crossRepo, gameRepo, new StubOverlay(), new StubDetector(), new StubHotkeys(),
            new MonitorService(), new LocalizationService(), new StubStartup(), logger);
        await coordinator.InitializeAsync();

        var designerVm = new DesignerViewModel(coordinator, new WebVcrdbProvider(logger));

        Assert.False(designerVm.TryOpenImportWithClipboardText("hello world"));
        Assert.False(designerVm.IsImportPanelOpen);

        Assert.True(designerVm.TryOpenImportWithClipboardText("0;P;c;5;h;0;0l;4;0o;2;0a;1;1b;0"));
        Assert.True(designerVm.IsImportPanelOpen);
        await designerVm.SubmitImportCommand.ExecuteAsync(null);
        Assert.False(designerVm.IsImportPanelOpen);

        for (int i = 2; i <= 5; i++)
        {
            designerVm.OpenImportCodePanel();
            designerVm.ImportRawInput = "0;P;c;1;h;0;0l;5;0o;2;0a;1;1b;0";
            await designerVm.SubmitImportCommand.ExecuteAsync(null);
        }

        Assert.Equal(5, designerVm.SavedUserProfiles.Count);
        for (int i = 1; i <= 5; i++)
        {
            Assert.Contains(designerVm.SavedUserProfiles, p => p.Name == $"Crosshair {i}");
        }

        designerVm.CreateNewCrosshairCommand.Execute(null);
        Assert.Equal("Crosshair 6", designerVm.ProfileName);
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
