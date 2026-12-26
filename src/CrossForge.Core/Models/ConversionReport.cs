namespace CrossForge.Core.Models;

public enum ConversionSupportLevel
{
    Supported = 0,
    PartiallySupported = 1,
    Unsupported = 2
}

public sealed record ParameterConversionItem(
    string Section,
    string Key,
    string ParameterName,
    string RawValue,
    ConversionSupportLevel SupportLevel,
    string Explanation);

public sealed class ConversionReport
{
    public ValorantSectionKind SectionUsed { get; set; }
    public List<ParameterConversionItem> Items { get; set; } = [];

    public IReadOnlyList<ParameterConversionItem> SupportedItems =>
        Items.Where(i => i.SupportLevel == ConversionSupportLevel.Supported).ToList();

    public IReadOnlyList<ParameterConversionItem> PartiallySupportedItems =>
        Items.Where(i => i.SupportLevel == ConversionSupportLevel.PartiallySupported).ToList();

    public IReadOnlyList<ParameterConversionItem> UnsupportedItems =>
        Items.Where(i => i.SupportLevel == ConversionSupportLevel.Unsupported).ToList();
}
