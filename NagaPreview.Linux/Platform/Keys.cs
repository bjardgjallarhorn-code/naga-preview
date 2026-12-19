using NagaPreview.Linux.Native;
using NagaPreview.Models;

namespace NagaPreview.Linux.Platform;

// Hotkeys are saved the same way on every system (settings.json is shared): Windows virtual-key codes and
// RegisterHotKey modifier flags (Alt=1, Ctrl=2, Shift=4, Win=8). These tables translate them to X11 keysyms.
internal static class Keys
{
    public const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8;

    private static readonly Dictionary<uint, uint> VkToSym = Build();
    private static readonly Dictionary<uint, uint> SymToVk = VkToSym.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key);

    private static Dictionary<uint, uint> Build()
    {
        var map = new Dictionary<uint, uint>();
        for (uint i = 0; i < 26; i++) map[0x41 + i] = 0x61 + i;          // A-Z -> a-z
        for (uint i = 0; i < 10; i++) map[0x30 + i] = 0x30 + i;          // 0-9
        for (uint i = 0; i < 24; i++) map[0x70 + i] = 0xFFBE + i;        // F1-F24
        for (uint i = 0; i < 10; i++) map[0x60 + i] = 0xFFB0 + i;        // keypad 0-9
        (uint Vk, uint Sym)[] rest =
        {
            (0x6A, 0xFFAA), (0x6B, 0xFFAB), (0x6D, 0xFFAD), (0x6E, 0xFFAE), (0x6F, 0xFFAF),   // keypad * + - . /
            (0x20, 0x0020), (0x0D, 0xFF0D), (0x09, 0xFF09), (0x1B, 0xFF1B), (0x08, 0xFF08),   // space enter tab esc backspace
            (0x2D, 0xFF63), (0x2E, 0xFFFF), (0x24, 0xFF50), (0x23, 0xFF57), (0x21, 0xFF55), (0x22, 0xFF56),
            (0x25, 0xFF51), (0x26, 0xFF52), (0x27, 0xFF53), (0x28, 0xFF54),                     // arrows
            (0x13, 0xFF13), (0x91, 0xFF14), (0x2C, 0xFF61), (0x14, 0xFFE5), (0x90, 0xFF7F),     // pause scroll print caps numlock
            (0xC0, 0x0060), (0xBD, 0x002D), (0xBB, 0x003D), (0xDB, 0x005B), (0xDD, 0x005D),
            (0xDC, 0x005C), (0xBA, 0x003B), (0xDE, 0x0027), (0xBC, 0x002C), (0xBE, 0x002E), (0xBF, 0x002F),
            (0xE2, 0x003C)                                                                     // the extra key left of Z on ISO keyboards
        };
        foreach (var (vk, sym) in rest) map[vk] = sym;
        return map;
    }

    public static uint? KeysymFor(uint virtualKey) => VkToSym.TryGetValue(virtualKey, out var sym) ? sym : null;

    // A key pressed in the settings window (its unshifted keysym) as a virtual-key code; 0 = not supported.
    public static uint VirtualKeyFor(uint keysym)
    {
        if (keysym is >= 0x41 and <= 0x5A) keysym += 0x20;   // upper-case letter
        if (keysym == 0xFF8D) keysym = 0xFF0D;               // keypad Enter
        return SymToVk.TryGetValue(keysym, out var vk) ? vk : 0;
    }

    public static bool IsModifierKeysym(uint keysym) => keysym is (>= 0xFFE1 and <= 0xFFEE) or 0xFE03 or 0xFF7E;

    public static uint ModifiersFromState(uint state)
    {
        uint m = 0;
        if ((state & X.Mod1Mask) != 0) m |= ModAlt;
        if ((state & X.ControlMask) != 0) m |= ModControl;
        if ((state & X.ShiftMask) != 0) m |= ModShift;
        if ((state & (X.Mod4Mask | Gtk.SuperMask)) != 0) m |= ModWin;
        return m;
    }

    public static uint XMask(uint modifiers)
    {
        uint mask = 0;
        if ((modifiers & ModAlt) != 0) mask |= X.Mod1Mask;
        if ((modifiers & ModControl) != 0) mask |= X.ControlMask;
        if ((modifiers & ModShift) != 0) mask |= X.ShiftMask;
        if ((modifiers & ModWin) != 0) mask |= X.Mod4Mask;
        return mask;
    }

    // "Ctrl+Alt+1", "Num 5", "F12", "Super+Q" (the Windows key is called Super on Linux).
    public static string Describe(uint modifiers, uint virtualKey)
    {
        if (virtualKey == 0) return "";
        var parts = new List<string>();
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        if ((modifiers & ModWin) != 0) parts.Add("Super");
        parts.Add(KeyName(virtualKey));
        return string.Join("+", parts);
    }

    private static string KeyName(uint vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        >= 0x60 and <= 0x69 => "Num " + (vk - 0x60),
        0x6A => "Num *", 0x6B => "Num +", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /",
        0x20 => "Space", 0x0D => "Enter", 0x09 => "Tab", 0x1B => "Esc", 0x08 => "Backspace",
        0x2D => "Insert", 0x2E => "Delete", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
        0x13 => "Pause", 0x91 => "ScrollLock", 0x2C => "PrintScreen", 0x14 => "CapsLock", 0x90 => "NumLock",
        0xC0 => "`", 0xBD => "-", 0xBB => "=", 0xDB => "[", 0xDD => "]", 0xDC => "\\", 0xBA => ";", 0xDE => "'",
        0xBC => ",", 0xBE => ".", 0xBF => "/", 0xE2 => "<",
        _ => $"Key 0x{vk:X2}"
    };
}

