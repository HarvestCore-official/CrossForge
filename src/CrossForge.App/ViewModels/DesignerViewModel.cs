using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Services;
using CrossForge.CodeParser;
using CrossForge.CodeParser.Models;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using Microsoft.Win32;

namespace CrossForge.App.ViewModels;

public enum DesignerTab
{
    Primary = 0,
    Advanced = 1
}

public sealed record ValorantColorChoice(int ColorId, string Label, string Hex)
{
    public override string ToString() => Label;
}

public sealed partial class DesignerViewModel : ObservableObject
{
    private sealed record DesignerSnapshot(
        string? EditingProfileId,
        CrosshairSource EditingSource,
        string? OriginalValorantCode,
        ValorantImportMetadata? ValorantMetadata,
        string ProfileName,
        string ProfileCategory,
        CrosshairModel Model,
        string ModelSignature);

    private readonly CrossForgeCoordinator _coordinator;
    private readonly IVcrdbProvider? _vcrdb;
    private readonly ValorantToCrossForgeConverter _converter = new();
    private readonly ValorantCodeParser _parser = new();
    private readonly List<DesignerSnapshot> _undoStack = [];
    private Task _activeValidationTask = Task.CompletedTask;
    private DesignerSnapshot? _savedBaselineSnapshot;
    private DesignerSnapshot? _initialLoadedSnapshot;
    private DesignerSnapshot? _lastRecordedSnapshot;
    private DesignerSnapshot? _preImportSnapshot;
    private string? _lastSyncedActiveProfileId;
    private string? _lastSyncedActiveSignature;
    private string? _editingProfileId;
    private CrosshairSource _editingSource = CrosshairSource.Custom;
    private string? _originalValorantCode;
    private ValorantImportMetadata? _editingValorantMetadata;
    private ValorantCrosshairCode? _parsedImportCode;
    private bool _loading;
    private bool _syncingSelection;
    private bool _syncingColor;
    private bool _isRestoringSnapshot;
    private string? _lastEditProperty;
    private DateTime _lastEditUtc;

    public ILocalizationService Loc => _coordinator.Loc;
    public ObservableCollection<CrosshairProfile> SavedUserProfiles { get; } = [];
    public ObservableCollection<ValorantSectionKind> ImportAvailableSections { get; } = [ValorantSectionKind.Primary];

    [ObservableProperty] private CrosshairProfile? _selectedSavedProfile;
    [ObservableProperty] private bool _hasSavedUserProfiles;
    [ObservableProperty] private bool _isConfirmingDelete;

    [ObservableProperty] private DesignerTab _activeDesignerTab = DesignerTab.Primary;
    [ObservableProperty] private bool _isMultiBgPreview = true;
    [ObservableProperty] private bool _isActualSizePreview = true;
    [ObservableProperty] private bool _isPasteCodeBarOpen;
    [ObservableProperty] private string _quickPasteCode = string.Empty;

    // Integrated Import Code Panel State
    [ObservableProperty] private bool _isImportPanelOpen;
    [ObservableProperty] private bool _isImportAdvancedOpen;
    [ObservableProperty] private string _importRawInput = string.Empty;
    [ObservableProperty] private string _importProfileName = string.Empty;
    [ObservableProperty] private ValorantSectionKind _importSelectedSection = ValorantSectionKind.Primary;
    [ObservableProperty] private bool _importIsValid;
    [ObservableProperty] private string? _importErrorMessage;
    [ObservableProperty] private string? _importInfoMessage;
    [ObservableProperty] private string? _importPendingBrowserUrl;

    [ObservableProperty] private string _profileName = "New Crosshair";
    [ObservableProperty] private string _profileCategory = "Custom";
    [ObservableProperty] private CrosshairModel _previewModel = new();
    [ObservableProperty] private CrosshairModel _baselineModel = new();
    [ObservableProperty] private PreviewBackgroundPreset _backgroundPreset = PreviewBackgroundPreset.StoneWall;
    [ObservableProperty] private double _zoom = 1.0;
    [ObservableProperty] private bool _showPixelGrid;
    [ObservableProperty] private bool _showComparison;
    [ObservableProperty] private double _simulatedDynamicSpread;
    [ObservableProperty] private string? _exportedValorantCode;
    [ObservableProperty] private string? _statusMessage;

    // General & Color
    [ObservableProperty] private CrosshairShapeMode _shapeMode = CrosshairShapeMode.LinesAndDot;
    [ObservableProperty] private ValorantColorChoice? _selectedValorantColor;
    [ObservableProperty] private string _colorHex = "#00FF00";
    [ObservableProperty] private double _masterOpacity = 1.0;
    [ObservableProperty] private double _scale = 1.0;
    [ObservableProperty] private double _rotationDegrees;

    // Center Dot
    [ObservableProperty] private bool _dotEnabled;
    [ObservableProperty] private bool _dotCircular;
    [ObservableProperty] private double _dotThickness = 2.0;
    [ObservableProperty] private double _dotOpacity = 1.0;

    // Outline
    [ObservableProperty] private bool _outlineEnabled = true;
    [ObservableProperty] private double _outlineThickness = 1.0;
    [ObservableProperty] private double _outlineOpacity = 0.5;
    [ObservableProperty] private string _outlineColorHex = "#000000";

    // Inner Lines
    [ObservableProperty] private bool _innerEnabled = true;
    [ObservableProperty] private bool _innerIndependent;
    [ObservableProperty] private double _innerLengthH = 6.0;
    [ObservableProperty] private double _innerLengthV = 6.0;
    [ObservableProperty] private double _innerThickness = 2.0;
    [ObservableProperty] private double _innerOffset = 3.0;
    [ObservableProperty] private double _innerOpacity = 0.8;

    // Outer Lines
    [ObservableProperty] private bool _outerEnabled;
    [ObservableProperty] private bool _outerIndependent;
    [ObservableProperty] private double _outerLengthH = 2.0;
    [ObservableProperty] private double _outerLengthV = 2.0;
    [ObservableProperty] private double _outerThickness = 2.0;
    [ObservableProperty] private double _outerOffset = 10.0;
    [ObservableProperty] private double _outerOpacity = 0.35;

    // Geometric Shape
    [ObservableProperty] private double _shapeRadius = 8.0;
    [ObservableProperty] private double _shapeThickness = 2.0;
    [ObservableProperty] private double _shapeGap = 2.0;
    [ObservableProperty] private double _shapeCornerRadius;
    [ObservableProperty] private bool _shapeFilled;

    // Manual Dynamic Effects
    [ObservableProperty] private bool _manualDynamicEnabled;
    [ObservableProperty] private bool _expandOnLeftClick = true;
    [ObservableProperty] private double _dynamicExpansionPixels = 4.0;
    [ObservableProperty] private double _dynamicRecoverySpeed = 18.0;

