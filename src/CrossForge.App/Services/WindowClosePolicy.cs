namespace CrossForge.App.Services;

public enum WindowCloseAction
{
    HideToTray = 0,
    ExitApplication = 1
}

/// <summary>
/// Deterministic decision logic distinguishing user Hide-to-Tray close, explicit Tray/Close exit, and Windows session shutdown.
/// </summary>
public static class WindowClosePolicy
{
    public static WindowCloseAction DecideCloseAction(
        bool closeToTrayEnabled,
        bool isExplicitExitRequested,
        bool isSystemSessionEnding)
    {
        if (isExplicitExitRequested || isSystemSessionEnding)
        {
            return WindowCloseAction.ExitApplication;
        }

        return closeToTrayEnabled
            ? WindowCloseAction.HideToTray
            : WindowCloseAction.ExitApplication;
    }
}
