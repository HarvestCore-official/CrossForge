using System.IO;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using CrossForge.GameDetection;
using CrossForge.Infrastructure;
using CrossForge.ProfileManager;
using Xunit;

namespace CrossForge.Tests;

public sealed class ProfileAndGameDetectionTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "CrossForgeTests", Guid.NewGuid().ToString("N"));

    private sealed class FakeMonitorService : IMonitorService
    {
        private readonly MonitorInfoModel _primary = new(@"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 96, 96);
        public IReadOnlyList<MonitorInfoModel> GetMonitors() => [_primary];
        public MonitorInfoModel? GetPrimaryMonitor() => _primary;
        public MonitorInfoModel? FindMonitorByDeviceName(string? deviceName) => _primary;
        public MonitorInfoModel? FindMonitorContainingPoint(int x, int y) => _primary;
    }

    [Fact]
    public async Task SqliteRepositories_SeedsSavesDuplicatesDeletesAndExportsImportsJson()
    {
        var dbPath = Path.Combine(_tempDir, "test.db");
        var dbInit = new SqliteDatabaseInitializer(dbPath);
        var crosshairs = new SqliteCrosshairRepository(dbInit);
        var games = new SqliteGameProfileRepository(dbInit);

        await crosshairs.InitializeAsync();
        var seeded = await crosshairs.GetAllAsync();
        Assert.Equal(12, seeded.Count);

        var custom = new CrosshairProfile
        {
            Name = "My Custom Dot",
            Category = "Custom",
            IsFavorite = true,
            Source = CrosshairSource.Custom,
            Settings = CrosshairPresets.GetDesignerPresets()[0].Model.Clone()
        };
        await crosshairs.SaveAsync(custom);

        var loaded = await crosshairs.GetByIdAsync(custom.Id);
        Assert.NotNull(loaded);
        Assert.Equal("My Custom Dot", loaded!.Name);

        var json = await crosshairs.ExportJsonAsync([custom.Id]);
        var imported = await crosshairs.ImportJsonAsync(json);
        Assert.Single(imported);
        Assert.NotEqual(custom.Id, imported[0].Id); // Cloned with new ID to prevent collision
        Assert.Equal("My Custom Dot", imported[0].Name);

        await crosshairs.DeleteAsync(imported[0].Id);
        Assert.Null(await crosshairs.GetByIdAsync(imported[0].Id));

        var game = new GameProfile
        {
            GameName = "ROB RUN",
            ExecutableName = "ROBRUN.exe",
            CrosshairProfileId = custom.Id,
            AutoSwitchEnabled = true,
            OverlayEnabled = true
        };
        await games.SaveAsync(game);
        var foundGame = await games.GetByExecutableAsync("robrun.exe");
        Assert.NotNull(foundGame);
        Assert.Equal("ROB RUN", foundGame!.GameName);

        await games.DeleteAsync(game.Id);
        Assert.Null(await games.GetByExecutableAsync("ROBRUN.exe"));
    }

    [Fact]
    public async Task JsonSettingsService_RoundTripsUserConfiguration()
    {
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        var svc = new JsonSettingsService(settingsPath);

        var s = await svc.LoadAsync();
        s.OverlayMode = OverlayMode.PerGame;
        s.VisibilityRule = OverlayVisibilityRule.ShowOnlyInSelectedGames;
        s.Language = "en-US";
        s.GlobalOffsetX = 12;
        s.GlobalOffsetY = -8;
        await svc.SaveAsync(s);

        var svc2 = new JsonSettingsService(settingsPath);
        var loaded = await svc2.LoadAsync();
        Assert.Equal(OverlayMode.PerGame, loaded.OverlayMode);
        Assert.Equal(OverlayVisibilityRule.ShowOnlyInSelectedGames, loaded.VisibilityRule);
        Assert.Equal("en-US", loaded.Language);
        Assert.Equal(12, loaded.GlobalOffsetX);
        Assert.Equal(-8, loaded.GlobalOffsetY);
    }

    [Fact]
    public void GameProfileMatcher_SwitchesForRobRunAndValorantAndRevertsToGlobalOnExit()
    {
        var monitors = new FakeMonitorService();
        var matcher = new GameProfileMatcher();

        var globalCrosshair = new CrosshairProfile { Id = "global", Name = "Global Cross" };
        var robCrosshair = new CrosshairProfile { Id = "robrun", Name = "ROBRUN Cross" };
        var valCrosshair = new CrosshairProfile { Id = "val", Name = "VAL Cross" };
        var crosshairs = new[] { globalCrosshair, robCrosshair, valCrosshair };

        var games = new[]
        {
            new GameProfile
            {
                GameName = "ROB RUN",
                ExecutableName = "ROBRUN.exe",
                CrosshairProfileId = "robrun",
                AutoSwitchEnabled = true,
                OverlayEnabled = true,
                UseCustomPosition = true,
                OffsetX = 4,
                OffsetY = -2,
                AnchorMode = OverlayAnchorMode.GameWindowCenter
            },
            new GameProfile
            {
                GameName = "VALORANT",
                ExecutableName = "VALORANT-Win64-Shipping.exe",
                CrosshairProfileId = "val",
                AutoSwitchEnabled = true,
                OverlayEnabled = true
            }
        };

        var settings = new AppSettings
        {
            OverlayEnabled = true,
            CrosshairVisible = true,
            OverlayMode = OverlayMode.PerGame,
            VisibilityRule = OverlayVisibilityRule.AlwaysShow,
            ActiveProfileId = "global",
            GlobalProfileId = "global"
        };

        // 1. Open ROB RUN -> loads ROBRUN crosshair + custom offset
        var fgRob = new ForegroundWindowInfo(10, 1001, "ROBRUN", @"C:\Games\ROBRUN.exe", "ROB RUN", new PixelRect(100, 50, 1380, 770), false, false, false, false);
        var robDecision = matcher.Resolve(settings, crosshairs, games, fgRob, monitors, ownProcessId: 999);
        Assert.True(robDecision.ShouldShow);
        Assert.Equal("robrun", robDecision.SelectedProfile?.Id);
        Assert.Equal(4, robDecision.OffsetX);
        Assert.Equal(-2, robDecision.OffsetY);
        Assert.Equal(OverlayAnchorMode.GameWindowCenter, robDecision.AnchorMode);

        // 2. Open VALORANT -> loads VALORANT profile
        var fgVal = new ForegroundWindowInfo(20, 1002, "VALORANT-Win64-Shipping", null, "VALORANT  ", new PixelRect(0, 0, 1920, 1080), false, true, true, true);
        var valDecision = matcher.Resolve(settings, crosshairs, games, fgVal, monitors, ownProcessId: 999);
        Assert.True(valDecision.ShouldShow);
        Assert.Equal("val", valDecision.SelectedProfile?.Id);
        Assert.NotNull(valDecision.CompatibilityNotice); // Exclusive fullscreen notice triggered

        // 3. Close game / switch to Notepad -> reverts to Global Cross
        var fgOther = new ForegroundWindowInfo(30, 1003, "notepad", @"C:\Windows\notepad.exe", "Untitled", new PixelRect(10, 10, 800, 600), false, false, false, false);
        var otherDecision = matcher.Resolve(settings, crosshairs, games, fgOther, monitors, ownProcessId: 999);
        Assert.True(otherDecision.ShouldShow);
        Assert.Equal("global", otherDecision.SelectedProfile?.Id);

        // 4. ShowOnlyInSelectedGames hides on Notepad, shows on ROB RUN
        settings.VisibilityRule = OverlayVisibilityRule.ShowOnlyInSelectedGames;
        Assert.False(matcher.Resolve(settings, crosshairs, games, fgOther, monitors, 999).ShouldShow);
        Assert.True(matcher.Resolve(settings, crosshairs, games, fgRob, monitors, 999).ShouldShow);

        // 5. Manual mode always keeps user's chosen ActiveProfileId even when game opens
        settings.VisibilityRule = OverlayVisibilityRule.AlwaysShow;
        settings.OverlayMode = OverlayMode.Manual;
        Assert.Equal("global", matcher.Resolve(settings, crosshairs, games, fgRob, monitors, 999).SelectedProfile?.Id);
    }

    [Fact]
    public async Task WebVcrdbProvider_ExtractsBuilderUrlOfflineAndRespectsNoApiFallback()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs"));
        var provider = new WebVcrdbProvider(logger);

        var builderResult = await provider.ResolveInputAsync("https://www.vcrdb.net/builder?c=0%3BP%3Bc%3B5%3B0l%3B4");
        Assert.Equal(VcrdbLookupStatus.CodeExtracted, builderResult.Status);
        Assert.Equal("0;P;c;5;0l;4", builderResult.ExtractedCode);

        var directResult = await provider.ResolveInputAsync("0;P;h;0;0l;4;0o;0");
        Assert.Equal(VcrdbLookupStatus.CodeExtracted, directResult.Status);
        Assert.Equal("0;P;h;0;0l;4;0o;0", directResult.ExtractedCode);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore SQLite shared handle delay on temp cleanup
        }
    }
}
