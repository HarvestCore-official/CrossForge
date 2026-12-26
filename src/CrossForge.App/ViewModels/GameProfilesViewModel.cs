using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Services;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using Microsoft.Win32;

namespace CrossForge.App.ViewModels;

public sealed record GameProfileDisplayItem(
    GameProfile Profile,
    string AssignedCrosshairName,
    string ProfileStatusText,
    string AutoSwitchText);

public sealed partial class GameProfilesViewModel : ObservableObject
{
    private readonly CrossForgeCoordinator _coordinator;
    private readonly IGameDetector _detector;
    private readonly IMonitorService _monitors;
    private bool _syncing;
    public bool IsSuspended { get; private set; }

    [ObservableProperty] private OverlayMode _selectedOverlayMode = OverlayMode.Global;
    [ObservableProperty] private CrosshairProfile? _selectedGlobalCrosshair;
    [ObservableProperty] private string? _editingId;
    [ObservableProperty] private string _gameName = string.Empty;
    [ObservableProperty] private string _executableName = string.Empty;
    [ObservableProperty] private string? _executableFullPath;
    [ObservableProperty] private CrosshairProfile? _selectedCrosshair;
    [ObservableProperty] private bool _autoSwitchEnabled = true;
    [ObservableProperty] private bool _overlayEnabled = true;
    [ObservableProperty] private bool _useCustomPosition;
    [ObservableProperty] private int _offsetX;
    [ObservableProperty] private int _offsetY;
    [ObservableProperty] private OverlayAnchorMode _anchorMode = OverlayAnchorMode.GameWindowCenter;
    [ObservableProperty] private string _selectedMonitorDeviceName = string.Empty;
    [ObservableProperty] private RunningProcessEntry? _selectedRunningProcess;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private GameProfileDisplayItem? _pendingDeleteItem;
    [ObservableProperty] private bool _isConfirmingDelete;
    [ObservableProperty] private bool _isEmpty;

    public ILocalizationService Loc => _coordinator.Loc;
    public ObservableCollection<GameProfileDisplayItem> GameProfileItems { get; } = [];
    public ObservableCollection<CrosshairProfile> AvailableCrosshairs { get; } = [];
    public ObservableCollection<RunningProcessEntry> RunningProcesses { get; } = [];
    public ObservableCollection<MonitorInfoModel> Monitors { get; } = [];

    public OverlayMode[] OverlayModes { get; } = Enum.GetValues<OverlayMode>();
    public OverlayAnchorMode[] AnchorModes { get; } = Enum.GetValues<OverlayAnchorMode>();

    public GameProfilesViewModel(CrossForgeCoordinator coordinator, IGameDetector detector, IMonitorService monitors)
    {
        _coordinator = coordinator;
        _detector = detector;
        _monitors = monitors;
        _coordinator.GameProfilesChanged += (_, _) => RefreshLists();
        _coordinator.ProfilesChanged += (_, _) => RefreshLists();
        _coordinator.Loc.LanguageChanged += (_, _) => RefreshLists();
    }

    public void Suspend()
    {
        IsSuspended = true;
        RunningProcesses.Clear();
        GameProfileItems.Clear();
    }

    public void Resume() => IsSuspended = false;

    public void Refresh()
    {
        if (IsSuspended) return;
        _syncing = true;
        try
        {
            SelectedOverlayMode = _coordinator.Settings.OverlayMode;
            RefreshLists();
            RefreshRunningProcesses();
            RefreshMonitors();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshLists()
    {
        if (IsSuspended) return;
        var prevSync = _syncing;
        _syncing = true;
        try
        {
            var prevId = SelectedCrosshair?.Id;
            var globalId = _coordinator.Settings.GlobalProfileId ?? _coordinator.Settings.ActiveProfileId;

            AvailableCrosshairs.Clear();
            foreach (var c in _coordinator.Crosshairs) AvailableCrosshairs.Add(c);

            SelectedCrosshair = AvailableCrosshairs.FirstOrDefault(c => c.Id == prevId) ?? AvailableCrosshairs.FirstOrDefault();
            SelectedGlobalCrosshair = AvailableCrosshairs.FirstOrDefault(c => c.Id == globalId) ?? AvailableCrosshairs.FirstOrDefault();

            var crosshairLookup = _coordinator.Crosshairs.ToDictionary(c => c.Id, c => c.Name, StringComparer.OrdinalIgnoreCase);
            var loc = _coordinator.Loc;

            GameProfileItems.Clear();
            foreach (var g in _coordinator.GameProfiles)
            {
                string assignedName = !string.IsNullOrWhiteSpace(g.CrosshairProfileId) &&
                                      crosshairLookup.TryGetValue(g.CrosshairProfileId, out var name)
                    ? name
                    : loc.Get("Game_GlobalDefaultName");

                GameProfileItems.Add(new GameProfileDisplayItem(
                    g,
                    assignedName,
                    g.OverlayEnabled ? loc.Get("Game_OverlayOnBadge") : loc.Get("Game_OverlayOffBadge"),
                    g.AutoSwitchEnabled ? loc.Get("Game_AutoOnBadge") : loc.Get("Game_ManualBadge")));
            }

            IsEmpty = GameProfileItems.Count == 0;
        }
        finally
        {
            _syncing = prevSync;
        }
    }

    [RelayCommand]
    private void RefreshRunningProcesses()
    {
        RunningProcesses.Clear();
        foreach (var proc in _detector.GetRunningWindowedProcesses())
        {
            RunningProcesses.Add(proc);
        }
    }

    private void RefreshMonitors()
    {
        Monitors.Clear();
        foreach (var m in _monitors.GetMonitors()) Monitors.Add(m);
        if (string.IsNullOrEmpty(SelectedMonitorDeviceName))
        {
            SelectedMonitorDeviceName = Monitors.FirstOrDefault(m => m.IsPrimary)?.DeviceName ?? string.Empty;
        }
    }

    async partial void OnSelectedOverlayModeChanged(OverlayMode value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.OverlayMode = value);
        _coordinator.PublishToast($"เปลี่ยนโหมดเป็น {value}", ToastSeverity.Info);
    }

    async partial void OnSelectedGlobalCrosshairChanged(CrosshairProfile? value)
    {
        if (_syncing || value is null) return;
        await _coordinator.UpdateSettingsAsync(s =>
        {
            s.GlobalProfileId = value.Id;
            if (s.OverlayMode != OverlayMode.PerGame)
            {
                s.ActiveProfileId = value.Id;
            }
        });
        _coordinator.PublishToast($"ตั้งค่า Global Crosshair เป็น '{value.Name}'", ToastSeverity.Success);
    }

    partial void OnSelectedRunningProcessChanged(RunningProcessEntry? value)
    {
        if (value is null) return;
        GameName = value.ProcessName;
        ExecutableName = value.ExecutableName;
        ExecutableFullPath = value.ExecutablePath;
    }

    [RelayCommand]
    private void BrowseExecutable()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Game Executable (*.exe)|*.exe"
        };
        if (dlg.ShowDialog() != true) return;

