using System;
using System.Collections.Generic;
using Avalonia.Controls;
using WolvenKit.App.Interaction;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop.Services;

namespace WolvenKit.Desktop.Views.Shell;

public partial class MenuBarView : UserControl
{
    public MenuBarView()
    {
        InitializeComponent();

        MenuItemOpenProject.Click += (_, _) => OpenProjectPicker();
        MenuItemDepotGenerator.Click += (_, _) => Interactions.ShowMaterialRepositoryView();
        MenuItemGenerateItemCodes.Click += (_, _) => GenerateItemCodes();
        MenuItemAddItemsToVendor.Click += (_, _) => AddItemsToVendor();
        MenuItemSaveDefaultLayout.Click += (_, _) => SaveDefaultLayoutRequested?.Invoke(this, EventArgs.Empty);
        MenuItemResetDefaultLayout.Click += (_, _) => ResetDefaultLayoutRequested?.Invoke(this, EventArgs.Empty);
        MenuItemSaveProjectLayout.Click += (_, _) => SaveProjectLayoutRequested?.Invoke(this, EventArgs.Empty);
        MenuItemResetProjectLayout.Click += (_, _) => ResetProjectLayoutRequested?.Invoke(this, EventArgs.Empty);

        PART_ScriptableMenu.ScriptedElementsChanged += (_, _) => NativeMenuRebuildRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? SaveDefaultLayoutRequested;
    public event EventHandler? ResetDefaultLayoutRequested;
    public event EventHandler? SaveProjectLayoutRequested;
    public event EventHandler? ResetProjectLayoutRequested;
    public event EventHandler? NativeMenuRebuildRequested;

    private void OpenProjectPicker()
    {
        if (DataContext is not MenuBarViewModel vm)
        {
            return;
        }

        var files = Interactions.ShowOpenFileDialog((
            "Open WolvenKit Project",
            "WolvenKit Project (*.cpmodproj)|*.cpmodproj|All files|*.*",
            false,
            vm.SettingsManager.DefaultProjectPath));

        if (files.Length > 0 && !string.IsNullOrWhiteSpace(files[0]))
        {
            vm.MainViewModel.OpenProjectCommand.Execute(files[0]);
        }
    }

    private void GenerateItemCodes()
    {
        if (DataContext is not MenuBarViewModel vm)
        {
            return;
        }

        var itemCodes = vm.GenerateItemCodesFromYaml();
        if (itemCodes.Count == 0)
        {
            return;
        }

        Interactions.ShowDictionaryAsCopyableList(
            new ShowDictAsCopyableListDialogOptions("Item codes:", "These are your item codes", itemCodes));
    }

    private void AddItemsToVendor()
    {
        if (DataContext is not MenuBarViewModel vm || vm.MainViewModel.ActiveProject is not Cp77Project project)
        {
            return;
        }

        var dialogVm = Interactions.AddItemsToStore(project);
        vm.AddItemCodesToFiles(dialogVm);
    }

    /// <summary>
    /// Populates an existing macOS <see cref="NativeMenu"/> in place from the live <see cref="ScriptableMenu"/> tree
    /// so Avalonia.Native never rejects a replaced menu instance.
    /// </summary>
    public void PopulateNativeMenu(NativeMenu target)
    {
        target.Items.Clear();
        foreach (var item in PART_ScriptableMenu.Items)
        {
            if (item is MenuItem mi && mi.IsVisible)
            {
                if (string.Equals(mi.Header?.ToString(), "HOME", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                target.Items.Add(MirrorMenuItem(mi));
            }
        }
    }

    private static NativeMenuItemBase MirrorMenuItem(MenuItem source)
    {
        var header = source.Header?.ToString() ?? string.Empty;
        var target = new NativeMenuItem(header)
        {
            IsEnabled = source.IsEnabled,
        };

        if (source.ToggleType == MenuItemToggleType.CheckBox)
        {
            target.ToggleType = MenuItemToggleType.CheckBox;
            target.IsChecked = source.IsChecked;
            target.Click += (_, _) =>
            {
                source.IsChecked = !source.IsChecked;
                target.IsChecked = source.IsChecked;
            };
        }
        else if (source.Command is not null)
        {
            target.Command = source.Command;
            target.CommandParameter = source.CommandParameter;
        }
        else if (source.Items.Count == 0)
        {
            target.Click += (_, _) => source.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        }

        if (source.Items.Count > 0)
        {
            var subMenu = new NativeMenu();
            foreach (var child in source.Items)
            {
                if (child is Separator)
                {
                    subMenu.Items.Add(new NativeMenuItemSeparator());
                }
                else if (child is MenuItem childMenu && childMenu.IsVisible)
                {
                    subMenu.Items.Add(MirrorMenuItem(childMenu));
                }
            }

            target.Menu = subMenu;
        }

        return target;
    }
}
