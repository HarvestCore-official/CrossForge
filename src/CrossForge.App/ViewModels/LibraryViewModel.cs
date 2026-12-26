using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Services;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using Microsoft.Win32;

namespace CrossForge.App.ViewModels;

public enum LibraryTab
{
    MyCrosshairs = 0,
    PresetGallery = 1
}

public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly CrossForgeCoordinator _coordinator;
    private readonly ICrosshairRepository _repo;

    [ObservableProperty] private LibraryTab _activeTab = LibraryTab.PresetGallery;
    [ObservableProperty] private int _myCrosshairsCount;
    [ObservableProperty] private int _galleryCount;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedCategory = "All";
    [ObservableProperty] private string _selectedSort = "Favorite";
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private CrosshairProfile? _selectedProfileForRename;
    [ObservableProperty] private string _renameText = string.Empty;
    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private CrosshairProfile? _pendingDeleteProfile;
    [ObservableProperty] private bool _isConfirmingDelete;
    [ObservableProperty] private bool _isEmpty;

    public bool IsMyCrosshairsTab => ActiveTab == LibraryTab.MyCrosshairs;
    public bool IsGalleryTab => ActiveTab == LibraryTab.PresetGallery;
    public ILocalizationService Loc => _coordinator.Loc;

    public ObservableCollection<CrosshairProfile> FilteredProfiles { get; } = [];
    public ObservableCollection<string> Categories { get; } = ["All", "Favorites"];
    public string[] SortOptions { get; } = ["Favorite", "Modified", "Name"];

    public event EventHandler<AppPage>? NavigateRequested;

    public LibraryViewModel(CrossForgeCoordinator coordinator, ICrosshairRepository repo)
    {
        _coordinator = coordinator;
        _repo = repo;
        _coordinator.ProfilesChanged += (_, _) => Refresh();
        Refresh();
    }

    public bool IsSuspended { get; private set; }

    public void Suspend()
    {
        IsSuspended = true;
        FilteredProfiles.Clear();
    }

    public void Resume() => IsSuspended = false;

    public void Refresh()
    {
        if (IsSuspended) return;

        var allPersisted = _coordinator.Crosshairs;
        var userProfiles = allPersisted.Where(p => !p.IsBuiltInGalleryItem).ToList();
        var persistedById = allPersisted.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

        var galleryProfiles = CrosshairPresets.GetBuiltInGalleryCatalog()
            .Select(g =>
            {
                if (persistedById.TryGetValue(g.Id, out var saved))
                {
                    g.IsFavorite = saved.IsFavorite;
                }
                return g;
            })
            .ToList();

        MyCrosshairsCount = userProfiles.Count;
        GalleryCount = galleryProfiles.Count;

        var sourceList = ActiveTab == LibraryTab.MyCrosshairs ? userProfiles : galleryProfiles;

        var cats = sourceList.Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c).ToList();

        var previousCat = SelectedCategory;
        Categories.Clear();
        Categories.Add("All");
        Categories.Add("Favorites");
        foreach (var c in cats) Categories.Add(c);
        SelectedCategory = Categories.Contains(previousCat) ? previousCat : "All";

        IEnumerable<CrosshairProfile> query = sourceList;
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var term = SearchQuery.Trim();
            query = query.Where(p =>
                p.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                p.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (p.OriginalValorantCode?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (SelectedCategory == "Favorites")
        {
            query = query.Where(p => p.IsFavorite);
        }
        else if (SelectedCategory != "All")
        {
            query = query.Where(p => string.Equals(p.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedSort switch
        {
            "Name" => query.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "Modified" => query.OrderByDescending(p => p.ModifiedAtUtc),
            _ => query.OrderByDescending(p => p.IsFavorite).ThenByDescending(p => p.ModifiedAtUtc)
        };

        FilteredProfiles.Clear();
        foreach (var item in query) FilteredProfiles.Add(item);
        IsEmpty = FilteredProfiles.Count == 0;
    }

    partial void OnActiveTabChanged(LibraryTab value)
    {
        OnPropertyChanged(nameof(IsMyCrosshairsTab));
        OnPropertyChanged(nameof(IsGalleryTab));
        IsRenaming = false;
        IsConfirmingDelete = false;
        Refresh();
    }

    partial void OnSearchQueryChanged(string value) => Refresh();
    partial void OnSelectedCategoryChanged(string value) => Refresh();
    partial void OnSelectedSortChanged(string value) => Refresh();

    [RelayCommand]
    private void SelectTab(LibraryTab tab) => ActiveTab = tab;

    [RelayCommand]
    private async Task ApplyProfileAsync(CrosshairProfile? profile)
    {
        if (profile is null) return;
        if (profile.IsBuiltInGalleryItem &&
            !_coordinator.Crosshairs.Any(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase)))
        {
            await _repo.SaveAsync(profile);
            await _coordinator.ReloadCrosshairsAsync();
        }

        await _coordinator.ApplyCrosshairAsync(profile);
        StatusMessage = $"ใช้งาน '{profile.Name}' เป็นเป้า Overlay ปัจจุบันแล้ว";
        _coordinator.PublishToast($"ใช้งาน '{profile.Name}' เรียบร้อย", ToastSeverity.Success);
    }

    [RelayCommand]
    private async Task SaveGalleryItemToMyCrosshairsAsync(CrosshairProfile? profile)
    {
        if (profile is null) return;
        var copy = profile.Clone(newId: true);
        copy.Source = string.IsNullOrWhiteSpace(profile.OriginalValorantCode)
            ? CrosshairSource.Custom
            : CrosshairSource.ValorantImport;
        copy.IsFavorite = false;

        await _coordinator.SaveAndApplyCrosshairAsync(copy, setAsActive: false);
        StatusMessage = $"บันทึก '{copy.Name}' ลงใน 'เป้าของฉัน' เรียบร้อย";
        _coordinator.PublishToast($"บันทึก '{copy.Name}' ลงใน เป้าของฉัน แล้ว", ToastSeverity.Success);
    }

    [RelayCommand]
    private void EditProfile(CrosshairProfile? profile)
    {
        if (profile is null) return;

        var target = profile.IsBuiltInGalleryItem
            ? new CrosshairProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = $"{profile.Name} (Custom)",
                Category = profile.Category,
                Source = string.IsNullOrWhiteSpace(profile.OriginalValorantCode)
                    ? CrosshairSource.Custom
                    : CrosshairSource.ValorantImport,
                OriginalValorantCode = profile.OriginalValorantCode,
                Settings = profile.Settings.Clone()
            }
            : profile;

        _coordinator.RequestEditInDesigner(target);
    }

    [RelayCommand]
    private void CreateNewCrosshair()
    {
        _coordinator.RequestEditInDesigner(new CrosshairProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = DesignerViewModel.NextDefaultCrosshairName(_coordinator.Crosshairs),
            Category = "Custom",
            Source = CrosshairSource.Custom,
            Settings = new CrosshairModel()
        });
    }

    [RelayCommand]
    private void GoToImportCode() => NavigateRequested?.Invoke(this, AppPage.ImportCode);

    [RelayCommand]
    private async Task ToggleFavoriteAsync(CrosshairProfile? profile)
    {
        if (profile is null) return;
        profile.IsFavorite = !profile.IsFavorite;
        await _repo.SaveAsync(profile);
        await _coordinator.ReloadCrosshairsAsync();
        Refresh();
    }

    [RelayCommand]
    private async Task DuplicateProfileAsync(CrosshairProfile? profile)
    {
        if (profile is null) return;
        var copy = profile.Clone(newId: true);
        copy.Name = $"{profile.Name} (Copy)";
        copy.Source = string.IsNullOrWhiteSpace(profile.OriginalValorantCode)
            ? CrosshairSource.Custom
            : CrosshairSource.ValorantImport;
        copy.IsFavorite = false;
        await _repo.SaveAsync(copy);
        await _coordinator.ReloadCrosshairsAsync();
        StatusMessage = $"คัดลอกเป็น '{copy.Name}' เรียบร้อย";
        _coordinator.PublishToast($"คัดลอกเป็น '{copy.Name}' เรียบร้อย", ToastSeverity.Success);
    }

    [RelayCommand]
    private void BeginRename(CrosshairProfile? profile)
    {
        if (profile is null || profile.IsBuiltInGalleryItem) return;
        IsConfirmingDelete = false;
        SelectedProfileForRename = profile;
        RenameText = profile.Name;
        IsRenaming = true;
    }

    [RelayCommand]
    private async Task ConfirmRenameAsync()
    {
        if (SelectedProfileForRename is null || string.IsNullOrWhiteSpace(RenameText)) return;
        SelectedProfileForRename.Name = RenameText.Trim();
        await _repo.SaveAsync(SelectedProfileForRename);
        await _coordinator.ReloadCrosshairsAsync();
        IsRenaming = false;
        SelectedProfileForRename = null;
        StatusMessage = "เปลี่ยนชื่อเป้าเรียบร้อย";
        _coordinator.PublishToast("บันทึกชื่อใหม่เรียบร้อย", ToastSeverity.Success);
    }

    [RelayCommand]
    private void CancelRename()
    {
        IsRenaming = false;
        SelectedProfileForRename = null;
    }

    [RelayCommand]
    private void RequestDelete(CrosshairProfile? profile)
    {
        if (profile is null || profile.IsBuiltInGalleryItem) return;
        IsRenaming = false;
        PendingDeleteProfile = profile;
        IsConfirmingDelete = true;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (PendingDeleteProfile is null) return;
        var name = PendingDeleteProfile.Name;
        await _coordinator.DeleteCrosshairAsync(PendingDeleteProfile.Id);
        PendingDeleteProfile = null;
        IsConfirmingDelete = false;
        StatusMessage = $"ลบ '{name}' ออกจากคลังแล้ว";
        _coordinator.PublishToast($"ลบ '{name}' แล้ว", ToastSeverity.Info);
    }

    [RelayCommand]
    private void CancelDelete()
    {
        PendingDeleteProfile = null;
        IsConfirmingDelete = false;
    }

    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "CrossForge Library JSON (*.json)|*.json",
            FileName = $"CrossForge-Crosshairs-{DateTime.Now:yyyyMMdd}.json"
        };
        if (dlg.ShowDialog() != true) return;

        var json = await _repo.ExportJsonAsync();
        await File.WriteAllTextAsync(dlg.FileName, json);
        StatusMessage = $"Export สำเร็จ: {Path.GetFileName(dlg.FileName)}";
        _coordinator.PublishToast("ส่งออกข้อมูล JSON เสร็จสิ้น", ToastSeverity.Success);
    }

    [RelayCommand]
    private async Task ImportJsonAsync()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "CrossForge Library JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var json = await File.ReadAllTextAsync(dlg.FileName);
            var imported = await _repo.ImportJsonAsync(json);
            await _coordinator.ReloadCrosshairsAsync();
            ActiveTab = LibraryTab.MyCrosshairs;
            StatusMessage = $"นำเข้า {imported.Count} เป้าสำเร็จ";
            _coordinator.PublishToast($"นำเข้า {imported.Count} โปรไฟล์สำเร็จ", ToastSeverity.Success);
        }
        catch (Exception ex)
        {
            StatusMessage = $"นำเข้าไฟล์ไม่สำเร็จ: {ex.Message}";
            _coordinator.PublishToast("นำเข้าไฟล์ JSON ไม่สำเร็จ", ToastSeverity.Error);
        }
    }
}
