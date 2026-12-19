using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace WolvenKit.Desktop.Views.Controls;

public sealed record FilterableDropdownOption(string Display, string Value);

public partial class FilterableDropdownControl : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<FilterableDropdownControl, string?>(nameof(Label));

    public static readonly StyledProperty<string> FilterPlaceholderProperty =
        AvaloniaProperty.Register<FilterableDropdownControl, string>(nameof(FilterPlaceholder), "Filter...");

    public static readonly StyledProperty<Dictionary<string, string>?> OptionsProperty =
        AvaloniaProperty.Register<FilterableDropdownControl, Dictionary<string, string>?>(nameof(Options));

    public static readonly StyledProperty<string?> SelectedOptionProperty =
        AvaloniaProperty.Register<FilterableDropdownControl, string?>(
            nameof(SelectedOption),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ShowLabelColumnProperty =
        AvaloniaProperty.Register<FilterableDropdownControl, bool>(nameof(ShowLabelColumn), false);

    private bool _updating;
    private List<FilterableDropdownOption> _filtered = [];

    public FilterableDropdownControl()
    {
        InitializeComponent();
        UpdateLabelLayout();
    }

    public event EventHandler<string?>? SelectedOptionChanged;

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string FilterPlaceholder
    {
        get => GetValue(FilterPlaceholderProperty);
        set => SetValue(FilterPlaceholderProperty, value);
    }

    public Dictionary<string, string>? Options
    {
        get => GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public string? SelectedOption
    {
        get => GetValue(SelectedOptionProperty);
        set => SetValue(SelectedOptionProperty, value);
    }

    public bool ShowLabelColumn
    {
        get => GetValue(ShowLabelColumnProperty);
        set => SetValue(ShowLabelColumnProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LabelProperty || change.Property == ShowLabelColumnProperty)
        {
            UpdateLabelLayout();
        }
        else if (change.Property == FilterPlaceholderProperty)
        {
            FilterBox.PlaceholderText = FilterPlaceholder;
        }
        else if (change.Property == OptionsProperty)
        {
            RebuildFilteredOptions();
        }
        else if (change.Property == SelectedOptionProperty && !_updating)
        {
            SyncComboSelectionFromValue();
        }
    }

    private void UpdateLabelLayout()
    {
        var hasLabel = !string.IsNullOrEmpty(Label) || ShowLabelColumn;
        LabelTextBlock.Text = Label ?? string.Empty;
        LabelTextBlock.IsVisible = hasLabel;

        if (Content is Grid grid)
        {
            grid.ColumnDefinitions[0].Width = hasLabel ? new GridLength(180) : new GridLength(0);
        }
    }

    private void RebuildFilteredOptions()
    {
        var source = Options;
        var filter = (FilterBox.Text ?? string.Empty).Trim();

        if (source is null || source.Count == 0)
        {
            _filtered = [];
        }
        else if (string.IsNullOrEmpty(filter))
        {
            _filtered = source.Select(kvp => new FilterableDropdownOption(kvp.Key, kvp.Value)).ToList();
        }
        else
        {
            _filtered = source
                .Where(kvp =>
                    kvp.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || kvp.Value.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(kvp => new FilterableDropdownOption(kvp.Key, kvp.Value))
                .ToList();
        }

        _updating = true;
        try
        {
            OptionsComboBox.ItemsSource = _filtered;
            SyncComboSelectionFromValue();
        }
        finally
        {
            _updating = false;
        }
    }

    private void SyncComboSelectionFromValue()
    {
        var current = SelectedOption;
        var match = _filtered.FirstOrDefault(o => string.Equals(o.Value, current, StringComparison.Ordinal))
            ?? _filtered.FirstOrDefault(o => string.Equals(o.Display, current, StringComparison.Ordinal));

        _updating = true;
        try
        {
            OptionsComboBox.SelectedItem = match;
        }
        finally
        {
            _updating = false;
        }
    }

    private void FilterBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        RebuildFilteredOptions();
        if (_filtered.Count == 1)
        {
            OptionsComboBox.SelectedIndex = 0;
        }
    }

    private void OptionsComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        if (OptionsComboBox.SelectedItem is FilterableDropdownOption item)
        {
            _updating = true;
            try
            {
                SelectedOption = item.Value;
                SelectedOptionChanged?.Invoke(this, item.Value);
            }
            finally
            {
                _updating = false;
            }
        }
    }
}
