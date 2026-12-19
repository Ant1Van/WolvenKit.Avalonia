using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.Common.Model.Arguments;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class ExportArgsDialog : UserControl
{
    private static readonly HashSet<string> s_collectionProps =
    [
        nameof(MeshExportArgs.Rig),
        nameof(MeshExportArgs.MultiMeshMeshes),
        nameof(MeshExportArgs.MultiMeshRigs),
        nameof(OpusExportArgs.SelectedForExport),
    ];

    public ExportArgsDialog()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is ExportArgsDialogViewModel vm)
        {
            OverlayPropertyGrid.SetObject(
                vm.ArgsWrapper,
                collectionPropertyNames: s_collectionProps,
                collectionEditorCallback: (targetObj, propName) =>
                {
                    if (targetObj is ExportArgs exportArgs)
                    {
                        return vm.InitCollectionEditor(new CallbackArguments(exportArgs, propName));
                    }

                    return Task.CompletedTask;
                });
        }
        else
        {
            OverlayPropertyGrid.SetObject(null);
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ExportArgsDialogViewModel vm)
        {
            return;
        }

        vm.UserCanceled = false;
        vm.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ExportArgsDialogViewModel vm)
        {
            return;
        }

        vm.UserCanceled = true;
        vm.Close();
    }
}
