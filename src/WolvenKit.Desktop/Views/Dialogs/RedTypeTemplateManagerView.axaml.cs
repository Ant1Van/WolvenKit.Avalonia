using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Common.Model;
using WolvenKit.Core.Services;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class RedTypeTemplateManagerView : UserControl
{
    private readonly DispatcherTimer _metadataDebounceTimer;
    private RedTypeTemplateManagerViewModel? _vm;

    public RedTypeTemplateManagerView()
    {
        InitializeComponent();

        _metadataDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _metadataDebounceTimer.Tick += (_, _) =>
        {
            _metadataDebounceTimer.Stop();
            _vm?.SaveModifiedTemplates();
        };

        DataContextChanged += (_, _) => _vm = DataContext as RedTypeTemplateManagerViewModel;
        DetachedFromVisualTree += (_, _) =>
        {
            _metadataDebounceTimer.Stop();
            _vm?.SaveModifiedTemplates();
        };
    }

    private async void OnEditClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: RedTypeTemplateManagerOption template })
        {
            return;
        }

        await _vm.EditFile(template);
    }

    private async void OnTemplateGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || TemplateDataGrid.SelectedItem is not RedTypeTemplateManagerOption template)
        {
            return;
        }

        await _vm.EditFile(template);
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: RedTypeTemplateManagerOption template })
        {
            return;
        }

        await _vm.DeleteFile(template);
    }

    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || _vm.SelectedType is null)
        {
            return;
        }

        await _vm.AddTemplate(_vm.SelectedType.Type, FileNameTextBox.Text ?? string.Empty);
    }

    private void OnMetadataTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_vm?.SelectedTemplate is not { CanEdit: true })
        {
            return;
        }

        _metadataDebounceTimer.Stop();
        _metadataDebounceTimer.Start();
    }

    private void OnFileNameTextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = FileNameTextBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            TemplateNameErrorTextBlock.Text = "Template name cannot be empty";
            TemplateNameErrorTextBlock.IsVisible = true;
            return;
        }

        if (!FilepathValidationTools.IsOsFileNameValid(text.TrimEnd()))
        {
            TemplateNameErrorTextBlock.Text = "Template name must be a valid operating system file name";
            TemplateNameErrorTextBlock.IsVisible = true;
            return;
        }

        TemplateNameErrorTextBlock.IsVisible = false;
    }
}