    // Custom Image
    [ObservableProperty] private string _customImagePath = string.Empty;
    [ObservableProperty] private double _customImageBaseSize = 32.0;
    [ObservableProperty] private bool _customImageUseTint;
    [ObservableProperty] private string _customImageTintHex = "#FFFFFF";

    public string? EditingProfileId => _editingProfileId;
    public bool IsPrimaryTab => ActiveDesignerTab == DesignerTab.Primary;
    public bool IsAdvancedTab => ActiveDesignerTab == DesignerTab.Advanced;
    public double MultiBgZoom => IsActualSizePreview ? 1.0 : 2.0;
    public string MultiBgZoomLabel => Loc.Get(IsActualSizePreview ? "Des_Zoom1xLabel" : "Des_Zoom2xLabel");
    public bool CanDeleteSelectedProfile => SelectedSavedProfile is not null && !SelectedSavedProfile.IsBuiltInGalleryItem;
    public bool HasExportedValorantCode => !string.IsNullOrWhiteSpace(ExportedValorantCode);
    public bool HasUnsavedChanges => _savedBaselineSnapshot is not null && !SnapshotsEqual(CaptureSnapshot(), _savedBaselineSnapshot);
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanResetToSaved => SimulatedDynamicSpread > 0.01 || HasUnsavedChanges || (_initialLoadedSnapshot is not null && !SnapshotsEqual(CaptureSnapshot(), _initialLoadedSnapshot));
    public bool ImportHasProfileName => !string.IsNullOrWhiteSpace(ImportProfileName);
    public bool IsImportInputEmpty => string.IsNullOrWhiteSpace(ImportRawInput);
    public string NextImportDefaultName => NextDefaultCrosshairName(_coordinator.Crosshairs);
    public string EffectiveImportProfileName => string.IsNullOrWhiteSpace(ImportProfileName) ? NextImportDefaultName : ImportProfileName.Trim();
    public string ImportNamePlaceholder => $"{NextImportDefaultName}{Loc.Get("Des_ImportNameOptionalSuffix")}";
    public string ImportReadyMessage => $"{Loc.Get("Des_ImportReadyPrefix")}{EffectiveImportProfileName}{Loc.Get("Des_ImportReadySuffix")}";
    public bool ImportCanSave => ImportIsValid;
    public bool ImportShowNameHint => false;

