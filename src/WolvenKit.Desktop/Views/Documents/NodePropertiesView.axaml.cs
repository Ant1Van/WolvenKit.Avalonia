using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Splat;
using WolvenKit.App.Factories;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.GraphEditor;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.Views.Documents;

public partial class NodePropertiesView : UserControl
{
    private readonly IChunkViewmodelFactory? _chunkFactory;
    private readonly AppViewModel? _appViewModel;
    private ChunkViewModel? _rootChunk;
    private bool _syncing;

    public NodePropertiesView()
    {
        InitializeComponent();

        _chunkFactory = Locator.Current.GetService<IChunkViewmodelFactory>();
        _appViewModel = Locator.Current.GetService<AppViewModel>();

        PropertyTree.PropertyChanged += OnPropertyTreeChanged;
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        NodeSelectionService.Instance.PropertyChanged += OnNodeSelectionChanged;
        NodePropertiesSelectionService.Instance.PropertyChanged += OnNodePropSelectionChanged;
        NodePropertyUpdateService.PropertyPanelRefreshRequested += OnRefreshRequested;
        NodePropertyUpdateService.EventSelectionRequested += OnEventSelectionRequested;

        RebuildForNode(NodeSelectionService.Instance.SelectedNode);
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        NodeSelectionService.Instance.PropertyChanged -= OnNodeSelectionChanged;
        NodePropertiesSelectionService.Instance.PropertyChanged -= OnNodePropSelectionChanged;
        NodePropertyUpdateService.PropertyPanelRefreshRequested -= OnRefreshRequested;
        NodePropertyUpdateService.EventSelectionRequested -= OnEventSelectionRequested;
    }

    private void OnNodeSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NodeSelectionService.SelectedNode))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => RebuildForNode(NodeSelectionService.Instance.SelectedNode));
        }
    }

    private void OnNodePropSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || e.PropertyName != nameof(NodePropertiesSelectionService.SelectedProperty))
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _syncing = true;
            try
            {
                var prop = NodePropertiesSelectionService.Instance.SelectedProperty;
                PropertyTree.SelectedItem = prop;
                PropertyEditor.DataContext = prop;
            }
            finally
            {
                _syncing = false;
            }
        });
    }

    private void OnPropertyTreeChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_syncing || e.Property != Tools.RedTreeView.SelectedItemProperty)
        {
            return;
        }

        _syncing = true;
        try
        {
            var selected = PropertyTree.SelectedItem;
            NodePropertiesSelectionService.Instance.SelectedProperty = selected;
            PropertyEditor.DataContext = selected;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnRefreshRequested(object? sender, EventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() => RebuildForNode(NodeSelectionService.Instance.SelectedNode));
    }

    private void OnEventSelectionRequested(object? sender, EventSelectionRequestedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_rootChunk is null)
            {
                return;
            }

            _rootChunk.CalculateProperties();
            _rootChunk.IsExpanded = true;
            var eventsProp = _rootChunk.TVProperties.FirstOrDefault(p =>
                p.Name.Equals("events", StringComparison.OrdinalIgnoreCase));
            if (eventsProp is null)
            {
                return;
            }

            eventsProp.CalculateProperties();
            eventsProp.IsExpanded = true;
            if (e.EventIndex >= 0 && e.EventIndex < eventsProp.TVProperties.Count)
            {
                var eventChunk = eventsProp.TVProperties[e.EventIndex];
                eventChunk.CalculateProperties();
                eventChunk.IsExpanded = true;
                NodePropertiesSelectionService.Instance.SelectedProperty = eventChunk;
                PropertyTree.SelectedItem = eventChunk;
                PropertyEditor.DataContext = eventChunk;
            }
        });
    }

    private void RebuildForNode(NodeViewModel? node)
    {
        if (node is null)
        {
            _rootChunk = null;
            HeaderTitleText.Text = "Node Properties";
            ContentGrid.IsVisible = false;
            EmptyStatePanel.IsVisible = true;
            PropertyTree.ItemsSource = null;
            PropertyEditor.DataContext = null;
            return;
        }

        HeaderTitleText.Text = $"{node.Title} (ID: {node.UniqueId})";
        ContentGrid.IsVisible = true;
        EmptyStatePanel.IsVisible = false;

        if (node.Data is IRedType redData && _chunkFactory is not null && _appViewModel is not null)
        {
            _rootChunk = _chunkFactory.ChunkViewModel(redData, node.Title, _appViewModel);
            _rootChunk.CalculateProperties();
            _rootChunk.IsExpanded = true;

            _syncing = true;
            try
            {
                PropertyTree.ItemsSource = new List<ChunkViewModel> { _rootChunk };
                PropertyTree.SelectedItem = _rootChunk;
                NodePropertiesSelectionService.Instance.SelectedProperty = _rootChunk;
                PropertyEditor.DataContext = _rootChunk;
            }
            finally
            {
                _syncing = false;
            }
        }
        else
        {
            _rootChunk = null;
            PropertyTree.ItemsSource = null;
            PropertyEditor.DataContext = null;
        }
    }
}
