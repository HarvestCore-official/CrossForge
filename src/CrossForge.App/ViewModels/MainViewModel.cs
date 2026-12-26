using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Services;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.Infrastructure;

namespace CrossForge.App.ViewModels;

public enum AppPage
{
    Dashboard = 0,
    Library = 1,
    ImportCode = 2,
    Designer = 3,
    GameProfiles = 4,
    Settings = 5,
    About = 6
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly CrossForgeCoordinator _coordinator;
    private readonly ILocalizationService _loc;
    private readonly IUpdateService _updateService;
    private readonly DispatcherTimer _toastTimer;
    private bool _designerInitialized;
    private bool _skipNextDesignerSync;
    private bool _startupUpdateChecked;
    private UpdateReleaseInfo? _deferredStartupUpdate;
    private CancellationTokenSource? _downloadCts;

    public bool IsUiSuspended { get; private set; }
    public string AppVersionShort { get; }

    public event EventHandler? ExitForUpdateRequested;

    [ObservableProperty] private AppPage _selectedPage = AppPage.Dashboard;
    [ObservableProperty] private object? _currentPageViewModel;
    [ObservableProperty] private string _currentPageTitle = "แดชบอร์ด";
    [ObservableProperty] private string _currentPageSubtitle = string.Empty;
    [ObservableProperty] private bool _isOverlayActive;
    [ObservableProperty] private string _overlayStatusText = "Overlay เปิดอยู่";
    [ObservableProperty] private string _activeCrosshairName = "-";
    [ObservableProperty] private string _activeGameText = "Global";
    [ObservableProperty] private string _languageButtonLabel = "TH";
    [ObservableProperty] private string _closeToTrayStatus = "Close to Tray: ON";
    [ObservableProperty] private string? _toastMessage;
    [ObservableProperty] private ToastSeverity _toastSeverity = ToastSeverity.Info;
    [ObservableProperty] private bool _isToastVisible;

    // Update Modal State
    [ObservableProperty] private bool _isUpdateModalOpen;
    [ObservableProperty] private UpdateReleaseInfo? _pendingUpdateRelease;
    [ObservableProperty] private string _updateModalTitle = string.Empty;
    [ObservableProperty] private string _updateVersionComparison = string.Empty;
    [ObservableProperty] private string _updateReleaseNotes = string.Empty;
    [ObservableProperty] private string _updateFileSizeText = string.Empty;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private double _updateDownloadPercent;
    [ObservableProperty] private string _updateDownloadStatusText = string.Empty;
    [ObservableProperty] private string? _updateErrorMessage;
    [ObservableProperty] private bool _hasDirectInstaller;

    public DashboardViewModel Dashboard { get; }
    public LibraryViewModel Library { get; }
    public ImportCodeViewModel ImportCode { get; }
    public DesignerViewModel Designer { get; }
    public GameProfilesViewModel GameProfiles { get; }
    public SettingsViewModel Settings { get; }
    public AboutViewModel About { get; }
    public ILocalizationService Loc => _loc;

    public MainViewModel(
        CrossForgeCoordinator coordinator,
        ILocalizationService loc,
        IUpdateService updateService,
        DashboardViewModel dashboard,
        LibraryViewModel library,
        ImportCodeViewModel importCode,
        DesignerViewModel designer,
        GameProfilesViewModel gameProfiles,
        SettingsViewModel settings,
        AboutViewModel about)
    {
        _coordinator = coordinator;
        _loc = loc;
        _updateService = updateService;
        AppVersionShort = $"Crosshair Utility · v{updateService.CurrentVersion.ToString(3)}";
        Dashboard = dashboard;
        Library = library;
        ImportCode = importCode;
        Designer = designer;
        GameProfiles = gameProfiles;
        Settings = settings;
        About = about;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };

        _coordinator.StateChanged += (_, _) => SyncHeaderState();
        _coordinator.ToastRequested += (_, toast) => ShowToast(toast);
        _coordinator.UpdatePromptRequested += (_, release) => OpenUpdateModal(release);
        Dashboard.QuickNavigateRequested += (_, page) => Navigate(page);
        Library.NavigateRequested += (_, page) => Navigate(page);
        _coordinator.OpenInDesignerRequested += (_, profile) =>
        {
            _designerInitialized = true;
            _skipNextDesignerSync = true;
            if (profile is null)
            {
                Designer.CreateNewCrosshair();
            }
            else
            {
                Designer.LoadProfile(profile);
            }
            Navigate(AppPage.Designer);
        };
        _loc.LanguageChanged += (_, _) =>
        {
            SyncHeaderState();
            UpdatePageHeader();
            if (IsUpdateModalOpen)
            {
                UpdateModalTitle = _loc.Get("Update_ModalTitle");
            }
        };

        UpdatePageHeader();
    }

    public async Task InitializeAsync()
    {
        await _coordinator.InitializeAsync();
        if (!IsUiSuspended)
        {
            CurrentPageViewModel = ResolvePageViewModel(SelectedPage);
            RefreshPage(SelectedPage);
            SyncHeaderState();
            UpdatePageHeader();
        }
    }

    public void SuspendUiForTray()
    {
        if (IsUiSuspended) return;
        IsUiSuspended = true;
        _toastTimer.Stop();
        IsToastVisible = false;
        CurrentPageViewModel = null;
        Dashboard.Suspend();
        Library.Suspend();
        GameProfiles.Suspend();
        About.Suspend();
    }

    public void ResumeUiFromTray()
    {
        if (!IsUiSuspended) return;
        IsUiSuspended = false;
        Dashboard.Resume();
        Library.Resume();
        GameProfiles.Resume();
        About.Resume();
        CurrentPageViewModel = ResolvePageViewModel(SelectedPage);
        RefreshPage(SelectedPage);
        SyncHeaderState();
        UpdatePageHeader();

        if (_deferredStartupUpdate is not null)
        {
            var deferred = _deferredStartupUpdate;
            _deferredStartupUpdate = null;
            OpenUpdateModal(deferred);
        }
    }

    public async Task CheckForUpdatesOnStartupAsync()
    {
        if (_startupUpdateChecked || !_coordinator.Settings.AutoCheckUpdatesOnStartup)
        {
            return;
        }

        _startupUpdateChecked = true;
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            if (result.Status != UpdateCheckStatus.UpdateAvailable || result.LatestRelease is null)
            {
                return;
            }

            if (IsVersionSkipped(result.LatestRelease, _coordinator.Settings.SkippedUpdateVersion))
            {
                return;
            }

            if (IsUiSuspended)
            {
                _deferredStartupUpdate = result.LatestRelease;
            }
            else
            {
                OpenUpdateModal(result.LatestRelease);
            }
        }
        catch
        {
            // Keep startup quiet on unexpected update check errors
        }
    }

    public void OpenUpdateModal(UpdateReleaseInfo release)
    {
        PendingUpdateRelease = release;
        UpdateModalTitle = _loc.Get("Update_ModalTitle");
        UpdateVersionComparison = $"v{_updateService.CurrentVersion.ToString(3)}  →  v{release.Version.ToString(3)}";
        UpdateReleaseNotes = string.IsNullOrWhiteSpace(release.ReleaseNotes)
            ? (_loc.CurrentLanguage == "en-US" ? "Bug fixes and improvements." : "ปรับปรุงประสิทธิภาพและแก้ไขบั๊กทั่วไป")
            : release.ReleaseNotes.Trim();
        HasDirectInstaller = !string.IsNullOrWhiteSpace(release.InstallerDownloadUrl);
        UpdateFileSizeText = release.InstallerSizeBytes > 0
            ? $"{release.InstallerFileName ?? "Setup.exe"} ({release.InstallerSizeBytes / (1024.0 * 1024.0):F1} MB)"
            : (release.InstallerFileName ?? string.Empty);
        IsDownloadingUpdate = false;
        UpdateDownloadPercent = 0;
        UpdateDownloadStatusText = string.Empty;
        UpdateErrorMessage = null;
        IsUpdateModalOpen = true;
    }

    [RelayCommand]
    private async Task DownloadAndInstallUpdateAsync()
    {
        if (PendingUpdateRelease is null || IsDownloadingUpdate)
        {
            return;
        }

        if (!HasDirectInstaller)
        {
            _updateService.OpenReleasesPage(PendingUpdateRelease.HtmlUrl);
            return;
        }

        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();

        IsDownloadingUpdate = true;
        UpdateErrorMessage = null;
        UpdateDownloadPercent = 0;
        UpdateDownloadStatusText = _loc.Get("Update_Downloading");

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            UpdateDownloadPercent = p.Percent;
            if (p.TotalBytes is > 0)
            {
                double receivedMb = p.BytesReceived / (1024.0 * 1024.0);
                double totalMb = p.TotalBytes.Value / (1024.0 * 1024.0);
                UpdateDownloadStatusText = $"{_loc.Get("Update_Downloading")} {receivedMb:F1} / {totalMb:F1} MB ({p.Percent:F0}%)";
            }
            else
            {
                double receivedMb = p.BytesReceived / (1024.0 * 1024.0);
                UpdateDownloadStatusText = $"{_loc.Get("Update_Downloading")} {receivedMb:F1} MB";
            }
        });

        try
        {
            string installerPath = await _updateService.DownloadInstallerAsync(PendingUpdateRelease, progress, _downloadCts.Token);
            _updateService.LaunchInstallerAndExit(installerPath, () => ExitForUpdateRequested?.Invoke(this, EventArgs.Empty));
        }
        catch (OperationCanceledException)
        {
            IsDownloadingUpdate = false;
            UpdateDownloadPercent = 0;
            UpdateDownloadStatusText = string.Empty;
        }
        catch (Exception ex)
        {
            IsDownloadingUpdate = false;
            UpdateDownloadPercent = 0;
            UpdateDownloadStatusText = string.Empty;
            UpdateErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void CancelUpdateDownload()
    {
        _downloadCts?.Cancel();
    }

    [RelayCommand]
    private void DismissUpdateModal()
    {
        if (IsDownloadingUpdate)
        {
            _downloadCts?.Cancel();
        }
        IsUpdateModalOpen = false;
    }

    [RelayCommand]
    private async Task SkipThisUpdateVersionAsync()
    {
        var release = PendingUpdateRelease;
        if (IsDownloadingUpdate)
        {
            _downloadCts?.Cancel();
        }
        IsUpdateModalOpen = false;

        if (release is not null)
        {
            await _coordinator.UpdateSettingsAsync(s => s.SkippedUpdateVersion = release.Version.ToString(3));
        }
    }

    [RelayCommand]
    private void OpenUpdateReleasePage()
    {
        _updateService.OpenReleasesPage(PendingUpdateRelease?.HtmlUrl);
    }

    private static bool IsVersionSkipped(UpdateReleaseInfo release, string? skippedVersion)
    {
        if (string.IsNullOrWhiteSpace(skippedVersion)) return false;
        if (GitHubUpdateService.TryParseVersion(skippedVersion, out var parsedSkip))
        {
            return parsedSkip >= release.Version;
        }
        return string.Equals(skippedVersion.Trim(), release.TagName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void ShowToast(ToastNotification toast)
    {
        if (IsUiSuspended) return;
        ToastMessage = toast.Message;
        ToastSeverity = toast.Severity;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    [RelayCommand]
    private void DismissToast()
    {
        _toastTimer.Stop();
        IsToastVisible = false;
    }

    private void UpdatePageHeader()
    {
        var (titleKey, subKey) = SelectedPage switch
        {
            AppPage.Dashboard => ("Nav_Dashboard", "Subtitle_Dashboard"),
            AppPage.Library => ("Nav_Library", "Subtitle_Library"),
            AppPage.ImportCode => ("Nav_Import", "Subtitle_Import"),
            AppPage.Designer => ("Nav_Designer", "Subtitle_Designer"),
            AppPage.GameProfiles => ("Nav_GameProfiles", "Subtitle_GameProfiles"),
            AppPage.Settings => ("Nav_Settings", "Subtitle_Settings"),
            AppPage.About => ("Nav_About", "Subtitle_About"),
            _ => ("Nav_Dashboard", "Subtitle_Dashboard")
        };

        CurrentPageTitle = _loc.Get(titleKey);
        CurrentPageSubtitle = _loc.Get(subKey);
    }

    private void SyncHeaderState()
    {
        if (IsUiSuspended) return;
        bool overlayOn = _coordinator.Settings.OverlayEnabled && _coordinator.Settings.CrosshairVisible;
        IsOverlayActive = overlayOn;

        if (!_coordinator.Settings.OverlayEnabled)
        {
            OverlayStatusText = _loc.Get("Status_OverlayOff");
        }
        else if (!_coordinator.Settings.CrosshairVisible)
        {
            OverlayStatusText = _loc.Get("Status_CrosshairHidden");
        }
        else
        {
            OverlayStatusText = _loc.Get("Status_OverlayOn");
        }

        ActiveCrosshairName = _coordinator.ActiveProfile?.Name ?? "-";

        var decision = _coordinator.CurrentDecision;
        if (decision?.MatchedGame is not null)
        {
            ActiveGameText = $"{decision.MatchedGame.GameName} ({decision.MatchedGame.ExecutableName})";
        }
        else if (_coordinator.CurrentForeground is not null)
        {
            ActiveGameText = $"{_coordinator.CurrentForeground.ProcessName}.exe";
        }
        else
        {
            ActiveGameText = _coordinator.Settings.OverlayMode.ToString();
        }

        LanguageButtonLabel = _loc.CurrentLanguage == "en-US" ? "EN" : "TH";
        CloseToTrayStatus = _coordinator.Settings.CloseToTray
            ? _loc.Get("Tray_CloseNote")
            : _loc.Get("Tray_CloseExitNote");
    }

    [RelayCommand]
    private void Navigate(AppPage page)
    {
        bool openImport = page == AppPage.ImportCode;
        var targetPage = openImport ? AppPage.Designer : page;

        SelectedPage = targetPage;
        UpdatePageHeader();
        if (IsUiSuspended) return;

        CurrentPageViewModel = ResolvePageViewModel(targetPage);
        RefreshPage(targetPage);
        if (openImport)
        {
            Designer.OpenImportCodePanel();
        }
    }

    private object ResolvePageViewModel(AppPage page) => page switch
    {
        AppPage.Dashboard => Dashboard,
        AppPage.Library => Library,
        AppPage.ImportCode => ImportCode,
        AppPage.Designer => Designer,
        AppPage.GameProfiles => GameProfiles,
        AppPage.Settings => Settings,
        AppPage.About => About,
        _ => Dashboard
    };

    private void RefreshPage(AppPage page)
    {
        switch (page)
        {
            case AppPage.Dashboard:
                Dashboard.Refresh();
                break;
            case AppPage.Library:
                Library.Refresh();
                break;
            case AppPage.Designer:
                if (!_designerInitialized)
                {
                    _designerInitialized = true;
                    Designer.InitializeFromActive();
                }
                else if (_skipNextDesignerSync)
                {
                    _skipNextDesignerSync = false;
                }
                else
                {
                    Designer.SyncWithActiveIfClean();
                }
                break;
            case AppPage.GameProfiles:
                GameProfiles.Refresh();
                break;
            case AppPage.Settings:
                Settings.Refresh();
                break;
            case AppPage.About:
                About.Refresh();
                break;
        }
    }

    [RelayCommand]
    private async Task ToggleOverlayAsync() => await _coordinator.ToggleOverlayAsync();

    [RelayCommand]
    private async Task ToggleLanguageAsync()
    {
        var next = _coordinator.Settings.Language == "th-TH" ? "en-US" : "th-TH";
        await _coordinator.UpdateSettingsAsync(s => s.Language = next);
    }
}
