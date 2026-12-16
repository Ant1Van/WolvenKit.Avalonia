using System;
using Avalonia.Input;

namespace WolvenKit.Desktop.Services;

/// <summary>
/// Platform-aware hotkey and modifier helper (Cmd on macOS, Ctrl on Windows/Linux).
/// </summary>
public static class PlatformHotkeyHelper
{
    public static KeyModifiers CommandModifiers =>
        OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public static KeyModifiers CommandShiftModifiers => CommandModifiers | KeyModifiers.Shift;

    public static KeyModifiers CommandAltModifiers => CommandModifiers | KeyModifiers.Alt;

    public static string PrimaryModifierLabel => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    public static KeyGesture CreateCommandGesture(Key key, bool shift = false, bool alt = false)
    {
        var modifiers = CommandModifiers;
        if (shift)
        {
            modifiers |= KeyModifiers.Shift;
        }

        if (alt)
        {
            modifiers |= KeyModifiers.Alt;
        }

        return new KeyGesture(key, modifiers);
    }

    /// <summary>
    /// On macOS, Option (Alt) is the idiomatic drag-duplicate modifier because Ctrl+Click opens context menus.
    /// </summary>
    public static bool IsDragDuplicateModifier(KeyModifiers modifiers) =>
        OperatingSystem.IsMacOS()
            ? modifiers.HasFlag(KeyModifiers.Alt) || modifiers.HasFlag(KeyModifiers.Control)
            : modifiers.HasFlag(KeyModifiers.Control);
}