        ExecutableFullPath = dlg.FileName;
        ExecutableName = Path.GetFileName(dlg.FileName);
        if (string.IsNullOrWhiteSpace(GameName))
        {
            GameName = Path.GetFileNameWithoutExtension(dlg.FileName);
        }
    }

    [RelayCommand]
    private void EditGame(GameProfileDisplayItem? item)
    {
        if (item is null) return;
        var profile = item.Profile;
        EditingId = profile.Id;
        GameName = profile.GameName;
        ExecutableName = profile.ExecutableName;
        ExecutableFullPath = profile.ExecutableFullPath;
        SelectedCrosshair = AvailableCrosshairs.FirstOrDefault(c => c.Id == profile.CrosshairProfileId) ?? AvailableCrosshairs.FirstOrDefault();
        AutoSwitchEnabled = profile.AutoSwitchEnabled;
        OverlayEnabled = profile.OverlayEnabled;
        UseCustomPosition = profile.UseCustomPosition;
        OffsetX = profile.OffsetX;
        OffsetY = profile.OffsetY;
        AnchorMode = profile.AnchorMode;
        SelectedMonitorDeviceName = profile.PreferredMonitorDeviceName ?? string.Empty;
        StatusMessage = $"กำลังแก้ไขโปรไฟล์เกม {profile.GameName}";
    }

    [RelayCommand]
    private void NewGame()
    {
        EditingId = null;
        GameName = string.Empty;
        ExecutableName = string.Empty;
        ExecutableFullPath = null;
        AutoSwitchEnabled = true;
        OverlayEnabled = true;
        UseCustomPosition = false;
        OffsetX = 0;
        OffsetY = 0;
        AnchorMode = OverlayAnchorMode.GameWindowCenter;
        StatusMessage = null;
    }

    [RelayCommand]
    private async Task SaveGameProfileAsync()
    {
        if (string.IsNullOrWhiteSpace(ExecutableName))
        {
            StatusMessage = "กรุณาระบุชื่อไฟล์เกม เช่น ROBRUN.exe หรือเลือกจากโปรแกรมที่กำลังทำงาน";
            return;
        }

        var exe = Path.GetFileName(ExecutableName.Trim());
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";

        var profile = new GameProfile
        {
            Id = EditingId ?? Guid.NewGuid().ToString("N"),
            GameName = string.IsNullOrWhiteSpace(GameName) ? Path.GetFileNameWithoutExtension(exe) : GameName.Trim(),
            ExecutableName = exe,
            ExecutableFullPath = ExecutableFullPath,
            CrosshairProfileId = SelectedCrosshair?.Id,
            AutoSwitchEnabled = AutoSwitchEnabled,
            OverlayEnabled = OverlayEnabled,
            UseCustomPosition = UseCustomPosition,
            OffsetX = OffsetX,
            OffsetY = OffsetY,
            PreferredMonitorDeviceName = string.IsNullOrWhiteSpace(SelectedMonitorDeviceName) ? null : SelectedMonitorDeviceName,
            AnchorMode = AnchorMode
        };

        await _coordinator.SaveGameProfileAsync(profile);
        NewGame();
        StatusMessage = $"บันทึกโปรไฟล์เกม '{profile.GameName}' ({profile.ExecutableName}) เรียบร้อย";
        _coordinator.PublishToast($"บันทึกโปรไฟล์เกม '{profile.GameName}' แล้ว", ToastSeverity.Success);
    }

    [RelayCommand]
    private void RequestDelete(GameProfileDisplayItem? item)
    {
        if (item is null) return;
        PendingDeleteItem = item;
        IsConfirmingDelete = true;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (PendingDeleteItem is null) return;
        var name = PendingDeleteItem.Profile.GameName;
        var id = PendingDeleteItem.Profile.Id;
        await _coordinator.DeleteGameProfileAsync(id);
        if (EditingId == id) NewGame();
        PendingDeleteItem = null;
        IsConfirmingDelete = false;
        StatusMessage = $"ลบโปรไฟล์เกม '{name}' แล้ว";
        _coordinator.PublishToast($"ลบโปรไฟล์เกม '{name}' แล้ว", ToastSeverity.Info);
    }

    [RelayCommand]
    private void CancelDelete()
    {
        PendingDeleteItem = null;
        IsConfirmingDelete = false;
    }
}
