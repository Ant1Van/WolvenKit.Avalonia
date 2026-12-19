using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class ImportArgsDialog : UserControl
{
    private static readonly HashSet<string> s_hiddenProps =
    [
        "Target File Format",
    ];

    public ImportArgsDialog()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is ImportArgsDialogViewModel vm)
        {
            OverlayPropertyGrid.SetObject(vm.Args, hiddenDisplayNames: s_hiddenProps);
        }
        else
        {
            OverlayPropertyGrid.SetObject(null);
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportArgsDialogViewModel vm)
        {
            return;
        }

        vm.UserCanceled = false;
        vm.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportArgsDialogViewModel vm)
        {
            return;
        }

        vm.UserCanceled = true;
        vm.Close();
    }
}
