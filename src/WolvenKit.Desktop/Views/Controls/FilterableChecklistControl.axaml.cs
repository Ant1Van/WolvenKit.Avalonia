using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace WolvenKit.Desktop.Views.Controls;

public partial class FilterableChecklistControl : UserControl
{
    public static readonly StyledProperty<Dictionary<string, bool>?> OptionsProperty =
        AvaloniaProperty.Register<FilterableChecklistControl, Dictionary<string, bool>?>(nameof(Options));

    public static readonly StyledProperty<string> FilterTextProperty =
        AvaloniaProperty.Register<FilterableChecklistControl, string>(nameof(FilterText), string.Empty);

    private readonly Dictionary<string, bool> _state = new(StringComparer.Ordinal);
    private bool _rebuilding;

    public FilterableChecklistControl()
    {
        InitializeComponent();
    }

    public event EventHandler<List<string>>? SelectionChanged;

    public Dictionary<string, bool>? Options
    {
        get => GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public string FilterText
    {
        get => GetValue(FilterTextProperty);
        set => SetValue(FilterTextProperty, value);
    }

    public List<string> SelectedOptions =>
        _state.Where(kvp => kvp.Value).Select(kvp => kvp.Key).ToList();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == OptionsProperty)
        {
            _state.Clear();
            if (Options is not null)
            {
                foreach (var kvp in Options)
                {
                    _state[kvp.Key] = kvp.Value;
                }
            }

            RebuildList();
        }
        else if (change.Property == FilterTextProperty)
        {
            if (FilterBox.Text != FilterText)
            {
                FilterBox.Text = FilterText;
            }

            RebuildList();
        }
    }

    private void RebuildList()
    {
        _rebuilding = true;
        try
        {
            ItemsHost.Children.Clear();
            var filter = (FilterBox.Text ?? string.Empty).Trim();

            foreach (var kvp in _state)
            {
                if (!string.IsNullOrEmpty(filter)
                    && !kvp.Key.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var key = kvp.Key;
                var cb = new CheckBox
                {
                    Content = key,
                    IsChecked = kvp.Value,
                    Margin = new Thickness(2, 1),
                };
                cb.IsCheckedChanged += (_, _) =>
                {
                    if (_rebuilding)
                    {
                        return;
                    }

                    var isChecked = cb.IsChecked == true;
                    _state[key] = isChecked;
                    if (Options is not null && Options.ContainsKey(key))
                    {
                        Options[key] = isChecked;
                    }

                    SelectionChanged?.Invoke(this, SelectedOptions);
                };

                ItemsHost.Children.Add(cb);
            }
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private void FilterBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        FilterText = FilterBox.Text ?? string.Empty;
        RebuildList();
    }

    private void SelectAllButton_OnClick(object? sender, RoutedEventArgs e)
    {
        SetVisibleChecked(true);
    }

    private void SelectNoneButton_OnClick(object? sender, RoutedEventArgs e)
    {
        SetVisibleChecked(false);
    }

    private void SetVisibleChecked(bool isChecked)
    {
        var filter = (FilterBox.Text ?? string.Empty).Trim();
        foreach (var key in _state.Keys.ToList())
        {
            if (!string.IsNullOrEmpty(filter)
                && !key.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _state[key] = isChecked;
            if (Options is not null && Options.ContainsKey(key))
            {
                Options[key] = isChecked;
            }
        }

        RebuildList();
        SelectionChanged?.Invoke(this, SelectedOptions);
    }
}