// Global switch hotkeys: XGrabKey on the root window. On X11 they work everywhere; on Wayland desktops (through
// XWayland) they work while an X11 window has focus, which includes EVE under Wine / Proton.
internal static class Hotkeys
{
    private static readonly Dictionary<(int Keycode, uint Mask), HotkeyBinding> Grabbed = new();
    private static readonly uint[] LockVariants = { 0, X.LockMask, X.Mod2Mask, X.LockMask | X.Mod2Mask };

    public enum Result { Ok, NoKey, Duplicate, InUse, Unsupported }

    public static Result Grab(HotkeyBinding b)
    {
        if (b.Key == 0) return Result.NoKey;
        if (Keys.KeysymFor(b.Key) is not { } sym) return Result.Unsupported;
        int keycode = X.XKeysymToKeycode(XConn.Display, sym);
        if (keycode == 0) return Result.Unsupported;
        uint mask = Keys.XMask(b.Modifiers);
        if (Grabbed.ContainsKey((keycode, mask))) return Result.Duplicate;
        int error = XConn.Trap(() =>
        {
            foreach (var extra in LockVariants)
                X.XGrabKey(XConn.Display, keycode, mask | extra, XConn.Root, 1, X.GrabModeAsync, X.GrabModeAsync);
        });
        if (error != 0)
        {
            XConn.Trap(() => { foreach (var extra in LockVariants) X.XUngrabKey(XConn.Display, keycode, mask | extra, XConn.Root); });
            return Result.InUse;
        }
        Grabbed[(keycode, mask)] = b;
        return Result.Ok;
    }

    public static void UngrabAll()
    {
        if (Grabbed.Count == 0) return;
        XConn.Trap(() =>
        {
            foreach (var (keycode, mask) in Grabbed.Keys)
                foreach (var extra in LockVariants) X.XUngrabKey(XConn.Display, keycode, mask | extra, XConn.Root);
        });
        Grabbed.Clear();
    }

    public static HotkeyBinding? Match(uint keycode, uint state)
    {
        uint mask = state & (X.ShiftMask | X.ControlMask | X.Mod1Mask | X.Mod4Mask);
        return Grabbed.GetValueOrDefault(((int)keycode, mask));
    }
}