    public static string NextDefaultCrosshairName(IEnumerable<CrosshairProfile> existingProfiles)
    {
        var used = new HashSet<string>(
            existingProfiles.Where(p => !p.IsBuiltInGalleryItem).Select(p => p.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i < 10000; i++)
        {
            var candidate = $"Crosshair {i}";
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }
        return $"Crosshair {used.Count + 1}";
    }

    public IReadOnlyList<ValorantColorChoice> ValorantColorChoices { get; } =
    [
        new(0, "White", "#FFFFFF"),
        new(1, "Green", "#00FF00"),
        new(2, "Yellow Green", "#7FFF00"),
        new(3, "Green Yellow", "#DFFF00"),
        new(4, "Yellow", "#FFFF00"),
        new(5, "Cyan", "#00FFFF"),
        new(6, "Pink", "#FF00FF"),
        new(7, "Red", "#FF0000"),
        new(8, "Custom", "#00FFAA")
    ];

    public IReadOnlyList<CrosshairPresets.PresetDefinition> Presets { get; } = CrosshairPresets.GetDesignerPresets();
    public CrosshairShapeMode[] ShapeModes { get; } = Enum.GetValues<CrosshairShapeMode>();
    public PreviewBackgroundPreset[] BackgroundOptions { get; } = Enum.GetValues<PreviewBackgroundPreset>();
    public string[] ColorPalette { get; } = ["#FFFFFF", "#00FF00", "#7FFF00", "#DFFF00", "#FFFF00", "#00FFFF", "#FF00FF", "#FF0000"];

    public bool IsLinesMode => ShapeMode == CrosshairShapeMode.LinesAndDot;
    public bool IsShapeMode => ShapeMode is CrosshairShapeMode.Circle or CrosshairShapeMode.Square or CrosshairShapeMode.Diamond or CrosshairShapeMode.HollowCross;
    public bool IsImageMode => ShapeMode == CrosshairShapeMode.CustomImage;

    public DesignerViewModel(CrossForgeCoordinator coordinator, IVcrdbProvider? vcrdb = null)
    {
        _coordinator = coordinator;
        _vcrdb = vcrdb;
        _coordinator.ProfilesChanged += (_, _) => RefreshSavedUserProfiles();
        _coordinator.Loc.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(MultiBgZoomLabel));
            OnPropertyChanged(nameof(ImportNamePlaceholder));
            OnPropertyChanged(nameof(ImportReadyMessage));
        };
        RefreshSavedUserProfiles();
        RebuildModel();
        var initial = CaptureSnapshot();
        _savedBaselineSnapshot = initial;
        _initialLoadedSnapshot = initial;
        _lastRecordedSnapshot = initial;
        BaselineModel = PreviewModel.Clone();
        NotifyUndoResetState();
    }

    public void RefreshSavedUserProfiles()
    {
        var userOnly = _coordinator.Crosshairs.Where(p => !p.IsBuiltInGalleryItem).ToList();
        _syncingSelection = true;
        try
        {
            SavedUserProfiles.Clear();
            foreach (var p in userOnly) SavedUserProfiles.Add(p);
            HasSavedUserProfiles = SavedUserProfiles.Count > 0;
            SelectedSavedProfile = !string.IsNullOrWhiteSpace(_editingProfileId)
                ? SavedUserProfiles.FirstOrDefault(p => string.Equals(p.Id, _editingProfileId, StringComparison.OrdinalIgnoreCase))
                : null;
        }
        finally
        {
            _syncingSelection = false;
        }
        OnPropertyChanged(nameof(CanDeleteSelectedProfile));
        OnPropertyChanged(nameof(NextImportDefaultName));
        OnPropertyChanged(nameof(EffectiveImportProfileName));
        OnPropertyChanged(nameof(ImportNamePlaceholder));
        OnPropertyChanged(nameof(ImportReadyMessage));
    }

    public void InitializeFromActive()
    {
        RefreshSavedUserProfiles();
        if (_coordinator.ActiveProfile is not null)
        {
            LoadProfile(_coordinator.ActiveProfile);
        }
        else if (SavedUserProfiles.Count > 0)
        {
            LoadProfile(SavedUserProfiles[0]);
        }
        else
        {
            _isRestoringSnapshot = true;
            try
            {
                SimulatedDynamicSpread = 0;
                ApplyModelToFields(CrosshairPresets.GetDesignerPresets()[1].Model);
            }
            finally
            {
                _isRestoringSnapshot = false;
            }
            _undoStack.Clear();
            _preImportSnapshot = null;
            _lastEditProperty = null;
            var snap = CaptureSnapshot();
            _savedBaselineSnapshot = snap;
            _initialLoadedSnapshot = snap;
            _lastRecordedSnapshot = snap;
            BaselineModel = PreviewModel.Clone();
            NotifyUndoResetState();
        }
    }

    public void SyncWithActiveIfClean()
    {
        RefreshSavedUserProfiles();
        var active = _coordinator.ActiveProfile;
        if (active is null)
        {
            return;
        }

        var activeSig = SerializeProfileSignature(active);
        bool activeChanged = !string.Equals(active.Id, _lastSyncedActiveProfileId, StringComparison.OrdinalIgnoreCase) ||
                             !string.Equals(activeSig, _lastSyncedActiveSignature, StringComparison.Ordinal);
        if (!activeChanged)
        {
            return;
        }

        if (HasUnsavedChanges || IsImportPanelOpen || IsConfirmingDelete)
        {
            return;
        }

        bool isUnsavedExternalDraft = !string.IsNullOrWhiteSpace(_editingProfileId) &&
            !_coordinator.Crosshairs.Any(p => string.Equals(p.Id, _editingProfileId, StringComparison.OrdinalIgnoreCase));
        if (isUnsavedExternalDraft)
        {
            return;
        }

        LoadProfile(active);
    }

    public void LoadProfile(CrosshairProfile profile)
    {
        _isRestoringSnapshot = true;
        try
        {
            _editingProfileId = profile.Id;
            _editingSource = profile.Source;
            _originalValorantCode = profile.OriginalValorantCode;
            _editingValorantMetadata = profile.Settings.ValorantMetadata?.Clone();
            IsConfirmingDelete = false;
            SimulatedDynamicSpread = 0;
            ProfileName = profile.Name;
            ProfileCategory = profile.Category;
            ApplyModelToFields(profile.Settings);

            _syncingSelection = true;
            try
            {
                SelectedSavedProfile = SavedUserProfiles.FirstOrDefault(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _syncingSelection = false;
            }
        }
        finally
        {
            _isRestoringSnapshot = false;
        }

        _undoStack.Clear();
        _preImportSnapshot = null;
        _lastEditProperty = null;
        var loadedSnap = CaptureSnapshot();
        _savedBaselineSnapshot = loadedSnap;
        _initialLoadedSnapshot = loadedSnap;
        _lastRecordedSnapshot = loadedSnap;
        BaselineModel = PreviewModel.Clone();

        var active = _coordinator.ActiveProfile;
        _lastSyncedActiveProfileId = active?.Id;
        _lastSyncedActiveSignature = active is null ? null : SerializeProfileSignature(active);

        OnPropertyChanged(nameof(CanDeleteSelectedProfile));
        NotifyUndoResetState();

        StatusMessage = profile.IsBuiltInGalleryItem
            ? $"{profile.Name} (Preset)"
            : profile.Name;
    }

    [RelayCommand]
    public void CreateNewCrosshair()
    {
        PushUndoSnapshot(_lastRecordedSnapshot ?? CaptureSnapshot());

        _isRestoringSnapshot = true;
        try
        {
            _editingProfileId = null;
            _editingSource = CrosshairSource.Custom;
            _originalValorantCode = null;
            _editingValorantMetadata = null;
            IsConfirmingDelete = false;
            SimulatedDynamicSpread = 0;
            _syncingSelection = true;
            try
            {
                SelectedSavedProfile = null;
            }
            finally
            {
                _syncingSelection = false;
            }
            ProfileName = NextDefaultCrosshairName(_coordinator.Crosshairs);
            ProfileCategory = "Custom";
            ApplyModelToFields(new CrosshairModel());
        }
        finally
        {
            _isRestoringSnapshot = false;
        }

        _preImportSnapshot = null;
        _lastEditProperty = null;
        var newSnap = CaptureSnapshot();
        _savedBaselineSnapshot = newSnap;
        _initialLoadedSnapshot = newSnap;
        _lastRecordedSnapshot = newSnap;
        BaselineModel = PreviewModel.Clone();
        OnPropertyChanged(nameof(CanDeleteSelectedProfile));
        NotifyUndoResetState();
        StatusMessage = Loc.Get("Des_NewBtn");
    }

    public void OpenImportCodePanel()
    {
        IsConfirmingDelete = false;
        IsImportPanelOpen = true;
    }

    [RelayCommand]
    private void ToggleImportPanel()
    {
        IsConfirmingDelete = false;
        if (IsImportPanelOpen)
        {
            IsImportPanelOpen = false;
            IsImportAdvancedOpen = false;
            if (_preImportSnapshot is not null)
            {
                var restoreTarget = _preImportSnapshot;
                _preImportSnapshot = null;
                ApplySnapshot(restoreTarget, resetSpread: false);
            }
        }
        else
        {
            IsImportPanelOpen = true;
        }
    }

    [RelayCommand]
    private void ToggleImportAdvanced() => IsImportAdvancedOpen = !IsImportAdvancedOpen;

    private DesignerSnapshot CaptureSnapshot()
    {
        var model = PreviewModel.Clone();
        return new DesignerSnapshot(
            _editingProfileId,
            _editingSource,
            _originalValorantCode,
            _editingValorantMetadata?.Clone(),
            ProfileName,
            ProfileCategory,
            model,
            JsonSerializer.Serialize(model));
    }

    private static string SerializeProfileSignature(CrosshairProfile p) =>
        $"{p.Name}|{p.Category}|{JsonSerializer.Serialize(p.Settings)}";

    private static bool SnapshotsEqual(DesignerSnapshot? a, DesignerSnapshot? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return string.Equals(a.EditingProfileId, b.EditingProfileId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(a.ProfileName, b.ProfileName, StringComparison.Ordinal) &&
               string.Equals(a.ProfileCategory, b.ProfileCategory, StringComparison.Ordinal) &&
               string.Equals(a.ModelSignature, b.ModelSignature, StringComparison.Ordinal);
    }

    private void PushUndoSnapshot(DesignerSnapshot? snap)
    {
        if (snap is null) return;
        if (_undoStack.Count > 0 && SnapshotsEqual(_undoStack[^1], snap)) return;
        _undoStack.Add(snap);
        if (_undoStack.Count > 50)
        {
            _undoStack.RemoveAt(0);
        }
    }

    private void ApplySnapshot(DesignerSnapshot snap, bool resetSpread = true)
    {
        _isRestoringSnapshot = true;
        try
        {
            _editingProfileId = snap.EditingProfileId;
            _editingSource = snap.EditingSource;
            _originalValorantCode = snap.OriginalValorantCode;
            _editingValorantMetadata = snap.ValorantMetadata?.Clone();
            IsConfirmingDelete = false;
            ProfileName = snap.ProfileName;
            ProfileCategory = snap.ProfileCategory;
            if (resetSpread)
            {
                SimulatedDynamicSpread = 0;
            }

            ApplyModelToFields(snap.Model);

            _syncingSelection = true;
            try
            {
                SelectedSavedProfile = !string.IsNullOrWhiteSpace(_editingProfileId)
                    ? SavedUserProfiles.FirstOrDefault(p => string.Equals(p.Id, _editingProfileId, StringComparison.OrdinalIgnoreCase))
                    : null;
            }
            finally
            {
                _syncingSelection = false;
            }
        }
        finally
        {
            _isRestoringSnapshot = false;
        }

        OnPropertyChanged(nameof(CanDeleteSelectedProfile));
        _lastEditProperty = null;
        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
    }

    private void NotifyUndoResetState()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanResetToSaved));
        OnPropertyChanged(nameof(HasExportedValorantCode));
        UndoCommand.NotifyCanExecuteChanged();
        ResetToBaselineCommand.NotifyCanExecuteChanged();
        CopyValorantCodeCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void OpenWebCrosshairFinder()
    {
        if (_vcrdb is not null)
        {
            _vcrdb.OpenHomeInBrowser();
            return;
        }

        Process.Start(new ProcessStartInfo("https://www.vcrdb.net/") { UseShellExecute = true });
    }

    [RelayCommand]
    private void RequestDeleteSelectedProfile()
    {
        if (!CanDeleteSelectedProfile) return;
        IsImportPanelOpen = false;
        IsConfirmingDelete = true;
    }

    [RelayCommand]
    private void CancelDeleteSelectedProfile()
    {
        IsConfirmingDelete = false;
    }

    [RelayCommand]
    private async Task ConfirmDeleteSelectedProfileAsync()
    {
        if (SelectedSavedProfile is null || SelectedSavedProfile.IsBuiltInGalleryItem)
        {
            IsConfirmingDelete = false;
            return;
        }

        var deletedId = SelectedSavedProfile.Id;
        var deletedName = SelectedSavedProfile.Name;
        IsConfirmingDelete = false;
        await _coordinator.DeleteCrosshairAsync(deletedId);
        RefreshSavedUserProfiles();

        if (SavedUserProfiles.Count > 0)
        {
            LoadProfile(SavedUserProfiles[0]);
        }
        else
        {
            CreateNewCrosshair();
        }

        StatusMessage = $"{Loc.Get("Common_Delete")}: {deletedName}";
        _coordinator.PublishToast($"{Loc.Get("Common_Delete")}: {deletedName}", ToastSeverity.Info);
    }

    async partial void OnImportRawInputChanged(string value)
    {
        OnPropertyChanged(nameof(IsImportInputEmpty));
        await ValidateImportInputAsync();
    }

    partial void OnImportProfileNameChanged(string value) => NotifyImportSaveState();

    partial void OnImportIsValidChanged(bool value) => NotifyImportSaveState();

    private void NotifyImportSaveState()
    {
        OnPropertyChanged(nameof(ImportHasProfileName));
        OnPropertyChanged(nameof(EffectiveImportProfileName));
        OnPropertyChanged(nameof(ImportReadyMessage));
        OnPropertyChanged(nameof(ImportCanSave));
        OnPropertyChanged(nameof(ImportShowNameHint));
        SaveAndApplyImportedCommand.NotifyCanExecuteChanged();
        LoadImportedIntoDesignerCommand.NotifyCanExecuteChanged();
    }

    public bool TryOpenImportWithClipboardText(string? rawText)
    {
        var trimmed = rawText?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return false;

        var extracted = ValorantCodeExtractor.Extract(trimmed);
        bool looksLikeImport = extracted.ShareCode is not null ||
                               trimmed.Contains("vcrdb.net", StringComparison.OrdinalIgnoreCase);
        if (!looksLikeImport) return false;

        IsConfirmingDelete = false;
        IsImportPanelOpen = true;
        ImportRawInput = trimmed;
        return true;
    }

    [RelayCommand]
    private async Task SubmitImportAsync()
    {
        if (!_activeValidationTask.IsCompleted)
        {
            await _activeValidationTask;
        }
        else if (!ImportIsValid && !string.IsNullOrWhiteSpace(ImportRawInput))
        {
            await ValidateImportInputAsync();
        }

        if (ImportCanSave)
        {
            await SaveAndApplyImportedAsync();
        }
        else if (!string.IsNullOrWhiteSpace(ImportPendingBrowserUrl))
        {
            OpenImportPendingUrl();
        }
    }

    private Task ValidateImportInputAsync()
    {
        var task = ValidateImportInputCoreAsync();
        _activeValidationTask = task;
        return task;
    }

    private async Task ValidateImportInputCoreAsync()
    {
        ImportErrorMessage = null;
        ImportInfoMessage = null;
        ImportPendingBrowserUrl = null;
        ImportIsValid = false;
        _parsedImportCode = null;

        var rawSnapshot = ImportRawInput;
        if (string.IsNullOrWhiteSpace(rawSnapshot))
        {
            if (_preImportSnapshot is not null)
            {
                var restoreTarget = _preImportSnapshot;
                _preImportSnapshot = null;
                ApplySnapshot(restoreTarget, resetSpread: false);
            }
            return;
        }

        try
        {
            string? codeToParse = null;
            if (_vcrdb is not null)
            {
                var lookup = await _vcrdb.ResolveInputAsync(rawSnapshot);
                if (!string.Equals(rawSnapshot, ImportRawInput, StringComparison.Ordinal))
                {
                    return;
                }
                if (lookup.Status is VcrdbLookupStatus.ManualCopyRequired or VcrdbLookupStatus.NetworkError)
                {
                    ImportPendingBrowserUrl = lookup.UrlToOpen;
                    if (!string.IsNullOrWhiteSpace(lookup.SuggestedName) && string.IsNullOrWhiteSpace(ImportProfileName))
                    {
                        ImportProfileName = lookup.SuggestedName;
                    }
                    ImportInfoMessage = lookup.Message;
                    return;
                }

                if (!string.IsNullOrWhiteSpace(lookup.SuggestedName) && string.IsNullOrWhiteSpace(ImportProfileName))
                {
                    ImportProfileName = lookup.SuggestedName;
                }
                codeToParse = lookup.ExtractedCode ?? rawSnapshot.Trim();
            }
            else
            {
                var extracted = ValorantCodeExtractor.Extract(rawSnapshot.Trim());
                codeToParse = extracted.ShareCode ?? rawSnapshot.Trim();
            }

            var parseResult = _parser.Parse(codeToParse);
            if (!parseResult.IsSuccess || parseResult.Code is null)
            {
                ImportErrorMessage = parseResult.CombinedErrorMessage;
                return;
            }

            _parsedImportCode = parseResult.Code;
            var sections = _parsedImportCode.GetAvailableSections();
            ImportAvailableSections.Clear();
            foreach (var s in sections) ImportAvailableSections.Add(s);
            if (!ImportAvailableSections.Contains(ImportSelectedSection))
            {
                ImportSelectedSection = ValorantSectionKind.Primary;
            }

            ImportIsValid = true;
            var converted = _converter.Convert(_parsedImportCode, ImportSelectedSection);
            _preImportSnapshot ??= _lastRecordedSnapshot ?? CaptureSnapshot();
            _isRestoringSnapshot = true;
            try
            {
                ApplyModelToFields(converted.Model);
            }
            finally
            {
                _isRestoringSnapshot = false;
            }
            _lastRecordedSnapshot = CaptureSnapshot();
            NotifyUndoResetState();
        }
        catch (Exception ex)
        {
            ImportErrorMessage = ex.Message;
        }
    }

    partial void OnImportSelectedSectionChanged(ValorantSectionKind value)
    {
        if (_parsedImportCode is null) return;
        var converted = _converter.Convert(_parsedImportCode, value);
        _isRestoringSnapshot = true;
        try
        {
            ApplyModelToFields(converted.Model);
        }
        finally
        {
            _isRestoringSnapshot = false;
        }
        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
    }

    [RelayCommand]
    private void PasteImportFromClipboard()
    {
        if (Clipboard.ContainsText())
        {
            ImportRawInput = Clipboard.GetText().Trim();
        }
    }

    [RelayCommand]
    private async Task ImportCodeFromFileAsync()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Supported Files (*.txt;*.val;*.json)|*.txt;*.val;*.json|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        var text = await File.ReadAllTextAsync(dlg.FileName);
        var defaultName = Path.GetFileNameWithoutExtension(dlg.FileName);
        if (!string.IsNullOrWhiteSpace(defaultName) && string.IsNullOrWhiteSpace(ImportProfileName))
        {
            ImportProfileName = defaultName;
        }
        ImportRawInput = text.Trim();
    }

    [RelayCommand]
    private void OpenImportPendingUrl()
    {
        if (!string.IsNullOrWhiteSpace(ImportPendingBrowserUrl) && _vcrdb is not null)
        {
            _vcrdb.OpenUrlInBrowser(ImportPendingBrowserUrl);
        }
    }

    [RelayCommand(CanExecute = nameof(ImportIsValid))]
    private void LoadImportedIntoDesigner()
    {
        if (_parsedImportCode is null) return;
        PushUndoSnapshot(_preImportSnapshot ?? _lastRecordedSnapshot ?? CaptureSnapshot());
        _preImportSnapshot = null;

        var converted = _converter.Convert(_parsedImportCode, ImportSelectedSection);
        _isRestoringSnapshot = true;
        try
        {
            _editingProfileId = null;
            _editingSource = CrosshairSource.ValorantImport;
            _originalValorantCode = _parsedImportCode.RawCode;
            _editingValorantMetadata = converted.Model.ValorantMetadata?.Clone();

            _syncingSelection = true;
            try { SelectedSavedProfile = null; } finally { _syncingSelection = false; }

            ProfileName = EffectiveImportProfileName;
            ProfileCategory = ImportSelectedSection == ValorantSectionKind.Primary ? "VALORANT Import" : $"VALORANT {ImportSelectedSection}";
            SimulatedDynamicSpread = 0;
            ApplyModelToFields(converted.Model);
        }
        finally
        {
            _isRestoringSnapshot = false;
        }

        OnPropertyChanged(nameof(CanDeleteSelectedProfile));
        IsImportPanelOpen = false;
        IsImportAdvancedOpen = false;
        _lastEditProperty = null;
        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
        StatusMessage = ProfileName;
    }

    [RelayCommand(CanExecute = nameof(ImportCanSave))]
    private async Task SaveAndApplyImportedAsync()
    {
        if (!ImportCanSave || _parsedImportCode is null) return;

        var converted = _converter.Convert(_parsedImportCode, ImportSelectedSection);
        var profile = new CrosshairProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = EffectiveImportProfileName,
            Category = ImportSelectedSection == ValorantSectionKind.Primary ? "VALORANT Import" : $"VALORANT {ImportSelectedSection}",
            Source = CrosshairSource.ValorantImport,
            OriginalValorantCode = _parsedImportCode.RawCode,
            Settings = converted.Model.Clone()
        };

        _preImportSnapshot = null;
        await _coordinator.SaveAndApplyCrosshairAsync(profile, setAsActive: true);
        IsImportPanelOpen = false;
        IsImportAdvancedOpen = false;
        ImportRawInput = string.Empty;
        ImportProfileName = string.Empty;
        RefreshSavedUserProfiles();
        LoadProfile(profile);
        _coordinator.PublishToast(Loc.Get("Toast_CodeImported"), ToastSeverity.Success);
    }

    partial void OnSelectedSavedProfileChanged(CrosshairProfile? value)
    {
        OnPropertyChanged(nameof(CanDeleteSelectedProfile));
        if (_syncingSelection || _loading || value is null) return;
        LoadProfile(value);
    }

    partial void OnActiveDesignerTabChanged(DesignerTab value)
    {
        OnPropertyChanged(nameof(IsPrimaryTab));
        OnPropertyChanged(nameof(IsAdvancedTab));
    }

    partial void OnIsActualSizePreviewChanged(bool value)
    {
        OnPropertyChanged(nameof(MultiBgZoom));
        OnPropertyChanged(nameof(MultiBgZoomLabel));
    }

    partial void OnSelectedValorantColorChanged(ValorantColorChoice? value)
    {
        if (_loading || _isRestoringSnapshot || _syncingColor || value is null) return;
        if (value.ColorId < 8)
        {
            PushUndoSnapshot(_lastRecordedSnapshot ?? CaptureSnapshot());
            _syncingColor = true;
            try
            {
                ColorHex = value.Hex;
            }
            finally
            {
                _syncingColor = false;
            }
            RebuildModel();
            _lastEditProperty = nameof(ColorHex);
            _lastEditUtc = DateTime.UtcNow;
            _lastRecordedSnapshot = CaptureSnapshot();
            NotifyUndoResetState();
        }
    }

    private void SyncColorDropdownFromHex(string hex)
    {
        if (_syncingColor) return;
        _syncingColor = true;
        try
        {
            var normalized = NormalizeHexOrFallback(hex, "#FFFFFF");
            SelectedValorantColor = ValorantColorChoices.FirstOrDefault(c => c.ColorId < 8 && string.Equals(c.Hex, normalized, StringComparison.OrdinalIgnoreCase))
                ?? ValorantColorChoices[^1];
        }
        finally
        {
            _syncingColor = false;
        }
    }

    private void ApplyModelToFields(CrosshairModel m)
    {
        _loading = true;
        try
        {
            ShapeMode = m.ShapeMode;
            ColorHex = m.ColorHex;
            MasterOpacity = m.MasterOpacity;
            Scale = m.Scale;
            RotationDegrees = m.RotationDegrees;

            DotEnabled = m.CenterDot.Enabled;
            DotCircular = m.CenterDot.IsCircular;
            DotThickness = m.CenterDot.Thickness;
            DotOpacity = m.CenterDot.Opacity;

            OutlineEnabled = m.Outline.Enabled;
            OutlineThickness = m.Outline.Thickness;
            OutlineOpacity = m.Outline.Opacity;
            OutlineColorHex = m.Outline.ColorHex;

            InnerEnabled = m.InnerLines.Enabled;
            InnerIndependent = m.InnerLines.IndependentLengths;
            InnerLengthH = m.InnerLines.HorizontalLength;
            InnerLengthV = m.InnerLines.VerticalLength;
            InnerThickness = m.InnerLines.Thickness;
            InnerOffset = m.InnerLines.Offset;
            InnerOpacity = m.InnerLines.Opacity;

            OuterEnabled = m.OuterLines.Enabled;
            OuterIndependent = m.OuterLines.IndependentLengths;
            OuterLengthH = m.OuterLines.HorizontalLength;
            OuterLengthV = m.OuterLines.VerticalLength;
            OuterThickness = m.OuterLines.Thickness;
            OuterOffset = m.OuterLines.Offset;
            OuterOpacity = m.OuterLines.Opacity;

            ShapeRadius = m.ShapeGeometry.Radius;
            ShapeThickness = m.ShapeGeometry.Thickness;
            ShapeGap = m.ShapeGeometry.Gap;
            ShapeCornerRadius = m.ShapeGeometry.CornerRadius;
            ShapeFilled = m.ShapeGeometry.Filled;

            ManualDynamicEnabled = m.DynamicEffects.ManualDynamicEnabled;
            ExpandOnLeftClick = m.DynamicEffects.ExpandOnLeftClick;
            DynamicExpansionPixels = m.DynamicEffects.ExpansionPixels;
            DynamicRecoverySpeed = m.DynamicEffects.RecoverySpeed;

            CustomImagePath = m.CustomImage.ImagePath;
            CustomImageBaseSize = m.CustomImage.BaseSize;
            CustomImageUseTint = m.CustomImage.UseTint;
            CustomImageTintHex = m.CustomImage.TintColorHex;
        }
        finally
        {
            _loading = false;
        }

        SyncColorDropdownFromHex(ColorHex);
        NotifyVisibilityAndRebuild();
    }

    private void NotifyVisibilityAndRebuild()
    {
        OnPropertyChanged(nameof(IsLinesMode));
        OnPropertyChanged(nameof(IsShapeMode));
        OnPropertyChanged(nameof(IsImageMode));
        RebuildModel();
    }

    private void RebuildModel()
    {
        if (_loading) return;

        var m = new CrosshairModel
        {
            ShapeMode = ShapeMode,
            ColorHex = NormalizeHexOrFallback(ColorHex, "#FFFFFF"),
            MasterOpacity = (float)Math.Clamp(MasterOpacity, 0.05, 1.0),
            Scale = (float)Math.Clamp(Scale, 0.25, 4.0),
            RotationDegrees = (float)RotationDegrees,
            CenterDot = new CenterDotSettings
            {
                Enabled = DotEnabled,
                IsCircular = DotCircular,
                Thickness = (float)DotThickness,
                Opacity = (float)DotOpacity
            },
            Outline = new OutlineSettings
            {
                Enabled = OutlineEnabled,
                Thickness = (float)OutlineThickness,
                Opacity = (float)OutlineOpacity,
                ColorHex = NormalizeHexOrFallback(OutlineColorHex, "#000000")
            },
            InnerLines = new LineGroupSettings
            {
                Enabled = InnerEnabled,
                IndependentLengths = InnerIndependent,
                HorizontalLength = (float)InnerLengthH,
                VerticalLength = (float)(InnerIndependent ? InnerLengthV : InnerLengthH),
                Thickness = (float)InnerThickness,
                Offset = (float)InnerOffset,
                Opacity = (float)InnerOpacity
            },
            OuterLines = new LineGroupSettings
            {
                Enabled = OuterEnabled,
                IndependentLengths = OuterIndependent,
                HorizontalLength = (float)OuterLengthH,
                VerticalLength = (float)(OuterIndependent ? OuterLengthV : OuterLengthH),
                Thickness = (float)OuterThickness,
                Offset = (float)OuterOffset,
                Opacity = (float)OuterOpacity
            },
            ShapeGeometry = new ShapeGeometrySettings
            {
                Radius = (float)ShapeRadius,
                Thickness = (float)ShapeThickness,
                Gap = (float)ShapeGap,
                CornerRadius = (float)ShapeCornerRadius,
                Filled = ShapeFilled
            },
            DynamicEffects = new DynamicEffectSettings
            {
                ManualDynamicEnabled = ManualDynamicEnabled,
                ExpandOnLeftClick = ExpandOnLeftClick,
                ExpansionPixels = (float)DynamicExpansionPixels,
                RecoverySpeed = (float)DynamicRecoverySpeed
            },
            CustomImage = new CustomImageSettings
            {
                ImagePath = CustomImagePath,
                BaseSize = (float)CustomImageBaseSize,
                UseTint = CustomImageUseTint,
                TintColorHex = NormalizeHexOrFallback(CustomImageTintHex, "#FFFFFF")
            },
            ValorantMetadata = _editingValorantMetadata?.Clone()
        };

        PreviewModel = m;
        ExportedValorantCode = _converter.TryConvertToValorantCode(m);
        OnPropertyChanged(nameof(HasExportedValorantCode));
        CopyValorantCodeCommand.NotifyCanExecuteChanged();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || _isRestoringSnapshot) return;

        if (e.PropertyName is nameof(ProfileName) or nameof(ProfileCategory))
        {
            if (_lastRecordedSnapshot is not null &&
                (e.PropertyName != _lastEditProperty || (DateTime.UtcNow - _lastEditUtc).TotalMilliseconds > 500))
            {
                PushUndoSnapshot(_lastRecordedSnapshot);
            }
            _lastEditProperty = e.PropertyName;
            _lastEditUtc = DateTime.UtcNow;
            _lastRecordedSnapshot = CaptureSnapshot();
            NotifyUndoResetState();
            return;
        }

        if (e.PropertyName == nameof(SimulatedDynamicSpread))
        {
            NotifyUndoResetState();
            return;
        }

        if (e.PropertyName is nameof(PreviewModel) or nameof(BaselineModel) or nameof(BackgroundPreset) or
            nameof(Zoom) or nameof(ShowPixelGrid) or nameof(ShowComparison) or
            nameof(ExportedValorantCode) or nameof(StatusMessage) or
            nameof(IsLinesMode) or nameof(IsShapeMode) or nameof(IsImageMode) or
            nameof(SelectedSavedProfile) or nameof(HasSavedUserProfiles) or nameof(CanDeleteSelectedProfile) or
            nameof(HasUnsavedChanges) or nameof(CanUndo) or nameof(CanResetToSaved) or nameof(HasExportedValorantCode) or
            nameof(IsConfirmingDelete) or nameof(ActiveDesignerTab) or
            nameof(IsPrimaryTab) or nameof(IsAdvancedTab) or nameof(IsMultiBgPreview) or
            nameof(IsActualSizePreview) or nameof(MultiBgZoom) or nameof(MultiBgZoomLabel) or
            nameof(IsPasteCodeBarOpen) or nameof(QuickPasteCode) or nameof(SelectedValorantColor) or
            nameof(IsImportPanelOpen) or nameof(IsImportAdvancedOpen) or nameof(IsImportInputEmpty) or
            nameof(ImportRawInput) or nameof(ImportProfileName) or
            nameof(ImportSelectedSection) or nameof(ImportIsValid) or nameof(ImportHasProfileName) or
            nameof(NextImportDefaultName) or nameof(EffectiveImportProfileName) or
            nameof(ImportNamePlaceholder) or nameof(ImportReadyMessage) or
            nameof(ImportCanSave) or nameof(ImportShowNameHint) or nameof(ImportErrorMessage) or
            nameof(ImportInfoMessage) or nameof(ImportPendingBrowserUrl))
        {
            return;
        }

        if (_lastRecordedSnapshot is not null &&
            (e.PropertyName != _lastEditProperty || (DateTime.UtcNow - _lastEditUtc).TotalMilliseconds > 500))
        {
            PushUndoSnapshot(_lastRecordedSnapshot);
        }
        _lastEditProperty = e.PropertyName;
        _lastEditUtc = DateTime.UtcNow;

        if (e.PropertyName == nameof(ColorHex))
        {
            SyncColorDropdownFromHex(ColorHex);
        }

        if (e.PropertyName == nameof(InnerLengthH) && !InnerIndependent)
        {
            _isRestoringSnapshot = true;
            try { InnerLengthV = InnerLengthH; } finally { _isRestoringSnapshot = false; }
        }
        else if (e.PropertyName == nameof(OuterLengthH) && !OuterIndependent)
        {
            _isRestoringSnapshot = true;
            try { OuterLengthV = OuterLengthH; } finally { _isRestoringSnapshot = false; }
        }

        if (e.PropertyName == nameof(ShapeMode))
        {
            NotifyVisibilityAndRebuild();
        }
        else
        {
            RebuildModel();
        }

        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
    }

    [RelayCommand]
    private void SelectDesignerTab(DesignerTab tab) => ActiveDesignerTab = tab;

    [RelayCommand]
    private void SetPreviewMode(bool multiBackground) => IsMultiBgPreview = multiBackground;

    [RelayCommand]
    private void ToggleInnerLink() => InnerIndependent = !InnerIndependent;

    [RelayCommand]
    private void ToggleOuterLink() => OuterIndependent = !OuterIndependent;

    [RelayCommand]
    private void TogglePasteCodeBar() => IsPasteCodeBarOpen = !IsPasteCodeBarOpen;

    [RelayCommand]
    private void ApplyQuickPasteCode()
    {
        if (string.IsNullOrWhiteSpace(QuickPasteCode)) return;
        var extracted = ValorantCodeExtractor.Extract(QuickPasteCode.Trim());
        var codeStr = extracted.ShareCode ?? QuickPasteCode.Trim();
        var parse = _parser.Parse(codeStr);
        if (!parse.IsSuccess || parse.Code is null)
        {
            StatusMessage = parse.CombinedErrorMessage;
            _coordinator.PublishToast(parse.CombinedErrorMessage, ToastSeverity.Warning);
            return;
        }

        PushUndoSnapshot(_lastRecordedSnapshot ?? CaptureSnapshot());
        var converted = _converter.Convert(parse.Code, ValorantSectionKind.Primary);
        _isRestoringSnapshot = true;
        try
        {
            _originalValorantCode = parse.Code.RawCode;
            _editingValorantMetadata = converted.Model.ValorantMetadata?.Clone();
            SimulatedDynamicSpread = 0;
            ApplyModelToFields(converted.Model);
        }
        finally
        {
            _isRestoringSnapshot = false;
        }
        IsPasteCodeBarOpen = false;
        QuickPasteCode = string.Empty;
        _lastEditProperty = null;
        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
        StatusMessage = Loc.Get("Toast_CodeImported");
        _coordinator.PublishToast(Loc.Get("Toast_CodeImported"), ToastSeverity.Success);
    }

    [RelayCommand]
    private void RandomizeCrosshair()
    {
        PushUndoSnapshot(_lastRecordedSnapshot ?? CaptureSnapshot());
        var rng = Random.Shared;
        var paletteChoice = ValorantColorChoices[rng.Next(0, 8)];
        _isRestoringSnapshot = true;
        _loading = true;
        try
        {
            SimulatedDynamicSpread = 0;
            ShapeMode = CrosshairShapeMode.LinesAndDot;
            ColorHex = paletteChoice.Hex;
            OutlineEnabled = rng.Next(2) == 1;
            OutlineThickness = rng.Next(1, 3);
            OutlineOpacity = 0.5;
            DotEnabled = rng.Next(3) == 0;
            DotThickness = rng.Next(2, 4);
            DotOpacity = 1.0;
            InnerEnabled = true;
            InnerIndependent = false;
            InnerLengthH = rng.Next(2, 9);
            InnerLengthV = InnerLengthH;
            InnerThickness = rng.Next(1, 4);
            InnerOffset = rng.Next(0, 6);
            InnerOpacity = 1.0;
            OuterEnabled = rng.Next(4) == 0;
            OuterLengthH = rng.Next(2, 5);
            OuterLengthV = OuterLengthH;
            OuterThickness = rng.Next(1, 3);
            OuterOffset = rng.Next(6, 14);
            OuterOpacity = 0.5;
        }
        finally
        {
            _loading = false;
            _isRestoringSnapshot = false;
        }

        SyncColorDropdownFromHex(ColorHex);
        NotifyVisibilityAndRebuild();
        _lastEditProperty = null;
        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
        StatusMessage = Loc.Get("Des_RandomBtn");
    }

    [RelayCommand]
    private void SelectPreset(CrosshairPresets.PresetDefinition? preset)
    {
        if (preset is null) return;
        PushUndoSnapshot(_lastRecordedSnapshot ?? CaptureSnapshot());
        _isRestoringSnapshot = true;
        try
        {
            SimulatedDynamicSpread = 0;
            ApplyModelToFields(preset.Model);
        }
        finally
        {
            _isRestoringSnapshot = false;
        }
        _lastEditProperty = null;
        _lastRecordedSnapshot = CaptureSnapshot();
        NotifyUndoResetState();
        StatusMessage = preset.DisplayName;
    }

    [RelayCommand]
    private void SelectColorSwatch(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            ColorHex = hex;
        }
    }

    [RelayCommand]
    private void BrowseCustomImage()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Image Files (*.png;*.bmp;*.ico;*.webp;*.jpg)|*.png;*.bmp;*.ico;*.webp;*.jpg"
        };
        if (dlg.ShowDialog() == true)
        {
            PushUndoSnapshot(_lastRecordedSnapshot ?? CaptureSnapshot());
            _isRestoringSnapshot = true;
            try
            {
                ShapeMode = CrosshairShapeMode.CustomImage;
                CustomImagePath = dlg.FileName;
                _editingSource = CrosshairSource.ImageImport;
                _editingValorantMetadata = null;
            }
            finally
            {
                _isRestoringSnapshot = false;
            }
            _lastEditProperty = null;
            NotifyVisibilityAndRebuild();
            _lastRecordedSnapshot = CaptureSnapshot();
            NotifyUndoResetState();
        }
    }

    [RelayCommand]
    private void PulseDynamicPreview()
    {
        SimulatedDynamicSpread = SimulatedDynamicSpread > 0.1 ? 0.0 : DynamicExpansionPixels;
    }

    [RelayCommand(CanExecute = nameof(HasExportedValorantCode))]
    private void CopyValorantCode()
    {
        if (!string.IsNullOrWhiteSpace(ExportedValorantCode))
        {
            Clipboard.SetText(ExportedValorantCode);
            StatusMessage = Loc.Get("Common_Copy");
            _coordinator.PublishToast(Loc.Get("Common_Copy"), ToastSeverity.Info);
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_undoStack.Count == 0) return;
        var prev = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _preImportSnapshot = null;
        ApplySnapshot(prev, resetSpread: true);
        StatusMessage = Loc.Get("Des_UndoneStatus");
    }

    [RelayCommand(CanExecute = nameof(CanResetToSaved))]
    private void ResetToBaseline()
    {
        DesignerSnapshot? target = null;
        bool revertedToInitial = false;

        if (_savedBaselineSnapshot is not null && (HasUnsavedChanges || SimulatedDynamicSpread > 0.01))
        {
            target = _savedBaselineSnapshot;
        }
        else if (_initialLoadedSnapshot is not null && !SnapshotsEqual(CaptureSnapshot(), _initialLoadedSnapshot))
        {
            target = _initialLoadedSnapshot;
            revertedToInitial = true;
        }

        if (target is null) return;

        var current = CaptureSnapshot();
        if (!SnapshotsEqual(current, target))
        {
            PushUndoSnapshot(current);
        }

        _preImportSnapshot = null;
        ApplySnapshot(target, resetSpread: true);
        var msg = revertedToInitial ? Loc.Get("Des_RevertedToInitialHint") : Loc.Get("Des_RevertedToSaved");
        StatusMessage = msg;
        _coordinator.PublishToast(msg, ToastSeverity.Info);
    }

    [RelayCommand]
    private async Task SaveChangesAsync()
    {
        bool isBuiltInId = !string.IsNullOrWhiteSpace(_editingProfileId) &&
            (_editingProfileId.StartsWith("starter-", StringComparison.OrdinalIgnoreCase) ||
             _editingProfileId.StartsWith("preset-", StringComparison.OrdinalIgnoreCase) ||
             _editingProfileId.StartsWith("gallery-", StringComparison.OrdinalIgnoreCase));

        bool isCreatingNewProfile = string.IsNullOrWhiteSpace(_editingProfileId) ||
                                    isBuiltInId ||
                                    _editingSource == CrosshairSource.Preset;

        var preSaveBaseline = _savedBaselineSnapshot;
        if (isCreatingNewProfile)
        {
            if (_lastRecordedSnapshot is not null && (preSaveBaseline is null || !SnapshotsEqual(preSaveBaseline, _lastRecordedSnapshot)))
            {
                PushUndoSnapshot(preSaveBaseline ?? _lastRecordedSnapshot);
            }
        }
        else if (preSaveBaseline is not null && !SnapshotsEqual(preSaveBaseline, CaptureSnapshot()))
        {
            PushUndoSnapshot(preSaveBaseline);
        }

        if (isBuiltInId || _editingSource == CrosshairSource.Preset)
        {
            _editingProfileId = null;
            _editingSource = !string.IsNullOrWhiteSpace(_originalValorantCode)
                ? CrosshairSource.ValorantImport
                : ShapeMode == CrosshairShapeMode.CustomImage ? CrosshairSource.ImageImport : CrosshairSource.Custom;
        }

        var profile = new CrosshairProfile
        {
            Id = _editingProfileId ?? Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(ProfileName) ? NextDefaultCrosshairName(_coordinator.Crosshairs) : ProfileName.Trim(),
            Category = string.IsNullOrWhiteSpace(ProfileCategory) ? "Custom" : ProfileCategory.Trim(),
            Source = _editingSource,
            OriginalValorantCode = _originalValorantCode ?? ExportedValorantCode,
            Settings = PreviewModel.Clone()
        };

        _isRestoringSnapshot = true;
        try
        {
            _editingProfileId = profile.Id;
            ProfileName = profile.Name;
            ProfileCategory = profile.Category;
        }
        finally
        {
            _isRestoringSnapshot = false;
        }

        _preImportSnapshot = null;
        BaselineModel = PreviewModel.Clone();
        await _coordinator.SaveAndApplyCrosshairAsync(profile, setAsActive: true);
        RefreshSavedUserProfiles();

        var savedSnap = CaptureSnapshot();
        _savedBaselineSnapshot = savedSnap;
        _lastRecordedSnapshot = savedSnap;
        if (isCreatingNewProfile || _initialLoadedSnapshot is null)
        {
            _initialLoadedSnapshot = savedSnap;
        }

        var active = _coordinator.ActiveProfile;
        _lastSyncedActiveProfileId = active?.Id;
        _lastSyncedActiveSignature = active is null ? null : SerializeProfileSignature(active);
        _lastEditProperty = null;
        NotifyUndoResetState();

        StatusMessage = $"{Loc.Get("Common_Save")}: {profile.Name}";
        _coordinator.PublishToast($"{Loc.Get("Toast_ProfileApplied")}: {profile.Name}", ToastSeverity.Success);
    }

    [RelayCommand]
    private async Task SaveAsNewAsync()
    {
        PushUndoSnapshot(_savedBaselineSnapshot ?? _lastRecordedSnapshot ?? CaptureSnapshot());
        _editingProfileId = null;
        _editingSource = ShapeMode == CrosshairShapeMode.CustomImage
            ? CrosshairSource.ImageImport
            : !string.IsNullOrWhiteSpace(_originalValorantCode) ? CrosshairSource.ValorantImport : CrosshairSource.Custom;
        await SaveChangesAsync();
    }

    private static string NormalizeHexOrFallback(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var clean = hex.Trim().TrimStart('#').ToUpperInvariant();
        if ((clean.Length == 6 || clean.Length == 8) && clean.All(Uri.IsHexDigit))
        {
            return "#" + clean;
        }
        return fallback;
    }
}
