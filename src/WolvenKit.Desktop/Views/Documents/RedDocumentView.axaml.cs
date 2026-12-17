using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Splat;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Tools.EditorDifficultyLevel;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Documents;

public partial class RedDocumentView : UserControl
{
    private readonly Dictionary<RedDocumentTabViewModel, Control> _tabViewCache = [];
    private RedDocumentViewModel? _vm;
    private RedDocumentTabViewModel? _activeTab;

    public RedDocumentView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        KeyDown += OnKeyDown;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var isPrimaryModifier = OperatingSystem.IsMacOS()
            ? e.KeyModifiers.HasFlag(KeyModifiers.Meta)
            : e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (isPrimaryModifier && e.Key == Key.F)
        {
            RedDocumentViewToolbar.FocusSearchBar();
            e.Handled = true;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Detach(_vm);
        _vm = DataContext as RedDocumentViewModel;
        Attach(_vm);
    }

    private void Detach(RedDocumentViewModel? vm)
    {
        if (vm is null)
        {
            return;
        }

        vm.PropertyChanged -= OnVmPropertyChanged;
        vm.TabItemViewModels.CollectionChanged -= OnTabsCollectionChanged;
        _activeTab?.Unload();
        _activeTab = null;
        _tabViewCache.Clear();
    }

