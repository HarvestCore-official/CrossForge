using System.Collections.ObjectModel;
using System.IO;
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

public sealed partial class ImportCodeViewModel : ObservableObject
{
    private readonly ValorantCodeParser _parser = new();
    private readonly ValorantToCrossForgeConverter _converter = new();
    private readonly IVcrdbProvider _vcrdb;
    private readonly CrossForgeCoordinator _coordinator;

    private ValorantCrosshairCode? _parsedCode;

    [ObservableProperty] private string _rawInput = "0;s;1;P;c;8;h;0;b;1;f;0;0l;2;0o;1;0a;1;0f;0;1b;0";
    [ObservableProperty] private string _profileName = string.Empty;
    [ObservableProperty] private ValorantSectionKind _selectedSection = ValorantSectionKind.Primary;
    [ObservableProperty] private CrosshairModel? _previewModel;
    [ObservableProperty] private CrosshairModel? _baselineModel;
    [ObservableProperty] private PreviewBackgroundPreset _backgroundPreset = PreviewBackgroundPreset.StoneWall;
    [ObservableProperty] private double _zoom = 1.0;
    [ObservableProperty] private bool _showComparison;
    [ObservableProperty] private double _adjustScale = 1.0;
    [ObservableProperty] private double _adjustOpacity = 1.0;

    [ObservableProperty] private bool _isValid;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private string _importStatusLabel = "พร้อมนำเข้า";
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorGuidance;
    [ObservableProperty] private string? _infoMessage;
    [ObservableProperty] private string? _pendingBrowserUrl;

    public bool HasProfileName => !string.IsNullOrWhiteSpace(ProfileName);
    public bool CanSave => IsValid && HasProfileName;
    public bool ShowNameRequiredHint => IsValid && !HasProfileName;

    public ObservableCollection<ValorantSectionKind> AvailableSections { get; } = [ValorantSectionKind.Primary];
    public ObservableCollection<ParameterConversionItem> SupportedItems { get; } = [];
    public ObservableCollection<ParameterConversionItem> PartialItems { get; } = [];
    public ObservableCollection<ParameterConversionItem> UnsupportedItems { get; } = [];
    public PreviewBackgroundPreset[] BackgroundOptions { get; } = Enum.GetValues<PreviewBackgroundPreset>();

    public ImportCodeViewModel(IVcrdbProvider vcrdb, CrossForgeCoordinator coordinator)
    {
        _vcrdb = vcrdb;
        _coordinator = coordinator;
        _ = ValidateAndConvertAsync();
    }

    async partial void OnRawInputChanged(string value) => await ValidateAndConvertAsync();

    partial void OnProfileNameChanged(string value) => NotifySaveState();

    partial void OnIsValidChanged(bool value) => NotifySaveState();

    private void NotifySaveState()
    {
        OnPropertyChanged(nameof(HasProfileName));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(ShowNameRequiredHint));
        SaveToLibraryCommand.NotifyCanExecuteChanged();
        SaveAndApplyCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedSectionChanged(ValorantSectionKind value) => RebuildConversion();

    partial void OnAdjustScaleChanged(double value) => ApplyAdjustmentsToPreview();

    partial void OnAdjustOpacityChanged(double value) => ApplyAdjustmentsToPreview();

    [RelayCommand]
    private async Task ValidateNowAsync() => await ValidateAndConvertAsync();

    private async Task ValidateAndConvertAsync()
    {
        ErrorMessage = null;
        ErrorGuidance = null;
        InfoMessage = null;
        PendingBrowserUrl = null;
        IsValid = false;
        _parsedCode = null;
        SupportedItems.Clear();
        PartialItems.Clear();
        UnsupportedItems.Clear();

        if (string.IsNullOrWhiteSpace(RawInput))
        {
            ImportStatusLabel = "รอโค้ดนำเข้า";
            ErrorMessage = "ยังไม่ได้วาง VALORANT Share Code หรือลิงก์ VCRDB";
            ErrorGuidance = "คัดลอกรหัสเป้าจาก VALORANT หรือเว็บไซต์ vcrdb.net แล้ววางลงในช่องด้านบน";
            PreviewModel = null;
            return;
        }

        IsChecking = true;
        ImportStatusLabel = "กำลังตรวจสอบ...";
        try
        {
            var lookup = await _vcrdb.ResolveInputAsync(RawInput);
            if (lookup.Status is VcrdbLookupStatus.ManualCopyRequired or VcrdbLookupStatus.NetworkError)
            {
                ImportStatusLabel = "ต้องคัดลอกโค้ดจากเบราว์เซอร์";
                PendingBrowserUrl = lookup.UrlToOpen;
                if (!string.IsNullOrWhiteSpace(lookup.SuggestedName))
                {
                    ProfileName = lookup.SuggestedName;
                }
                InfoMessage = lookup.Message;
                PreviewModel = null;
                return;
            }

            var codeToParse = lookup.ExtractedCode ?? RawInput.Trim();
            var parseResult = _parser.Parse(codeToParse);
            if (!parseResult.IsSuccess || parseResult.Code is null)
            {
                ImportStatusLabel = "โค้ดไม่ถูกต้อง";
                ErrorMessage = parseResult.CombinedErrorMessage;
                ErrorGuidance = "ตรวจสอบว่ารหัสขึ้นต้นด้วย '0;' และไม่มีเครื่องหมาย ';' ซ้อนหรือขาดค่า เช่น 0;P;c;5;0l;4;0o;2;0a;1;1b;0";
                PreviewModel = null;
                return;
            }

            _parsedCode = parseResult.Code;
            if (!string.IsNullOrWhiteSpace(lookup.SuggestedName))
            {
                ProfileName = lookup.SuggestedName;
            }

            if (parseResult.Warnings.Count > 0)
            {
                InfoMessage = string.Join(" | ", parseResult.Warnings);
            }

            var sections = _parsedCode.GetAvailableSections();
            AvailableSections.Clear();
            foreach (var s in sections) AvailableSections.Add(s);
            if (!AvailableSections.Contains(SelectedSection))
            {
                SelectedSection = ValorantSectionKind.Primary;
            }

            IsValid = true;
            ImportStatusLabel = "พร้อมนำเข้า (Valid)";
            RebuildConversion();
        }
        finally
        {
            IsChecking = false;
        }
    }

