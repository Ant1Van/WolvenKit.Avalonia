using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Splat;
using WolvenKit.App.Scripting;
using WolvenKit.App.Services;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Others;

/// <summary>
/// Avalonia port of WolvenKit's <c>ScriptableMenu</c> allowing <c>ui_*.wscript</c> scripts to
/// dynamically inject top-level and nested menu items into <c>MenuBarMain</c>.
/// </summary>
public class ScriptableMenu : Menu, IScriptableControl
{
    public static readonly StyledProperty<string> ScriptingNameProperty =
        AvaloniaProperty.Register<ScriptableMenu, string>(nameof(ScriptingName), string.Empty);

    private readonly List<MenuItem> _scriptedElements = [];
    private AppScriptService? _scriptService;
    private bool _disposed;

    public string ScriptingName
    {
        get => GetValue(ScriptingNameProperty);
        set => SetValue(ScriptingNameProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Menu);

    public event EventHandler? ScriptedElementsChanged;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (string.IsNullOrWhiteSpace(ScriptingName))
        {
            return;
        }

        _scriptService ??= Locator.Current.GetService<AppScriptService>();
        _scriptService?.RegisterControl(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _scriptService?.UnRegisterControl(this);
        base.OnDetachedFromVisualTree(e);
    }

    public void AddScriptedElements(List<ScriptFunctionWrapper> scriptEntries)
    {
        foreach (var entry in scriptEntries)
        {
            var menuItem = CreateTree(entry);
            Items.Add(menuItem);
            _scriptedElements.Add(menuItem);
        }

        ScriptedElementsChanged?.Invoke(this, EventArgs.Empty);

        static MenuItem CreateTree(ScriptFunctionWrapper scriptEntry)
        {
            var menuItem = new MenuItem
            {
                Header = scriptEntry.Name,
                Padding = new Thickness(10, 5),
            };

            if (scriptEntry.HasFunction)
            {
                menuItem.Click += (_, _) => scriptEntry.Execute();
                menuItem.Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ScriptText", Size = 14 };
            }

            foreach (var child in scriptEntry.Children)
            {
                menuItem.Items.Add(CreateTree(child));
            }

            return menuItem;
        }
    }

    public void RemoveScriptedElements()
    {
        foreach (var element in _scriptedElements)
        {
            Items.Remove(element);
        }

        _scriptedElements.Clear();
        ScriptedElementsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _scriptService?.UnRegisterControl(this);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
