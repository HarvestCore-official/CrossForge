namespace CrossForge.Core.Models;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8
}

public enum HotkeyAction
{
    ToggleOverlay = 1,
    ToggleCrosshairVisibility = 2,
    NextCrosshair = 3,
    PreviousCrosshair = 4,
    IncreaseScale = 5,
    DecreaseScale = 6,
    IncreaseOpacity = 7,
    DecreaseOpacity = 8,
    TogglePositionLock = 9,
    ResetPosition = 10
}

public sealed class HotkeyBinding
{
    public HotkeyModifiers Modifiers { get; set; }
    public int VirtualKey { get; set; }
    public bool Enabled { get; set; } = true;

    public bool IsUnassigned => VirtualKey <= 0;

    public HotkeyBinding Clone() => new()
    {
        Modifiers = Modifiers,
        VirtualKey = VirtualKey,
        Enabled = Enabled
    };

    public string ToDisplayString()
    {
        if (!Enabled || VirtualKey <= 0)
        {
            return "None";
        }

        var parts = new List<string>(4);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(FormatVirtualKey(VirtualKey));
        return string.Join(" + ", parts);
    }

    public static string FormatVirtualKey(int vk) => vk switch
    {
        >= 0x70 and <= 0x87 => $"F{vk - 0x70 + 1}",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        0x20 => "Space",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0xBB => "+",
        0xBD => "-",
        _ => $"VK_{vk:X2}"
    };
}
