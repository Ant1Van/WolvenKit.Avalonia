using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Scripting;
using WolvenKit.Common.Model.Arguments;

namespace WolvenKit.Desktop.Views.Exporters;

/// <summary>
/// Reusable Syncfusion MaterialDark-styled PropertyGrid editor supporting <see cref="ImportExportArgs"/>,
/// nested wrapper objects (<see cref="App.Helpers.ImportArgsWrapper"/>, <see cref="App.Helpers.ExportArgsWrapper"/>),
/// <see cref="ScriptSettingsDictionary"/>, and annotated view-model objects such as <see cref="App.Models.LaunchProfile"/>.
/// </summary>
public sealed class ImportExportArgsEditor : UserControl
{
    private readonly StackPanel _categoriesHost;
    private readonly TextBlock _descName;
    private readonly TextBlock _descText;
    private readonly TextBlock _emptyPlaceholder;

    private object? _currentObject;
    private HashSet<string>? _hiddenDisplayNames;
    private HashSet<string>? _collectionPropertyNames;
    private Func<object, string, Task>? _collectionEditorCallback;
    private Dictionary<string, Func<string?, Task<string?>>>? _customFieldPickers;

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
        _ = showAdvanced;
        SetObject(args);
    }

    public void SetObject(
        object? target,
        HashSet<string>? hiddenDisplayNames = null,
        HashSet<string>? collectionPropertyNames = null,
        Func<object, string, Task>? collectionEditorCallback = null,
        Dictionary<string, Func<string?, Task<string?>>>? customFieldPickers = null)
    {
        _currentObject = target;
        _hiddenDisplayNames = hiddenDisplayNames;
        _collectionPropertyNames = collectionPropertyNames;
        _collectionEditorCallback = collectionEditorCallback;
        _customFieldPickers = customFieldPickers;
        Rebuild();
    }

    public void Refresh() => Rebuild();

    private void Rebuild()
    {
        _categoriesHost.Children.Clear();
        _descName.Text = string.Empty;
        _descText.Text = string.Empty;

        if (_currentObject is null)
        {
            _emptyPlaceholder.IsVisible = true;
            return;
        }

        _emptyPlaceholder.IsVisible = false;
        _descName.Text = _currentObject.GetType().Name;
        _descText.Text = _currentObject.ToString() ?? string.Empty;

        if (_currentObject is ScriptSettingsDictionary scriptSettings)
        {
            BuildScriptSettingsSection("Settings", scriptSettings);
            return;
        }

        var topProps = GetEditableProperties(_currentObject);
        var nestedArgsProps = topProps
            .Where(p => typeof(ImportExportArgs).IsAssignableFrom(p.PropertyType))
            .ToList();

        // Wrapper objects (ImportArgsWrapper / ExportArgsWrapper): render each non-null nested ImportExportArgs as a section
        if (nestedArgsProps.Count > 0 && nestedArgsProps.Count == topProps.Count)
        {
            var anyRendered = false;
            foreach (var wrapperProp in nestedArgsProps)
            {
                var nestedValue = SafeGetValue(_currentObject, wrapperProp);
                if (nestedValue is null)
                {
                    continue;
                }

                anyRendered = true;
                var sectionName = GetDisplayName(wrapperProp);
                BuildObjectSections(nestedValue, sectionPrefix: sectionName);
            }

            if (!anyRendered)
            {
                _emptyPlaceholder.IsVisible = true;
            }
            return;
        }

        BuildObjectSections(_currentObject, sectionPrefix: null);
    }

    private void BuildScriptSettingsSection(string title, ScriptSettingsDictionary dict)
    {
        var body = new StackPanel { Orientation = Orientation.Vertical };
        _categoriesHost.Children.Add(BuildCategoryHeader(title, body));
        _categoriesHost.Children.Add(body);

        foreach (var key in dict.Keys.ToList())
        {
            var val = dict[key];
            if (val is ScriptSettingsDictionary nested)
            {
                BuildScriptSettingsSection($"{title} / {key}", nested);
                continue;
            }

            body.Children.Add(BuildDictionaryRow(dict, key));
        }
    }

    private Border BuildDictionaryRow(ScriptSettingsDictionary dict, string key)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("180,1,*") };

        var nameText = new TextBlock
        {
            Text = key,
            FontSize = 12,
            Foreground = ResolveBrush("ForegroundColor", "#EBEBEB"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 3, 6, 3),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(nameText, 0);
        grid.Children.Add(nameText);

        var sep = new Border { Background = Brush.Parse("#242424") };
        Grid.SetColumn(sep, 1);
        grid.Children.Add(sep);

        var val = dict[key];
        Control editor;

        if (val is bool b)
        {
            var cb = new CheckBox { IsChecked = b, MinHeight = 20, Padding = new Thickness(0) };
            cb.IsCheckedChanged += (_, _) =>
            {
                dict[key] = cb.IsChecked == true;
                ValueChanged?.Invoke();
            };
            editor = cb;
        }
        else if (val is IList list)
        {
            var tb = new TextBox
            {
                Text = string.Join(", ", list.Cast<object?>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture) ?? string.Empty)),
                MinHeight = 22,
                Padding = new Thickness(6, 2),
                FontSize = 12,
                Background = ResolveBrush("ContentBackgroundAlt2", "#1F1F1F"),
            };
            var elemType = list.Count > 0 ? list[0]?.GetType() ?? typeof(string) : typeof(string);
            void CommitList()
            {
                var parts = (tb.Text ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var updated = new List<object?>();
                foreach (var p in parts)
                {
                    try
                    {
                        updated.Add(elemType == typeof(string) ? p : Convert.ChangeType(p, elemType, CultureInfo.InvariantCulture));
                    }
                    catch
                    {
                        updated.Add(p);
                    }
                }

                dict[key] = updated;
                ValueChanged?.Invoke();
            }
            tb.LostFocus += (_, _) => CommitList();
            editor = tb;
        }
        else
        {
            var originalType = val?.GetType() ?? typeof(string);
            var tb = new TextBox
            {
                Text = Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty,
                MinHeight = 22,
                Padding = new Thickness(6, 2),
                FontSize = 12,
                Background = ResolveBrush("ContentBackgroundAlt2", "#1F1F1F"),
            };
            void CommitScalar()
            {
                var text = tb.Text ?? string.Empty;
                try
                {
                    object? parsed = originalType == typeof(string)
                        ? text
                        : originalType == typeof(BigInteger)
                            ? BigInteger.Parse(text, CultureInfo.InvariantCulture)
                            : Convert.ChangeType(text, originalType, CultureInfo.InvariantCulture);
                    dict[key] = parsed;
                    ValueChanged?.Invoke();
                }
                catch
                {
                    tb.Text = Convert.ToString(dict[key], CultureInfo.InvariantCulture) ?? string.Empty;
                }
            }
            tb.LostFocus += (_, _) => CommitScalar();
            tb.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    CommitScalar();
                }
            };
            editor = tb;
        }

        editor.Margin = new Thickness(6, 2, 6, 2);
        editor.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(editor, 2);
        grid.Children.Add(editor);

        var row = new Border { Child = grid };
        row.Classes.Add("wk-prop-row");
        row.PointerPressed += (_, _) =>
        {
            _descName.Text = key;
            _descText.Text = val?.GetType().Name ?? "object";
        };
        return row;
    }

    private void BuildObjectSections(object target, string? sectionPrefix)
    {
        var props = GetEditableProperties(target);
        var grouped = props
            .GroupBy(GetCategoryName)
            .ToList();

        foreach (var group in grouped)
        {
            var headerTitle = string.IsNullOrEmpty(sectionPrefix)
                ? group.Key
                : group.Key == "Misc"
                    ? sectionPrefix
                    : $"{sectionPrefix} — {group.Key}";

            var body = new StackPanel { Orientation = Orientation.Vertical };
            var addedRows = 0;

            foreach (var prop in group)
            {
                var displayName = GetDisplayName(prop);
                if (_hiddenDisplayNames is not null &&
                    (_hiddenDisplayNames.Contains(displayName) || _hiddenDisplayNames.Contains(prop.Name)))
                {
                    continue;
                }

                var description = GetDescription(prop);
                body.Children.Add(BuildPropertyRow(target, prop, displayName, description));
                addedRows++;
            }

            if (addedRows > 0)
            {
                _categoriesHost.Children.Add(BuildCategoryHeader(headerTitle, body));
                _categoriesHost.Children.Add(body);
            }
        }
    }

    private static List<PropertyInfo> GetEditableProperties(object target) =>
        target.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .Where(p => p.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false })
            .Where(p => p.GetCustomAttribute<DisplayAttribute>()?.GetAutoGenerateField() != false)
            .Where(p => p.Name is not ("Changed" or "Changing" or "ThrownExceptions"))
            .ToList();

    private static string GetCategoryName(PropertyInfo prop)
    {
        var display = prop.GetCustomAttribute<DisplayAttribute>();
        if (!string.IsNullOrWhiteSpace(display?.GroupName))
        {
            return display.GroupName;
        }

        return prop.GetCustomAttribute<CategoryAttribute>()?.Category ?? "Misc";
    }

    private static string GetDisplayName(PropertyInfo prop)
    {
        var display = prop.GetCustomAttribute<DisplayAttribute>();
        if (!string.IsNullOrWhiteSpace(display?.Name))
        {
            return display.Name;
        }

        return prop.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? prop.Name;
    }

    private static string GetDescription(PropertyInfo prop)
    {
        var display = prop.GetCustomAttribute<DisplayAttribute>();
        if (!string.IsNullOrWhiteSpace(display?.Description))
        {
            return display.Description;
        }

        return prop.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;
    }

    private static object? SafeGetValue(object target, PropertyInfo prop)
    {
        try
        {
            return prop.GetValue(target);
        }
        catch
        {
            return null;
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

    private Border BuildPropertyRow(object target, PropertyInfo prop, string displayName, string description)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("160,1,*") };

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

    private Control BuildEditorControl(object target, PropertyInfo prop)
    {
        var type = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
        var canWrite = prop.CanWrite && prop.SetMethod?.IsPublic == true;
        var value = SafeGetValue(target, prop);

        // Custom interactive field picker (e.g., LaunchProfile.LoadSaveName -> SaveGameSelectionDialog)
        if (_customFieldPickers is not null && _customFieldPickers.TryGetValue(prop.Name, out var fieldPicker))
        {
            var container = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var tb = new TextBox
            {
                Text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
                IsReadOnly = !canWrite,
                MinHeight = 22,
                Padding = new Thickness(6, 2),
                FontSize = 12,
                Background = ResolveBrush("ContentBackgroundAlt2", "#1F1F1F"),
            };
            tb.LostFocus += (_, _) =>
            {
                if (canWrite)
                {
                    prop.SetValue(target, tb.Text);
                    ValueChanged?.Invoke();
                }
            };
            Grid.SetColumn(tb, 0);
            container.Children.Add(tb);

            var browseBtn = new Button
            {
                Content = "...",
                MinWidth = 28,
                Height = 24,
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(6, 0),
            };
            browseBtn.Classes.Add("wk-surface");
            browseBtn.Click += async (_, _) =>
            {
                var picked = await fieldPicker(tb.Text);
                if (picked is not null)
                {
                    tb.Text = picked;
                    if (canWrite)
                    {
                        prop.SetValue(target, picked);
                    }
                    ValueChanged?.Invoke();
                }
            };
            Grid.SetColumn(browseBtn, 1);
            container.Children.Add(browseBtn);
            return container;
        }

        // Interactive collection editor (e.g. MeshExportArgs.Rig/MultiMeshMeshes/MultiMeshRigs, OpusExportArgs.SelectedForExport)
        if (_collectionEditorCallback is not null &&
            _collectionPropertyNames is not null &&
            _collectionPropertyNames.Contains(prop.Name))
        {
            var container = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var summaryText = new TextBlock
            {
                Text = FormatCollectionSummary(value),
                FontSize = 12,
                Foreground = ResolveBrush("ForegroundColor_Grey1", "#AAAAAA"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(summaryText, 0);
            container.Children.Add(summaryText);

            var editBtn = new Button
            {
                Content = "...",
                MinWidth = 28,
                Height = 24,
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(6, 0),
            };
            editBtn.Classes.Add("wk-surface");
            ToolTip.SetTip(editBtn, "Edit collection items");
            editBtn.Click += async (_, _) =>
            {
                await _collectionEditorCallback(target, prop.Name);
                summaryText.Text = FormatCollectionSummary(SafeGetValue(target, prop));
                ValueChanged?.Invoke();
            };
            Grid.SetColumn(editBtn, 1);
            container.Children.Add(editBtn);
            return container;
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
            var isNullable = Nullable.GetUnderlyingType(prop.PropertyType) is not null;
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
                        : isNullable && string.IsNullOrWhiteSpace(text)
                            ? null
                            : Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
                    prop.SetValue(target, parsed);
                    ValueChanged?.Invoke();
                }
                catch
                {
                    tb.Text = Convert.ToString(SafeGetValue(target, prop), CultureInfo.InvariantCulture) ?? string.Empty;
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

        return new TextBlock
        {
            Text = FormatCollectionSummary(value),
            FontSize = 12,
            Foreground = ResolveBrush("ForegroundColor_Grey1", "#999999"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }

    private static string FormatCollectionSummary(object? value) => value switch
    {
        ICollection col => $"({col.Count} items)",
        null => "(none)",
        _ => value.ToString() ?? string.Empty,
    };

    private static IBrush ResolveBrush(string key, string fallbackHex)
    {
        if (Avalonia.Application.Current?.TryFindResource(key, out var res) == true && res is IBrush brush)
        {
            return brush;
        }

        return Brush.Parse(fallbackHex);
    }
}
