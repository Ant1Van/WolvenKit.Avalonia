using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.Common.Model.Arguments;

namespace WolvenKit.Desktop.Views.Exporters;

/// <summary>
/// Reusable Syncfusion MaterialDark-styled PropertyGrid editor for <see cref="ImportExportArgs"/>
/// used by both <see cref="ExportView"/> and <see cref="ImportView"/>.
/// </summary>
public sealed class ImportExportArgsEditor : UserControl
{
    private readonly StackPanel _categoriesHost;
    private readonly TextBlock _descName;
    private readonly TextBlock _descText;
    private readonly TextBlock _emptyPlaceholder;

    private ImportExportArgs? _currentArgs;
    private bool _showAdvanced;

    public event Action? ValueChanged;

    public ImportExportArgsEditor()
    {
        Background = ResolveBrush("ContentBackground", "#161616");

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Background = Background,
        };

        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        _categoriesHost = new StackPanel { Orientation = Orientation.Vertical };
        _emptyPlaceholder = new TextBlock
        {
            Text = "Select an item to edit its settings",
            Foreground = ResolveBrush("ForegroundColor_Grey1", "#888888"),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 24),
            TextWrapping = TextWrapping.Wrap,
        };

        var contentGrid = new Grid();
        contentGrid.Children.Add(_categoriesHost);
        contentGrid.Children.Add(_emptyPlaceholder);
        scroller.Content = contentGrid;
        Grid.SetRow(scroller, 0);
        root.Children.Add(scroller);

        // Bottom description panel (matches upstream DescriptionPanelVisibility="Visible")
        var descBorder = new Border
        {
            Background = ResolveBrush("ContentBackgroundAlt", "#1A1A1A"),
            BorderBrush = ResolveBrush("ContentBackgroundAlt4", "#363636"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(8, 6),
            MinHeight = 46,
        };

        var descStack = new StackPanel { Spacing = 2 };
        _descName = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        };
        _descText = new TextBlock
        {
            FontSize = 11,
            Foreground = ResolveBrush("ForegroundColor_Grey1", "#AAAAAA"),
            TextWrapping = TextWrapping.Wrap,
        };
        descStack.Children.Add(_descName);
        descStack.Children.Add(_descText);
        descBorder.Child = descStack;
        Grid.SetRow(descBorder, 1);
        root.Children.Add(descBorder);

        Content = root;
    }

    public void SetSelectedObject(ImportExportArgs? args, bool showAdvanced = true)
    {
        _currentArgs = args;
        _showAdvanced = showAdvanced;
        Rebuild();
    }

    private void Rebuild()
    {
        _categoriesHost.Children.Clear();
        _descName.Text = string.Empty;
        _descText.Text = string.Empty;

        if (_currentArgs is null)
        {
            _emptyPlaceholder.IsVisible = true;
            return;
        }

        _emptyPlaceholder.IsVisible = false;
        _descName.Text = _currentArgs.GetType().Name;
        _descText.Text = _currentArgs.ToString();

        var props = _currentArgs.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .Where(p => p.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false })
            .Where(p => p.Name is not ("Changed" or "Changing" or "ThrownExceptions"))
            .ToList();

        var grouped = props
            .GroupBy(p => p.GetCustomAttribute<CategoryAttribute>()?.Category ?? "Misc")
            .ToList();

        foreach (var group in grouped)
        {
            var body = new StackPanel { Orientation = Orientation.Vertical };
            var header = BuildCategoryHeader(group.Key, body);
            _categoriesHost.Children.Add(header);
            _categoriesHost.Children.Add(body);

            foreach (var prop in group)
            {
                var displayName = prop.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? prop.Name;
                var description = prop.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;
                body.Children.Add(BuildPropertyRow(_currentArgs, prop, displayName, description));
            }
        }
    }

    private Border BuildCategoryHeader(string title, StackPanel body)
    {
        var chevron = new TextBlock
        {
            Text = "▾",
            Foreground = ResolveBrush("WolvenKitRed", "#DF2935"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };

        var label = new TextBlock
        {
            Text = title,
            Foreground = ResolveBrush("WolvenKitRed", "#DF2935"),
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(chevron);
        panel.Children.Add(label);

        var border = new Border { Child = panel };
        border.Classes.Add("wk-prop-category-header");
        border.PointerPressed += (_, _) =>
        {
            body.IsVisible = !body.IsVisible;
            chevron.Text = body.IsVisible ? "▾" : "▸";
        };
        return border;
    }

    private Border BuildPropertyRow(ImportExportArgs target, PropertyInfo prop, string displayName, string description)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("130,1,*") };

        var nameText = new TextBlock
        {
            Text = displayName,
            FontSize = 12,
            Foreground = ResolveBrush("ForegroundColor", "#EBEBEB"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 3, 6, 3),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(nameText, string.IsNullOrEmpty(description) ? displayName : $"{displayName}\n{description}");
        Grid.SetColumn(nameText, 0);
        grid.Children.Add(nameText);

        var sep = new Border { Background = Brush.Parse("#242424") };
        Grid.SetColumn(sep, 1);
        grid.Children.Add(sep);

        var editor = BuildEditorControl(target, prop);
        editor.Margin = new Thickness(6, 2, 6, 2);
        editor.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(editor, 2);
        grid.Children.Add(editor);

        var row = new Border { Child = grid };
        row.Classes.Add("wk-prop-row");
        row.PointerPressed += (_, _) =>
        {
            _descName.Text = displayName;
            _descText.Text = string.IsNullOrEmpty(description) ? prop.PropertyType.Name : description;
        };
        return row;
    }

    private Control BuildEditorControl(ImportExportArgs target, PropertyInfo prop)
    {
        var type = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
        var canWrite = prop.CanWrite && prop.SetMethod?.IsPublic == true;
        object? value;
        try
        {
            value = prop.GetValue(target);
        }
        catch
        {
            value = null;
        }

        if (type == typeof(bool))
        {
            var cb = new CheckBox
            {
                IsChecked = value is true,
                IsEnabled = canWrite,
                MinHeight = 20,
                Padding = new Thickness(0),
            };
            cb.IsCheckedChanged += (_, _) =>
            {
                if (!canWrite)
                {
                    return;
                }

                prop.SetValue(target, cb.IsChecked == true);
                ValueChanged?.Invoke();
            };
            return cb;
        }

        if (type.IsEnum)
        {
            var values = Enum.GetValues(type).Cast<object>().ToList();
            var combo = new ComboBox
            {
                ItemsSource = values,
                SelectedItem = value,
                IsEnabled = canWrite,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 24,
                Padding = new Thickness(6, 2),
                FontSize = 12,
            };
            combo.SelectionChanged += (_, _) =>
            {
                if (!canWrite || combo.SelectedItem is null)
                {
                    return;
                }

                prop.SetValue(target, combo.SelectedItem);
                ValueChanged?.Invoke();
            };
            return combo;
        }

        if (type == typeof(string) || type == typeof(int) || type == typeof(uint) || type == typeof(long) ||
            type == typeof(ulong) || type == typeof(float) || type == typeof(double) || type == typeof(byte))
        {
            var tb = new TextBox
            {
                Text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
                IsReadOnly = !canWrite,
                MinHeight = 22,
                Padding = new Thickness(6, 2),
                FontSize = 12,
                Background = canWrite
                    ? ResolveBrush("ContentBackgroundAlt2", "#1F1F1F")
                    : ResolveBrush("ContentBackgroundAlt", "#1A1A1A"),
            };

            void Commit()
            {
                if (!canWrite)
                {
                    return;
                }

                try
                {
                    var text = tb.Text ?? string.Empty;
                    object? parsed = type == typeof(string)
                        ? text
                        : Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
                    prop.SetValue(target, parsed);
                    ValueChanged?.Invoke();
                }
                catch
                {
                    tb.Text = Convert.ToString(prop.GetValue(target), CultureInfo.InvariantCulture) ?? string.Empty;
                }
            }

            tb.LostFocus += (_, _) => Commit();
            tb.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    Commit();
                }
            };
            return tb;
        }

        // Read-only summary for complex collections/reference properties
        var summary = value switch
        {
            System.Collections.ICollection col => $"({col.Count} items)",
            null => "(none)",
            _ => value.ToString() ?? string.Empty,
        };

        return new TextBlock
        {
            Text = summary,
            FontSize = 12,
            Foreground = ResolveBrush("ForegroundColor_Grey1", "#999999"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }

    private static IBrush ResolveBrush(string key, string fallbackHex)
    {
        if (Avalonia.Application.Current?.TryFindResource(key, out var res) == true && res is IBrush brush)
        {
            return brush;
        }

        return Brush.Parse(fallbackHex);
    }
}
