using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Core.Services;

public interface IModifierViewStateService: INotifyPropertyChanged
{
    public static List<Key> ModifierKeys =
    [
        Key.LeftShift,
        Key.RightShift,
        Key.LeftCtrl,
        Key.RightCtrl,
        Key.LeftAlt,
        Key.RightAlt
    ];
    public abstract void RefreshModifierStates(bool skipUpdate = false);
    public abstract bool GetModifierState(KeyModifiers key, bool noOtherModifiersPressed = false);
    void OnKeystateChanged(KeyEventArgs? e);

    public abstract bool IsShiftKeyPressed { get; }
    public abstract bool IsShiftKeyPressedOnly { get; }

    public abstract bool IsCtrlKeyPressed { get; }
    public abstract bool IsCtrlKeyPressedOnly { get; }

    public abstract bool IsAltKeyPressed { get; }
    public abstract bool IsAltKeyPressedOnly { get; }

    public abstract bool IsNoModifierPressed { get; }
    public abstract bool IsCtrlShiftOnlyPressed { get; }
    public abstract bool IsCtrlAltOnlyPressed { get; }
    public abstract bool IsAltShiftOnlyPressed { get; }

    public abstract event Action? ModifierStateChanged;
}