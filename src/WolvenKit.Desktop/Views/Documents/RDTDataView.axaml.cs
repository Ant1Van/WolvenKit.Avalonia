using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Events;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Documents;

public partial class RDTDataView : UserControl
{
    private RDTDataViewModel? _vm;
    private bool _syncing;

    public RDTDataView()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        ChunkTree.PropertyChanged += OnTreePropertyChanged;
        ChunkTree.CurveEditorRequested += OnCurveEditorRequested;
        PropertyInspector.CurveEditorRequested += OnCurveEditorRequested;
        PropertyInspector.CNameValueChanged += OnCNameValueChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as RDTDataViewModel;
        if (_vm is null)
        {
            ChunkTree.ItemsSource = null;
            ChunkTree.SelectedItem = null;
            ChunkTree.SelectedItems = null;
            PropertyInspector.DataContext = null;
            RefGraphCanvas.DataContext = null;
            UpdateReferenceGraphVisibility(false);
            return;
        }

        _vm.PropertyChanged += OnVmPropertyChanged;

        _syncing = true;
        try
        {
            ChunkTree.SelectedItems = _vm.SelectedChunks;
            ChunkTree.ItemsSource = _vm.Chunks;
            ChunkTree.SelectedItem = _vm.SelectedChunk;
            PropertyInspector.DataContext = _vm.SelectedChunk;
            RefGraphCanvas.DataContext = _vm;
            UpdateReferenceGraphVisibility(_vm.ShowReferenceGraph);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null || _syncing)
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_vm is null)
            {
                return;
            }

            if (e.PropertyName == nameof(RDTDataViewModel.SelectedChunk))
            {
                _syncing = true;
                try
                {
                    ChunkTree.SelectedItem = _vm.SelectedChunk;
                    PropertyInspector.DataContext = _vm.SelectedChunk;
                }
                finally
                {
                    _syncing = false;
                }
            }
            else if (e.PropertyName == nameof(RDTDataViewModel.Chunks))
            {
                ChunkTree.ItemsSource = _vm.Chunks;
            }
            else if (e.PropertyName == nameof(RDTDataViewModel.ShowReferenceGraph))
            {
                UpdateReferenceGraphVisibility(_vm.ShowReferenceGraph);
            }
        });
    }

    private void OnTreePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_vm is null || _syncing)
        {
            return;
        }

        if (e.Property == Tools.RedTreeView.SelectedItemProperty)
        {
            _syncing = true;
            try
            {
                var next = ChunkTree.SelectedItem;
                _vm.SelectedChunk = next;
                PropertyInspector.DataContext = next;
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    private void UpdateReferenceGraphVisibility(bool show)
    {
        RefGraphSplitter.IsVisible = show;
        RefGraphCanvas.IsVisible = show;
        RootGrid.RowDefinitions[1].Height = show ? new GridLength(5) : new GridLength(0);
        RootGrid.RowDefinitions[2].Height = show ? new GridLength(240) : new GridLength(0);
        if (show)
        {
            RefGraphCanvas.LayoutNodes();
        }
    }

    private void OnCNameValueChanged(object? sender, ValueChangedEventArgs args)
    {
        _vm?.OnCNameValueChanged(args);
    }

    private async void OnCurveEditorRequested(object? sender, ChunkViewModel curveChunk)
    {
        var window = new CurveEditorWindow(curveChunk);
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is not null)
        {
            await window.ShowDialog(owner);
        }
        else
        {
            window.Show();
        }

        ChunkTree.RebuildRows();
        PropertyInspector.RefreshProperties();
    }
}
