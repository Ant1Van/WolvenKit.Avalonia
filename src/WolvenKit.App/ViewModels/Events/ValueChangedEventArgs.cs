using System;
using Avalonia.Interactivity;

namespace WolvenKit.App.ViewModels.Events;

public class ValueChangedEventArgs : RoutedEventArgs
{
    public ValueChangedEventArgs(RoutedEvent? routedEvent, string oldValue, string newValue)
        : base(routedEvent)
    {
        OldValue = oldValue;
        NewValue = newValue;
    }

    public ValueChangedEventArgs(string oldValue, string newValue, Type? redType = null)
        : base()
    {
        OldValue = oldValue;
        NewValue = newValue;
        RedType = redType;
    }

    public string OldValue { get; }
    public string NewValue { get; }
    public Type? RedType { get; set; }
}
