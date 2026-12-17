using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Splat;
using WolvenKit.Common.Services;

namespace WolvenKit.Desktop.Views.Templates;

public partial class LocalizationStringPopup : Window
{
    public sealed record LocEntryItem(ulong PrimaryKey, string SecondaryKey, string PreviewText)
    {
        public override string ToString() => $"{PrimaryKey}  |  {SecondaryKey}  —  {PreviewText}";
    }

    private readonly List<LocEntryItem> _allEntries = [];

    public LocEntryItem? SelectedEntry { get; private set; }

    public LocalizationStringPopup()
    {
        InitializeComponent();

        var locService = Locator.Current.GetService<ILocKeyService>();
        if (locService is not null)
        {
            foreach (var entry in locService.GetEntries().Take(25000))
            {
                var female = entry.FemaleVariant.GetString();
                var male = entry.MaleVariant.GetString();
                var preview = !string.IsNullOrEmpty(female) ? female : male;
                _allEntries.Add(new LocEntryItem(entry.PrimaryKey, entry.SecondaryKey.GetString() ?? string.Empty, preview ?? string.Empty));
            }
        }

        ApplyFilter(string.Empty);
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs e)
    {
        ApplyFilter(FilterBox.Text ?? string.Empty);
    }

    private void ApplyFilter(string query)
    {
        IEnumerable<LocEntryItem> matches = _allEntries;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            matches = _allEntries.Where(x =>
                x.PrimaryKey.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)
                || x.SecondaryKey.Contains(q, StringComparison.OrdinalIgnoreCase)
                || x.PreviewText.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var list = matches.Take(400).ToList();
        EntriesList.ItemsSource = list;
        CountText.Text = $"{list.Count} shown";
    }

    private void OnEntryDoubleTapped(object? sender, TappedEventArgs e) => ConfirmSelection();
    private void OnSelectClick(object? sender, RoutedEventArgs e) => ConfirmSelection();
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void ConfirmSelection()
    {
        if (EntriesList.SelectedItem is LocEntryItem item)
        {
            SelectedEntry = item;
            Close(item);
        }
    }
}
