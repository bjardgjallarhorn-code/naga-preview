namespace NagaPreview.Models;

public enum HotkeyAction { Character, Slot, Next, Previous }

// One user-defined global hotkey. Modifiers use the RegisterHotKey flags (Alt=1, Ctrl=2, Shift=4, Win=8);
// Key is a Windows virtual-key code (0 = not set yet).
public sealed class HotkeyBinding
{
    public HotkeyAction Action { get; set; } = HotkeyAction.Character;
    public string Target { get; set; } = "";   // character name (Character) or 1-based list position (Slot)
    public uint Modifiers { get; set; }
    public uint Key { get; set; }

    public static List<HotkeyBinding> Defaults() =>
        Enumerable.Range(1, 9).Select(i => new HotkeyBinding
        {
            Action = HotkeyAction.Slot, Target = i.ToString(), Modifiers = 0x2 | 0x1, Key = (uint)(0x30 + i) // Ctrl+Alt+1..9
        }).ToList();
}
