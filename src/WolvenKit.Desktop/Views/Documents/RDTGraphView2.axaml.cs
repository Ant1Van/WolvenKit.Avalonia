using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.GraphEditor;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Quest;

namespace WolvenKit.Desktop.Views.Documents;

public partial class RDTGraphView2 : UserControl
{
    private RDTGraphViewModel2? _vm;

    public RDTGraphView2()
    {
        InitializeComponent();

        Editor.NodeDoubleClicked += OnNodeDoubleClicked;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _vm = DataContext as RDTGraphViewModel2;
        if (_vm is null)
        {
            BreadcrumbPanel.Children.Clear();
            Editor.Source = null;
            return;
        }

        if (_vm.History.Count == 0 && _vm.MainGraph is not null)
        {
            _vm.History.Add(_vm.MainGraph);
        }

        Editor.Source = _vm.History.LastOrDefault() ?? _vm.MainGraph;
        RebuildBreadcrumb();
    }

    private void OnNodeDoubleClicked(NodeViewModel node)
    {
        if (_vm is null || node is not questPhaseNodeDefinitionWrapper phaseNode || phaseNode.Graph is not { } subGraph)
        {
            return;
        }

        if (!_vm.History.Contains(subGraph))
        {
            _vm.History.Add(subGraph);
        }

        Editor.Source = subGraph;
        RebuildBreadcrumb();
    }

    private void RebuildBreadcrumb()
    {
        BreadcrumbPanel.Children.Clear();
        if (_vm is null)
        {
            return;
        }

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
                Content = string.IsNullOrWhiteSpace(graph.Title) ? "Root Graph" : graph.Title,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 2),
                FontSize = 12,
                Foreground = i == _vm.History.Count - 1 ? Brush.Parse("#52F1FF") : Brushes.White,
            };
            btn.Click += (_, _) =>
            {
                if (_vm is null) return;
                while (_vm.History.Count > idx + 1)
                {
                    _vm.History.RemoveAt(_vm.History.Count - 1);
                }

                Editor.Source = graph;
                RebuildBreadcrumb();
            };
            BreadcrumbPanel.Children.Add(btn);
        }
    }
}
