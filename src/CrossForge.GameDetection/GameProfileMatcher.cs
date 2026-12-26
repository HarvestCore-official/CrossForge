using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.GameDetection;

public sealed record OverlayResolutionDecision(
    bool ShouldShow,
    CrosshairProfile? SelectedProfile,
    GameProfile? MatchedGame,
    MonitorInfoModel? TargetMonitor,
    OverlayAnchorMode AnchorMode,
    PixelRect? GameWindowRect,
    int OffsetX,
    int OffsetY,
    string? CompatibilityNotice);

/// <summary>
/// Pure deterministic resolver mapping ForegroundWindowInfo, OverlayMode, VisibilityRule, and GameProfiles to overlay state.
/// </summary>
public sealed class GameProfileMatcher
{
    public OverlayResolutionDecision Resolve(
        AppSettings settings,
        IReadOnlyList<CrosshairProfile> crosshairs,
        IReadOnlyList<GameProfile> gameProfiles,
        ForegroundWindowInfo? foreground,
        IMonitorService monitorService,
        uint ownProcessId)
    {
        var fallbackCrosshair = ResolveProfile(crosshairs, settings.ActiveProfileId)
                                ?? ResolveProfile(crosshairs, settings.GlobalProfileId)
                                ?? crosshairs.FirstOrDefault();

        var defaultMonitor = monitorService.FindMonitorByDeviceName(settings.SelectedMonitorDeviceName);

        if (!settings.OverlayEnabled || !settings.CrosshairVisible || fallbackCrosshair is null)
        {
            return new OverlayResolutionDecision(
                false, fallbackCrosshair, null, defaultMonitor,
                OverlayAnchorMode.MonitorCenter, null, settings.GlobalOffsetX, settings.GlobalOffsetY, null);
        }

        // Match foreground executable against configured GameProfiles
        GameProfile? matchedGame = null;
        if (foreground is not null)
        {
            string fgExe = !string.IsNullOrEmpty(foreground.ExecutablePath)
                ? Path.GetFileName(foreground.ExecutablePath)
                : foreground.ProcessName + ".exe";

            matchedGame = gameProfiles.FirstOrDefault(g =>
                g.AutoSwitchEnabled &&
                (string.Equals(NormalizeExe(g.ExecutableName), NormalizeExe(fgExe), StringComparison.OrdinalIgnoreCase) ||
                 (!string.IsNullOrEmpty(g.ExecutableFullPath) && !string.IsNullOrEmpty(foreground.ExecutablePath) &&
                  string.Equals(g.ExecutableFullPath, foreground.ExecutablePath, StringComparison.OrdinalIgnoreCase))));
        }

        // Select effective crosshair & positioning
        CrosshairProfile? chosenCrosshair = fallbackCrosshair;
        MonitorInfoModel? targetMonitor = defaultMonitor;
        OverlayAnchorMode anchorMode = OverlayAnchorMode.MonitorCenter;
        PixelRect? gameRect = null;
        int offsetX = settings.GlobalOffsetX;
        int offsetY = settings.GlobalOffsetY;

        if (settings.OverlayMode == OverlayMode.PerGame && matchedGame is not null)
        {
            if (!matchedGame.OverlayEnabled)
            {
                return new OverlayResolutionDecision(
                    false, chosenCrosshair, matchedGame, defaultMonitor,
                    OverlayAnchorMode.MonitorCenter, foreground?.WindowRect, offsetX, offsetY, null);
            }

            if (!string.IsNullOrWhiteSpace(matchedGame.CrosshairProfileId))
            {
                chosenCrosshair = ResolveProfile(crosshairs, matchedGame.CrosshairProfileId) ?? fallbackCrosshair;
            }

            if (!string.IsNullOrWhiteSpace(matchedGame.PreferredMonitorDeviceName))
            {
                targetMonitor = monitorService.FindMonitorByDeviceName(matchedGame.PreferredMonitorDeviceName);
            }
            else if (foreground is { WindowRect.Width: > 0 })
            {
                targetMonitor = monitorService.FindMonitorContainingPoint(foreground.WindowRect.CenterX, foreground.WindowRect.CenterY)
                                ?? defaultMonitor;
            }

            anchorMode = matchedGame.AnchorMode;
            gameRect = foreground?.WindowRect;
            if (matchedGame.UseCustomPosition)
            {
                offsetX = matchedGame.OffsetX;
                offsetY = matchedGame.OffsetY;
            }
        }
        else if (settings.OverlayMode == OverlayMode.Global && matchedGame is not null)
        {
            if (!matchedGame.OverlayEnabled)
            {
                return new OverlayResolutionDecision(
                    false, chosenCrosshair, matchedGame, defaultMonitor,
                    OverlayAnchorMode.MonitorCenter, foreground?.WindowRect, offsetX, offsetY, null);
            }

            if (!string.IsNullOrWhiteSpace(matchedGame.CrosshairProfileId))
            {
                chosenCrosshair = ResolveProfile(crosshairs, matchedGame.CrosshairProfileId) ?? fallbackCrosshair;
            }

            anchorMode = matchedGame.AnchorMode;
            gameRect = foreground?.WindowRect;
            if (matchedGame.UseCustomPosition)
            {
                offsetX = matchedGame.OffsetX;
                offsetY = matchedGame.OffsetY;
            }
        }

        // Evaluate Visibility Rules
        bool isOwnProcess = foreground is not null && foreground.ProcessId == ownProcessId;
        bool isDesktopShell = foreground is not null &&
                              string.Equals(foreground.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase) &&
                              string.IsNullOrWhiteSpace(foreground.WindowTitle);

        bool shouldShow = settings.VisibilityRule switch
        {
            OverlayVisibilityRule.AlwaysShow => true,
            OverlayVisibilityRule.AutoHide => foreground is not null && !foreground.IsMinimized && !isOwnProcess && !isDesktopShell,
            OverlayVisibilityRule.HideWhenNotFocused => foreground is not null && !foreground.IsMinimized && !isOwnProcess &&
                (matchedGame is not null || !isDesktopShell),
            OverlayVisibilityRule.ShowOnlyInSelectedGames => matchedGame is not null && matchedGame.OverlayEnabled && foreground is { IsMinimized: false },
            _ => true
        };

        // Exclusive Fullscreen / Protected Process compatibility notice
        string? notice = null;
        if (foreground is { IsExclusiveFullscreenLikely: true })
        {
            notice = $"ตรวจพบโหมด Exclusive Fullscreen บน {foreground.ProcessName} — หากเป้าไม่แสดงทับเกม ให้เปลี่ยนการตั้งค่า Display ของเกมเป็น Borderless Windowed";
        }
        else if (foreground is { IsProcessPathProtected: true } && matchedGame is not null)
        {
            notice = $"{foreground.ProcessName} จำกัดสิทธิ์ Path ของ Process (Anti-Cheat / Elevated) — CrossForge ทำงานแบบ External Overlay ภายนอกเท่านั้น";
        }

        return new OverlayResolutionDecision(
            shouldShow,
            chosenCrosshair,
            matchedGame,
            targetMonitor,
            anchorMode,
            gameRect,
            offsetX,
            offsetY,
            notice);
    }

    private static CrosshairProfile? ResolveProfile(IReadOnlyList<CrosshairProfile> list, string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : list.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeExe(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return string.Empty;
        var name = Path.GetFileName(exe.Trim());
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
    }
}
