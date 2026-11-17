using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using WolvenKit.Contracts;

namespace WolvenKit.Desktop;

public sealed class PropertyTreeExpansion : AvaloniaObject
{
    public static readonly AttachedProperty<bool> RememberProperty =
        AvaloniaProperty.RegisterAttached<PropertyTreeExpansion, TreeViewItem, bool>("Remember");

    private static readonly ConditionalWeakTable<PropertyNode, Expansion> states = new();

    static PropertyTreeExpansion() =>
        RememberProperty.Changed.AddClassHandler<TreeViewItem>((item, _) =>
        {
            item.DataContextChanged -= Restore;
            if (GetRemember(item))
            {
                item.DataContextChanged += Restore;
                Restore(item, EventArgs.Empty);
            }
        });

    public static bool GetRemember(TreeViewItem item) => item.GetValue(RememberProperty);
    public static void SetRemember(TreeViewItem item, bool value) => item.SetValue(RememberProperty, value);

    private static void Restore(object? sender, EventArgs args)
    {
        var item = (TreeViewItem)sender!;
        var expanded = item.DataContext is PropertyNode node &&
            states.TryGetValue(node, out var state) && state.Expanded;
        item.SetCurrentValue(TreeViewItem.IsExpandedProperty, expanded);
    }

    internal static bool Record(PropertyNode node, bool expanded)
    {
        var state = states.GetOrCreateValue(node);
        if (state.Expanded == expanded) return false;
        state.Expanded = expanded;
        return true;
    }

    private sealed class Expansion { public bool Expanded; }
}
