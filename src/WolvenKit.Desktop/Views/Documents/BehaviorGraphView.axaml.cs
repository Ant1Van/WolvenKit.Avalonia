using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Documents;

public partial class BehaviorGraphView : UserControl
{
    private BehaviorGraphViewModel? _vm;
    private bool _syncing;

    public BehaviorGraphView()
    {
        InitializeComponent();

        BehaviorGraphEditor.ShowSidePanel = false;
        CuratedTree.PropertyChanged += OnTreePropertyChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.RDTViewModel.PropertyChanged -= OnRdtPropertyChanged;
        }

        _vm = DataContext as BehaviorGraphViewModel;
        if (_vm is null)
        {
            TabButtonsPanel.Children.Clear();
            BehaviorGraphEditor.DataContext = null;
            return;
        }

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.RDTViewModel.PropertyChanged += OnRdtPropertyChanged;

        BehaviorGraphEditor.DataContext = _vm;
        _vm.SetGraphLoaded();
        RebuildTabButtons();
        SyncAll();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(SyncAll);
    }

    private void OnRdtPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null || _syncing) return;
        if (e.PropertyName == nameof(RDTDataViewModel.SelectedChunk))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_vm is null) return;
                _syncing = true;
                try
                {
                    CuratedTree.SelectedItem = _vm.RDTViewModel.SelectedChunk;
                    CuratedInspector.DataContext = _vm.RDTViewModel.SelectedChunk;
                }
                finally
                {
                    _syncing = false;
                }
            });
        }
    }

    private void OnTreePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_vm is null || _syncing || e.Property != Tools.RedTreeView.SelectedItemProperty)
        {
            return;
        }

        _syncing = true;
        try
        {
            _vm.RDTViewModel.SelectedChunk = CuratedTree.SelectedItem;
            CuratedInspector.DataContext = CuratedTree.SelectedItem;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RebuildTabButtons()
    {
        TabButtonsPanel.Children.Clear();
        if (_vm is null) return;

        foreach (var tab in _vm.Tabs)
        {
            var btn = new Button
            {
                Tag = tab,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        new IconBox { IconPack = IconPackType.Material, Kind = tab.Icon, Size = 14, Foreground = Brushes.White },
                        new TextBlock { Text = tab.Header, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            btn.Classes.Add("graph-tab-btn");
            btn.Click += (_, _) =>
            {
                if (_vm is not null)
                {
                    _vm.SelectedTab = tab;
                    SyncAll();
                }
            };
            TabButtonsPanel.Children.Add(btn);
        }
    }

    private void SyncAll()
    {
        if (_vm is null) return;

        FileNameText.Text = _vm.FileName;
        TotalNodesText.Text = _vm.TotalNodes.ToString();
        TotalArgumentsText.Text = _vm.TotalArguments.ToString();
        TotalFsmNodesText.Text = _vm.TotalFsmNodes.ToString();
        TotalSubtreesText.Text = _vm.TotalSubtrees.ToString();
        LoadingOverlay.IsVisible = _vm.IsGraphLoading;

        foreach (var child in TabButtonsPanel.Children)
        {
            if (child is Button btn)
            {
                btn.Classes.Set("active", ReferenceEquals(btn.Tag, _vm.SelectedTab));
            }
        }

        var isNodeProps = string.Equals(_vm.SelectedTab?.Header, "Node Properties", StringComparison.Ordinal);
        TraditionalTabGrid.IsVisible = !isNodeProps;
        NodePropsView.IsVisible = isNodeProps;

        if (!isNodeProps)
        {
            var items = (_vm.SelectedTabContent as IEnumerable<ChunkViewModel>)?.ToList();
            _syncing = true;
            try
            {
                CuratedTree.SelectedItems = _vm.RDTViewModel.SelectedChunks;
                CuratedTree.ItemsSource = items;
                CuratedTree.SelectedItem = _vm.RDTViewModel.SelectedChunk ?? items?.FirstOrDefault();
                CuratedInspector.DataContext = CuratedTree.SelectedItem;
            }
            finally
            {
                _syncing = false;
            }
        }
    }
}
