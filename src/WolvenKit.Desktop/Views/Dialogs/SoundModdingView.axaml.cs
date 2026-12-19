using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Extensions;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Modkit.RED4.Sounds;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class SoundModdingView : UserControl
{
    private const string AllTagsOption = "(All tags)";
    private readonly ObservableCollection<SoundEvent> _filteredEvents = [];
    private SoundModdingViewModel? _vm;

    public SoundModdingView()
    {
        InitializeComponent();
        DataGridEvents.ItemsSource = _filteredEvents;
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => RebuildEvents();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _vm = DataContext as SoundModdingViewModel;
        var tags = new List<string> { AllTagsOption };
        if (_vm is not null)
        {
            tags.AddRange(_vm.Tags);
        }

        TagFilterComboBox.ItemsSource = tags;
        TagFilterComboBox.SelectedIndex = 0;
        RebuildEvents();
    }

    private void OnTagFilterChanged(object? sender, SelectionChangedEventArgs e) => RebuildEvents();

    private void OnEventSearchChanged(object? sender, TextChangedEventArgs e) => RebuildEvents();

    private void RebuildEvents()
    {
        _filteredEvents.Clear();
        if (_vm is null)
        {
            return;
        }

        var selectedTag = TagFilterComboBox.SelectedItem as string;
        var filterByTag = !string.IsNullOrEmpty(selectedTag) && selectedTag != AllTagsOption;
        var query = EventSearchBox.Text?.Trim() ?? string.Empty;

        foreach (var ev in _vm.SoundEvents)
        {
            if (filterByTag && !ev.Tags.Contains(selectedTag!))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query) &&
                !(ev.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            _filteredEvents.Add(ev);
        }
    }

    private void OnAddSingleEventClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: SoundEvent soundEvent })
        {
            return;
        }

        _vm.SelectedEvents = [soundEvent];
        _vm.AddCommand.SafeExecute();
    }

    private void OnAddSelectedEventsClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        var selected = DataGridEvents.SelectedItems?.OfType<SoundEvent>().ToList() ?? [];
        if (selected.Count == 0)
        {
            return;
        }

        _vm.SelectedEvents = selected;
        _vm.AddCommand.SafeExecute();
    }

    private void OnDeleteCustomEventClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: CustomSoundsModel item })
        {
            return;
        }

        _vm.CustomEvents.Remove(item);
    }
}
