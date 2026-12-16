using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Splat;
using WolvenKit.App.ViewModels.HomePage.Pages;

namespace WolvenKit.Desktop.Views.HomePage.Pages;

public partial class WelcomePageView : UserControl
{
    private bool _isStackedLayout;
    private bool _isNarrowHeader;
    private bool _layoutModeInitialized;
    private bool _syncingOrderSelection;
    private TopLevel? _hostTopLevel;
    private readonly TranslateTransform _pinnedHeaderTransform = new();
    private readonly TranslateTransform _recentHeaderTransform = new();

    public WelcomePageView()
    {
        InitializeComponent();
        PinnedHeader.RenderTransform = _pinnedHeaderTransform;
        RecentHeader.RenderTransform = _recentHeaderTransform;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => UpdateLayoutMode();
    }

    private WelcomePageViewModel? Vm => DataContext as WelcomePageViewModel;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is not WelcomePageViewModel)
        {
            DataContext = Locator.Current.GetService<WelcomePageViewModel>();
        }

        _hostTopLevel = TopLevel.GetTopLevel(this);
        if (_hostTopLevel is not null)
        {
            _hostTopLevel.SizeChanged += OnHostSizeChanged;
        }

        SyncOrderComboBoxesFromVm();
        UpdateLayoutMode();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_hostTopLevel is not null)
        {
            _hostTopLevel.SizeChanged -= OnHostSizeChanged;
            _hostTopLevel = null;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e) => SyncOrderComboBoxesFromVm();

    private void OnHostSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateLayoutMode();

    private void SyncOrderComboBoxesFromVm()
    {
        if (Vm is null)
        {
            return;
        }

        _syncingOrderSelection = true;
        try
        {
            PinnedOrder.SelectedIndex = Math.Clamp(Vm.SelectedPinnedOrder, 0, Math.Max(0, Vm.SortMode.Count - 1));
            RecentOrder.SelectedIndex = Math.Clamp(Vm.SelectedRecentOrder, 0, Math.Max(0, Vm.SortMode.Count - 1));
        }
        finally
        {
            _syncingOrderSelection = false;
        }
    }

    private void OnPinnedOrderSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingOrderSelection || Vm is null)
        {
            return;
        }

        if (PinnedOrder.SelectedItem is KeyValuePair<string, int> kv)
        {
            Vm.SelectedPinnedOrder = kv.Value;
        }
    }

    private void OnRecentOrderSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingOrderSelection || Vm is null)
        {
            return;
        }

        if (RecentOrder.SelectedItem is KeyValuePair<string, int> kv)
        {
            Vm.SelectedRecentOrder = kv.Value;
        }
    }

    /// <summary>
    /// Matches upstream WelcomePageView responsive breakpoints:
    /// - ActionsColumnBreakWidth (914): switches between side-by-side and stacked single-column scroll.
    /// - WelcomeBreakWidth (1250): wraps filter/order controls onto row 1 inside section headers.
    /// </summary>
    private void UpdateLayoutMode()
    {
        var width = _hostTopLevel?.Bounds.Width ?? Bounds.Width;
        if (width <= 0)
        {
            return;
        }

        var actionsBreak = ResolveDoubleResource("WolvenKitWelcomeActionsColumnBreakWidth", 914d);
        var headerBreak = ResolveDoubleResource("WolvenKitWelcomeBreakWidth", 1250d);

        var stacked = width < actionsBreak;
        var narrowHeader = width < headerBreak;

        if (!_layoutModeInitialized || stacked != _isStackedLayout)
        {
            _isStackedLayout = stacked;
            if (stacked)
            {
                topGrid.RowDefinitions[1].Height = GridLength.Auto;
                PageScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                ProjectsScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                ActionsScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;

                Grid.SetColumn(ProjectsColumn, 0);
                Grid.SetColumnSpan(ProjectsColumn, 2);
                Grid.SetRow(ProjectsColumn, 1);
                ProjectsColumn.HorizontalAlignment = HorizontalAlignment.Center;
                ProjectsColumn.Margin = new Thickness(0, 0, 0, 24);

                Grid.SetColumn(MainActionsColumn, 0);
                Grid.SetColumnSpan(MainActionsColumn, 2);
                Grid.SetRow(MainActionsColumn, 2);
                MainActionsColumn.Margin = new Thickness(0, 0, 0, 24);

                _pinnedHeaderTransform.Y = 0;
                _recentHeaderTransform.Y = 0;
            }
            else
            {
                topGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
                PageScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                ProjectsScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                ActionsScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

                Grid.SetColumn(ProjectsColumn, 0);
                Grid.SetColumnSpan(ProjectsColumn, 1);
                Grid.SetRow(ProjectsColumn, 1);
                ProjectsColumn.HorizontalAlignment = HorizontalAlignment.Stretch;
                ProjectsColumn.Margin = new Thickness(6, 0, 0, 24);

                Grid.SetColumn(MainActionsColumn, 1);
                Grid.SetColumnSpan(MainActionsColumn, 1);
                Grid.SetRow(MainActionsColumn, 1);
                MainActionsColumn.Margin = new Thickness(6, 0, 0, 24);
            }
        }

        if (!_layoutModeInitialized || narrowHeader != _isNarrowHeader)
        {
            _isNarrowHeader = narrowHeader;
            ApplyHeaderResponsiveLayout(PinnedActionGrid, narrowHeader);
            ApplyHeaderResponsiveLayout(RecentActionGrid, narrowHeader);
        }

        _layoutModeInitialized = true;
        UpdateStickySectionHeaders();
    }

    private static void ApplyHeaderResponsiveLayout(Grid actionGrid, bool narrow)
    {
        if (narrow)
        {
            Grid.SetColumn(actionGrid, 0);
            Grid.SetColumnSpan(actionGrid, 3);
            Grid.SetRow(actionGrid, 1);
            actionGrid.HorizontalAlignment = HorizontalAlignment.Left;
            actionGrid.Margin = new Thickness(0, 8, 0, 0);
        }
        else
        {
            Grid.SetColumn(actionGrid, 2);
            Grid.SetColumnSpan(actionGrid, 1);
            Grid.SetRow(actionGrid, 0);
            actionGrid.HorizontalAlignment = HorizontalAlignment.Right;
            actionGrid.Margin = new Thickness(0);
        }
    }

    private double ResolveDoubleResource(string key, double fallback)
    {
        if (Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var value) == true && value is double d)
        {
            return d;
        }

        return fallback;
    }

    private void OnProjectsScrollChanged(object? sender, ScrollChangedEventArgs e) => UpdateStickySectionHeaders();

    private void UpdateStickySectionHeaders()
    {
        if (_isStackedLayout || !IsLoaded)
        {
            return;
        }

        var offset = ProjectsScrollViewer.Offset.Y;
        var viewportHeight = ProjectsScrollViewer.Viewport.Height;

        UpdateStickyHeader(PinnedSection, PinnedHeader, _pinnedHeaderTransform, offset, viewportHeight);
        UpdateStickyHeader(RecentSection, RecentHeader, _recentHeaderTransform, offset, viewportHeight);
    }

    private void UpdateStickyHeader(
        Control section,
        Control header,
        TranslateTransform transform,
        double scrollOffset,
        double viewportHeight)
    {
        if (!section.IsVisible || section.Bounds.Height <= 0 || header.Bounds.Height <= 0 || viewportHeight <= 0)
        {
            transform.Y = 0;
            return;
        }

        var origin = section.TranslatePoint(new Point(0, 0), ProjectsScrollContent);
        if (origin is null)
        {
            transform.Y = 0;
            return;
        }

        var sectionTop = origin.Value.Y + header.Margin.Top;
        var headerBlockHeight = header.Bounds.Height + header.Margin.Top + header.Margin.Bottom;
        var maxStick = Math.Max(0, section.Bounds.Height - headerBlockHeight);

        var yMin = scrollOffset - sectionTop;
        var yMax = scrollOffset + viewportHeight - headerBlockHeight - sectionTop;

        var y = yMin <= yMax ? Math.Clamp(0d, yMin, yMax) : yMin;
        if (y > maxStick)
        {
            y = maxStick;
        }

        transform.Y = y;
    }

    private void OnNewProjectClicked(object? sender, RoutedEventArgs e)
    {
        if (Vm?.NewProjectCommand.CanExecute(null) == true)
        {
            Vm.NewProjectCommand.Execute(null);
        }
    }

    private void OnOpenProjectClicked(object? sender, RoutedEventArgs e)
    {
        if (Vm?.OpenProjectCommand.CanExecute(string.Empty) == true)
        {
            Vm.OpenProjectCommand.Execute(string.Empty);
        }
    }

    private void OnContinueToEditorClicked(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CloseHomePageCommand.CanExecute(null) == true)
        {
            Vm.CloseHomePageCommand.Execute(null);
        }
    }

    private void OnProjectCardClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: WelcomePageViewModel.FancyProjectObject project }
            && Vm?.OpenProjectCommand.CanExecute(project.ProjectPath) == true)
        {
            Vm.OpenProjectCommand.Execute(project.ProjectPath);
        }
    }

    private void OnOpenInExplorerClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: WelcomePageViewModel.FancyProjectObject project }
            && Vm?.OpenInExplorerCommand.CanExecute(project.ProjectPath) == true)
        {
            Vm.OpenInExplorerCommand.Execute(project.ProjectPath);
        }
    }

    private void OnDeleteProjectClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: WelcomePageViewModel.FancyProjectObject project }
            && Vm?.DeleteProjectCommand.CanExecute(project.ProjectPath) == true)
        {
            Vm.DeleteProjectCommand.Execute(project.ProjectPath);
        }
    }

    private void OnDiscordLinkClicked(object? sender, RoutedEventArgs e) => OpenLink(Vm?.DiscordLink);
    private void OnYoutubeLinkClicked(object? sender, RoutedEventArgs e) => OpenLink(Vm?.YoutubeLink);
    private void OnOpenCollectiveLinkClicked(object? sender, RoutedEventArgs e) => OpenLink(Vm?.OpenCollectiveLink);
    private void OnPatreonLinkClicked(object? sender, RoutedEventArgs e) => OpenLink(Vm?.PatreonLink);

    private void OpenLink(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url) && Vm?.OpenLinkCommand.CanExecute(url) == true)
        {
            Vm.OpenLinkCommand.Execute(url);
        }
    }
}
