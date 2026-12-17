using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.GraphEditor;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Quest;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Documents;

public partial class QuestPhaseGraphView : UserControl
{
    private QuestPhaseGraphViewModel? _vm;
    private bool _syncing;

    public QuestPhaseGraphView()
    {
        InitializeComponent();

        QuestPhaseGraphEditor.ShowSidePanel = false;
        QuestPhaseGraphEditor.NodeDoubleClicked += OnNodeDoubleClicked;
        CuratedTree.PropertyChanged += OnTreePropertyChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.RDTViewModel.PropertyChanged -= OnRdtPropertyChanged;
            _vm.History.CollectionChanged -= OnHistoryChanged;
        }

        _vm = DataContext as QuestPhaseGraphViewModel;
        if (_vm is null)
        {
            TabButtonsPanel.Children.Clear();
            QuestPhaseGraphEditor.Source = null;
            return;
        }

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.RDTViewModel.PropertyChanged += OnRdtPropertyChanged;
        _vm.History.CollectionChanged += OnHistoryChanged;

        QuestPhaseGraphEditor.Source = _vm.History.LastOrDefault() ?? _vm.MainGraph;
        _vm.SetGraphLoaded();
        RebuildTabButtons();
        RebuildBreadcrumb();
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

    private void OnHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(RebuildBreadcrumb);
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

    private void OnNodeDoubleClicked(NodeViewModel node)
    {
        if (_vm is null || node is not questPhaseNodeDefinitionWrapper phaseNode)
        {
            return;
        }

        if (phaseNode.Graph is not { } subGraph)
        {
            return;
        }

        if (!_vm.History.Contains(subGraph))
        {
            _vm.History.Add(subGraph);
        }

        QuestPhaseGraphEditor.Source = subGraph;
        RebuildBreadcrumb();
    }

    private void RebuildBreadcrumb()
    {
        BreadcrumbPanel.Children.Clear();
        if (_vm is null || _vm.History.Count <= 1)
        {
            BreadcrumbBorder.IsVisible = false;
            return;
        }

        BreadcrumbBorder.IsVisible = true;
        for (var i = 0; i < _vm.History.Count; i++)
        {
            var graph = _vm.History[i];
            var idx = i;
            if (i > 0)
            {
                BreadcrumbPanel.Children.Add(new TextBlock
                {
                    Text = "›",
                    Foreground = Brushes.Gray,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            var btn = new Button
            {
                Content = string.IsNullOrWhiteSpace(graph.Title) ? $"Phase {i}" : graph.Title,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 1),
                FontSize = 11,
                Foreground = i == _vm.History.Count - 1 ? Brush.Parse("#52F1FF") : Brushes.White,
            };
            btn.Click += (_, _) =>
            {
                if (_vm is null) return;
                while (_vm.History.Count > idx + 1)
                {
                    _vm.History.RemoveAt(_vm.History.Count - 1);
                }

                QuestPhaseGraphEditor.Source = graph;
                RebuildBreadcrumb();
            };
            BreadcrumbPanel.Children.Add(btn);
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
        TotalPhaseNodesText.Text = _vm.TotalPhaseNodes.ToString();
        TotalPhasePrefabsText.Text = _vm.TotalPhasePrefabs.ToString();
        TotalInplacePhasesText.Text = _vm.TotalInplacePhases.ToString();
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