    private void Attach(RedDocumentViewModel? vm)
    {
        if (vm is null)
        {
            TabStripPanel.Children.Clear();
            TabContentHost.Content = null;
            RedDocumentViewToolbar.CurrentTab = null;
            NewEmbeddedFileButton.IsVisible = false;
            return;
        }

        vm.PropertyChanged += OnVmPropertyChanged;
        vm.TabItemViewModels.CollectionChanged += OnTabsCollectionChanged;
        NewEmbeddedFileButton.IsVisible = vm.NewEmbeddedFileCommand.CanExecute(null);

        RebuildTabStrip();
        ActivateTab(vm.SelectedTabItemViewModel ?? (vm.TabItemViewModels.Count > 0 ? vm.TabItemViewModels[0] : null));
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        if (e.PropertyName is nameof(RedDocumentViewModel.SelectedTabItemViewModel) or nameof(RedDocumentViewModel.SelectedIndex))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_vm is not null)
                {
                    ActivateTab(_vm.SelectedTabItemViewModel);
                }
            });
        }
    }

    private void OnTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_vm is null)
            {
                return;
            }

            // Prune removed tabs from cache
            var live = new HashSet<RedDocumentTabViewModel>(_vm.TabItemViewModels);
            var stale = new List<RedDocumentTabViewModel>();
            foreach (var key in _tabViewCache.Keys)
            {
                if (!live.Contains(key))
                {
                    stale.Add(key);
                }
            }

            foreach (var key in stale)
            {
                _tabViewCache.Remove(key);
            }

            RebuildTabStrip();
            ActivateTab(_vm.SelectedTabItemViewModel ?? (_vm.TabItemViewModels.Count > 0 ? _vm.TabItemViewModels[0] : null));
        });
    }

    private void RebuildTabStrip()
    {
        TabStripPanel.Children.Clear();
        if (_vm is null)
        {
            return;
        }

        NewEmbeddedFileButton.IsVisible = _vm.NewEmbeddedFileCommand.CanExecute(null);

        foreach (var tab in _vm.TabItemViewModels)
        {
            var tabButton = new Button
            {
                Tag = tab,
                Content = new TextBlock
                {
                    Text = tab.Header,
                    FontSize = 12,
                },
            };
            tabButton.Classes.Add("doc-tab-btn");
            ToolTip.SetTip(tabButton, tab.FilePath);

            if (ReferenceEquals(tab, _vm.SelectedTabItemViewModel))
            {
                tabButton.Classes.Add("active");
            }

            tabButton.Click += (_, _) =>
            {
                if (_vm is not null)
                {
                    _vm.SelectedTabItemViewModel = tab;
                    var idx = _vm.TabItemViewModels.IndexOf(tab);
                    if (idx >= 0)
                    {
                        _vm.SelectedIndex = idx;
                    }
                }
            };

            tabButton.DoubleTapped += OnTabHeaderDoubleTapped;

            if (tab is RDTDataViewModel { IsEmbeddedFile: true })
            {
                tabButton.ContextMenu = BuildEmbeddedTabContextMenu(tab);
            }

            TabStripPanel.Children.Add(tabButton);
        }
    }

    private static ContextMenu BuildEmbeddedTabContextMenu(RedDocumentTabViewModel tab)
    {
        var menu = new ContextMenu();

        var pathHeader = new MenuItem
        {
            Header = tab.RelativeFilePath,
            IsEnabled = false,
        };

        var renameItem = new MenuItem
        {
            Header = "Rename Embedded File",
            Command = tab.RenameEmbeddedFileCommand,
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "Pencil", Size = 14, Foreground = Brushes.White },
        };

        var extractItem = new MenuItem
        {
            Header = "Extract Embedded File",
            Command = tab.ExtractEmbeddedFileCommand,
            Icon = new IconBox { IconPack = IconPackType.Codicons, Kind = "Save", Size = 14, Foreground = Brush.Parse("#52F1FF") },
        };

        var deleteItem = new MenuItem
        {
            Header = "Delete Embedded File",
            Command = tab.DeleteEmbeddedFileCommand,
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "Delete", Size = 14, Foreground = Brush.Parse("#DF2935") },
        };

        menu.Items.Add(pathHeader);
        menu.Items.Add(new Separator());
        menu.Items.Add(renameItem);
        menu.Items.Add(extractItem);
        menu.Items.Add(deleteItem);
        return menu;
    }

    private void OnTabHeaderDoubleTapped(object? sender, TappedEventArgs e)
    {
        var settingsManager = Locator.Current.GetService<ISettingsManager>();
        if (settingsManager is null)
        {
            return;
        }

        var nextLevel = settingsManager.DefaultEditorDifficultyLevel switch
        {
            EditorDifficultyLevel.None => EditorDifficultyLevel.Easy,
            EditorDifficultyLevel.Easy => EditorDifficultyLevel.Default,
            EditorDifficultyLevel.Default => EditorDifficultyLevel.Advanced,
            EditorDifficultyLevel.Advanced => EditorDifficultyLevel.Easy,
            _ => EditorDifficultyLevel.Default,
        };

        settingsManager.DefaultEditorDifficultyLevel = nextLevel;
        RedDocumentViewToolbar.ViewModel?.SetEditorLevel(nextLevel);
        RedDocumentViewToolbar.RefreshMenuState();
    }

    private void ActivateTab(RedDocumentTabViewModel? tab)
    {
        if (!ReferenceEquals(_activeTab, tab))
        {
            _activeTab?.Unload();
            _activeTab = tab;
            tab?.Load();
        }

        RedDocumentViewToolbar.CurrentTab = tab;

        foreach (var child in TabStripPanel.Children)
        {
            if (child is Button btn)
            {
                var isSelected = ReferenceEquals(btn.Tag, tab);
                btn.Classes.Set("active", isSelected);
            }
        }

        if (tab is null)
        {
            TabContentHost.Content = null;
            return;
        }

        if (!_tabViewCache.TryGetValue(tab, out var control))
        {
            control = CreateTabView(tab);
            _tabViewCache[tab] = control;
        }

        TabContentHost.Content = control;
    }

    private static Control CreateTabView(RedDocumentTabViewModel tab) => tab switch
    {
        RDTDataViewModel dataVm => new RDTDataView { DataContext = dataVm },
        RDTTextureViewModel texVm => new RDTTextureView { DataContext = texVm },
        RDTInkTextureAtlasViewModel atlasVm => new RDTInkAtlasView { DataContext = atlasVm },
        RDTLayeredPreviewViewModel layeredVm => new RDTLayeredTextureView { DataContext = layeredVm },
        RDTWidgetViewModel widgetVm => new RDTWidgetView { DataContext = widgetVm },
        RDTGraphViewModel2 graphVm => new RDTGraphView2 { DataContext = graphVm },
        SceneGraphViewModel sceneVm => new SceneGraphView { DataContext = sceneVm },
        QuestPhaseGraphViewModel questVm => new QuestPhaseGraphView { DataContext = questVm },
        BehaviorGraphViewModel behVm => new BehaviorGraphView { DataContext = behVm },
        _ => BuildTabFallback(tab),
    };

    private static Control BuildTabFallback(RedDocumentTabViewModel tab) =>
        new Border
        {
            Background = Brush.Parse("#161616"),
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 8,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = tab.Header,
                        FontSize = 16,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brush.Parse("#EBEBEB"),
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = $"{tab.GetType().Name} — 3D viewport arrives in Phase 4.",
                        FontSize = 12,
                        Foreground = Brush.Parse("#969696"),
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    },
                },
            },
        };

    private void OnNewEmbeddedFileClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.NewEmbeddedFileCommand.CanExecute(null) == true)
        {
            _vm.NewEmbeddedFileCommand.Execute(null);
        }
    }
}
