using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Services;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.App.ViewModels;

public sealed partial class AboutViewModel : ObservableObject
{
    private readonly IAppLogger _logger;
    private readonly IVcrdbProvider _vcrdb;
    private readonly IUpdateService _updateService;
    private readonly CrossForgeCoordinator _coordinator;
    private readonly ILocalizationService _loc;

    [ObservableProperty] private string _appVersion;
    [ObservableProperty] private string _logDirectory = string.Empty;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private string? _updateStatusText;

    public ILocalizationService Loc => _loc;
    public ObservableCollection<string> RecentLogs { get; } = [];
    public bool IsSuspended { get; private set; }

    public void Suspend()
    {
        IsSuspended = true;
        RecentLogs.Clear();
    }

    public void Resume() => IsSuspended = false;

    public AboutViewModel(
        IAppLogger logger,
        IVcrdbProvider vcrdb,
        IUpdateService updateService,
        CrossForgeCoordinator coordinator,
        ILocalizationService loc)
    {
        _logger = logger;
        _vcrdb = vcrdb;
        _updateService = updateService;
        _coordinator = coordinator;
        _loc = loc;
        _appVersion = $"CrossForge v{updateService.CurrentVersion.ToString(3)} (.NET 10 / WPF / SkiaSharp / Win32 Layered Overlay)";
    }

    public void Refresh()
    {
        if (IsSuspended) return;
        LogDirectory = _logger.LogDirectory;
        RecentLogs.Clear();
        foreach (var line in _logger.GetRecentLines(120).Reverse())
        {
            RecentLogs.Add(line);
        }
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates) return;
        IsCheckingUpdates = true;
        UpdateStatusText = _loc.Get("Update_Checking");

        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable when result.LatestRelease is not null:
                    UpdateStatusText = $"{_loc.Get("Update_ModalTitle")}: v{result.LatestRelease.Version.ToString(3)}";
                    _coordinator.RequestUpdatePrompt(result.LatestRelease);
                    break;
                case UpdateCheckStatus.UpToDate:
                    UpdateStatusText = _loc.Get("Update_UpToDate", _updateService.CurrentVersion.ToString(3));
                    _coordinator.PublishToast(UpdateStatusText, ToastSeverity.Success);
                    break;
                case UpdateCheckStatus.NoReleasesYet:
                    UpdateStatusText = _loc.Get("Update_NoReleases");
                    _coordinator.PublishToast(UpdateStatusText, ToastSeverity.Info);
                    break;
                default:
                    UpdateStatusText = _loc.Get("Update_NetworkError");
                    _coordinator.PublishToast(UpdateStatusText, ToastSeverity.Warning);
                    break;
            }
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private void OpenGitHubReleases() => _updateService.OpenReleasesPage();

    [RelayCommand]
    private void RefreshLogs() => Refresh();

    [RelayCommand]
    private void OpenVcrdbHome() => _vcrdb.OpenHomeInBrowser();

    [RelayCommand]
    private void OpenVcrdbBuilder() => _vcrdb.OpenBuilderInBrowser();

    [RelayCommand]
    private void OpenVcrdbFaq() => _vcrdb.OpenUrlInBrowser("https://www.vcrdb.net/faq");
}