    private void RebuildConversion()
    {
        if (_parsedCode is null) return;

        var output = _converter.Convert(_parsedCode, SelectedSection);
        BaselineModel = output.Model.Clone();
        AdjustScale = Math.Round(output.Model.Scale, 2);
        AdjustOpacity = Math.Round(output.Model.MasterOpacity, 2);
        PreviewModel = output.Model.Clone();

        SupportedItems.Clear();
        PartialItems.Clear();
        UnsupportedItems.Clear();

        foreach (var item in output.Report.Items)
        {
            switch (item.SupportLevel)
            {
                case ConversionSupportLevel.Supported: SupportedItems.Add(item); break;
                case ConversionSupportLevel.PartiallySupported: PartialItems.Add(item); break;
                case ConversionSupportLevel.Unsupported: UnsupportedItems.Add(item); break;
            }
        }
    }

    private void ApplyAdjustmentsToPreview()
    {
        if (BaselineModel is null) return;
        var updated = BaselineModel.Clone();
        updated.Scale = (float)Math.Clamp(AdjustScale, 0.25, 4.0);
        updated.MasterOpacity = (float)Math.Clamp(AdjustOpacity, 0.05, 1.0);
        PreviewModel = updated;
    }

    [RelayCommand]
    private void PasteFromClipboard()
    {
        if (Clipboard.ContainsText())
        {
            RawInput = Clipboard.GetText().Trim();
        }
    }

    [RelayCommand]
    private async Task ImportFromFileAsync()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Supported Files (*.txt;*.val;*.json)|*.txt;*.val;*.json|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        var text = await File.ReadAllTextAsync(dlg.FileName);
        var defaultName = Path.GetFileNameWithoutExtension(dlg.FileName);
        if (!string.IsNullOrWhiteSpace(defaultName))
        {
            ProfileName = defaultName;
        }
        RawInput = text.Trim();
    }

    [RelayCommand]
    private void OpenVcrdbHome() => _vcrdb.OpenHomeInBrowser();

    [RelayCommand]
    private void OpenVcrdbBuilder() => _vcrdb.OpenBuilderInBrowser(_parsedCode?.RawCode);

    [RelayCommand]
    private void OpenPendingUrl()
    {
        if (!string.IsNullOrWhiteSpace(PendingBrowserUrl))
        {
            _vcrdb.OpenUrlInBrowser(PendingBrowserUrl);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveToLibraryAsync()
    {
        if (!CanSave || PreviewModel is null || _parsedCode is null) return;

        var profile = BuildImportedProfile();
        await _coordinator.SaveAndApplyCrosshairAsync(profile, setAsActive: false);
        InfoMessage = $"บันทึก '{profile.Name}' ลงใน 'เป้าของฉัน' เรียบร้อย";
        _coordinator.PublishToast("นำเข้าโค้ดและบันทึกลง เป้าของฉัน สำเร็จ", ToastSeverity.Success);
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAndApplyAsync()
    {
        if (!CanSave || PreviewModel is null || _parsedCode is null) return;

        var profile = BuildImportedProfile();
        await _coordinator.SaveAndApplyCrosshairAsync(profile, setAsActive: true);
        InfoMessage = $"บันทึกและเปิดใช้งาน '{profile.Name}' บน Overlay ทันทีแล้ว";
        _coordinator.PublishToast($"นำเข้าและใช้งาน '{profile.Name}' ทันที", ToastSeverity.Success);
    }

    private CrosshairProfile BuildImportedProfile() => new()
    {
        Name = string.IsNullOrWhiteSpace(ProfileName) ? "VALORANT Crosshair" : ProfileName.Trim(),
        Category = SelectedSection == ValorantSectionKind.Primary ? "VALORANT Import" : $"VALORANT {SelectedSection}",
        Source = CrosshairSource.ValorantImport,
        OriginalValorantCode = _parsedCode!.RawCode,
        Settings = PreviewModel!.Clone()
    };
}
