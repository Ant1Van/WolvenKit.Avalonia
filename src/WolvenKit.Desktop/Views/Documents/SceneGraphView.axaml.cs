using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Timeline;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Documents;

public partial class SceneGraphView : UserControl
{
    private SceneGraphViewModel? _vm;
    private bool _syncing;

    public SceneGraphView()
    {
        InitializeComponent();

        SceneGraphEditor.ShowSidePanel = false;
        CuratedTree.PropertyChanged += OnTreePropertyChanged;
        TimelinePanel.ViewModel.PropertyChanged += OnTimelineVmPropertyChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.RDTViewModel.PropertyChanged -= OnRdtPropertyChanged;
        }

        _vm = DataContext as SceneGraphViewModel;
        if (_vm is null)
        {
            TabButtonsPanel.Children.Clear();
            SceneGraphEditor.DataContext = null;
            return;
        }

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.RDTViewModel.PropertyChanged += OnRdtPropertyChanged;

        SceneGraphEditor.DataContext = _vm;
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

    private void OnTimelineVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SectionTimelineViewModel.HasSectionNode))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateTimelineVisibility);
        }
    }

    private void UpdateTimelineVisibility()
    {
        var show = TimelinePanel.ViewModel.HasSectionNode;
        TimelineSplitter.IsVisible = show;
        TimelinePanel.IsVisible = show;
        MainContentGrid.RowDefinitions[1].Height = show ? new GridLength(4) : new GridLength(0);
        MainContentGrid.RowDefinitions[2].Height = show ? new GridLength(220) : new GridLength(0);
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

        SceneTitleText.Text = _vm.SceneTitleWithCategory;
        TotalNodesText.Text = _vm.TotalNodes.ToString();
        TotalActorsText.Text = _vm.TotalActors.ToString();
        TotalPropsText.Text = _vm.TotalProps.ToString();
        TotalChoicesText.Text = _vm.TotalChoices.ToString();
        TotalDialoguesText.Text = _vm.TotalDialogues.ToString();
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

        ActionButtonBar.IsVisible = _vm.IsButtonBarVisible;
        AddActorBtn.IsVisible = _vm.IsActorCreationVisible;
        AddPropBtn.IsVisible = _vm.IsPropCreationVisible;
        AddDialogueBtn.IsVisible = _vm.IsDialogueCreationVisible;
        AddOptionBtn.IsVisible = _vm.IsOptionCreationVisible;
        ImportDialogueBtn.IsVisible = _vm.IsDialogueImportVisible;
        AddAnimationBtn.IsVisible = _vm.IsAnimationCreationVisible;
        AddWorkspotBtn.IsVisible = _vm.IsWorkspotCreationVisible;
        AddEffectBtn.IsVisible = _vm.IsEffectCreationVisible;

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

        UpdateTimelineVisibility();
    }

    private void OnAddActorClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewActorCommand.Execute(null);
    private void OnAddPropClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewPropCommand.Execute(null);
    private void OnAddDialogueClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewDialogueCommand.Execute(null);
    private void OnAddOptionClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewOptionCommand.Execute(null);
    private void OnImportDialogueClick(object? sender, RoutedEventArgs e) => _vm?.ImportDialogueCommand.Execute(null);
    private void OnAddAnimationClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewAnimationCommand.Execute(null);
    private void OnAddWorkspotClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewWorkspotCommand.Execute(null);
    private void OnAddEffectClick(object? sender, RoutedEventArgs e) => _vm?.CreateNewEffectCommand.Execute(null);
}
