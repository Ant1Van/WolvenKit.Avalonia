using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Splat;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.HomePage.Pages;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.HomePage.Pages;

public partial class SettingsPageView : UserControl
{
    private static readonly HashSet<string> s_filePickerProps = new(StringComparer.Ordinal)
    {
        nameof(ISettingsDto.CP77ExecutablePath),
    };

    private static readonly HashSet<string> s_folderPickerProps = new(StringComparer.Ordinal)
    {
        nameof(ISettingsManager.MaterialRepositoryPath),
        nameof(ISettingsManager.ExtraModDirPath),
        nameof(ISettingsManager.DefaultProjectPath),
    };

    private static readonly IBrush s_redBrush = SolidColorBrush.Parse("#DF2935");
    private static readonly IBrush s_dividerBrush = SolidColorBrush.Parse("#262626");
    private static readonly IBrush s_mutedBrush = SolidColorBrush.Parse("#969696");

    private Border? _selectedRow;

    public SettingsPageView()
    {
        InitializeComponent();

        AttachedToVisualTree += OnAttachedToVisualTree;
        DataContextChanged += (_, _) => RebuildSettingsForm();

        CheckForUpdatesButton.Click += (_, _) =>
        {
            if (DataContext is SettingsPageViewModel vm)
            {
                vm.MainViewModel.CheckForUpdatesCommand.Execute(false);
            }
        };

        SaveCloseButton.Click += (_, _) =>
        {
            if (DataContext is SettingsPageViewModel vm)
            {
                vm.Settings.Save();
                vm.MainViewModel.CloseModalCommand.Execute(null);
            }
        };
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is not SettingsPageViewModel)
        {
            DataContext = Locator.Current.GetService<SettingsPageViewModel>();
        }
        else if (PART_SettingsHost.Children.Count == 0)
        {
            RebuildSettingsForm();
        }
    }

    private void RebuildSettingsForm()
    {
        PART_SettingsHost.Children.Clear();
        _selectedRow = null;

        if (DataContext is not SettingsPageViewModel vm)
        {
            return;
        }

        var settings = vm.Settings;
        var groups = settings.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static p => p.CanRead && p.CanWrite && p.GetCustomAttribute<BrowsableAttribute>()?.Browsable != false)
            .Where(static p => p.GetCustomAttribute<DisplayAttribute>() is not null)
            .Select(p => (Prop: p, Display: p.GetCustomAttribute<DisplayAttribute>()!))
            .GroupBy(static x => string.IsNullOrWhiteSpace(x.Display.GetGroupName()) ? "Misc" : x.Display.GetGroupName()!)
            .OrderBy(static g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var itemsPanel = new StackPanel { Spacing = 0 };
            var isExpanded = true;

            var chevron = new IconBox
            {
                IconPack = IconPackType.Codicons,
                Kind = "ChevronDown",
                Size = 14,
                Foreground = s_redBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var headerTitle = new TextBlock
            {
                Text = group.Key,
                Foreground = s_redBrush,
                FontWeight = FontWeight.SemiBold,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var headerRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { chevron, headerTitle },
            };

            var headerBorder = new Border
            {
                Child = headerRow,
            };
            headerBorder.Classes.Add("wk-prop-category-header");
            headerBorder.PointerPressed += (_, _) =>
            {
                isExpanded = !isExpanded;
                itemsPanel.IsVisible = isExpanded;
                chevron.Kind = isExpanded ? "ChevronDown" : "ChevronRight";
            };

            foreach (var (prop, display) in group.OrderBy(static x => x.Display.GetName() ?? x.Prop.Name, StringComparer.OrdinalIgnoreCase))
            {
                var row = BuildPropertyRow(settings, prop, display);
                if (row is not null)
                {
                    itemsPanel.Children.Add(row);
                }
            }

            if (itemsPanel.Children.Count > 0)
            {
                PART_SettingsHost.Children.Add(headerBorder);
                PART_SettingsHost.Children.Add(itemsPanel);
            }
        }
    }

    private Border? BuildPropertyRow(ISettingsManager settings, PropertyInfo prop, DisplayAttribute display)
    {
        var type = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
        var displayName = display.GetName() ?? prop.Name;
        var description = display.GetDescription();

        Control? editor = prop.Name switch
        {
            nameof(ISettingsDto.ThemeAccentString) => BuildBrushEditor(settings, prop),
            nameof(ISettingsManager.UiScale) => BuildUiScaleEditor(settings, prop),
            _ when type == typeof(bool) => BuildBoolEditor(settings, prop),
            _ when type.IsEnum => BuildEnumEditor(settings, prop, type),
            _ when type == typeof(string) && (s_filePickerProps.Contains(prop.Name) || s_folderPickerProps.Contains(prop.Name))
                => BuildPathEditor(settings, prop, displayName, isFile: s_filePickerProps.Contains(prop.Name)),
            _ when type == typeof(string) => BuildTextEditor(settings, prop),
            _ when type == typeof(int) || type == typeof(uint) || type == typeof(double)
                => BuildNumericEditor(settings, prop, type),
            _ => null
        };

        if (editor is null)
        {
            return null;
        }

        // Syncfusion PropertyGrid 2-column row: PropertyName (WolvenKitSettingsGridLabelWidth = 200..280) | 1px divider | Value editor
        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("280,1,*"),
        };

        var label = new TextBlock
        {
            Text = displayName,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(24, 5, 10, 5),
        };
        if (!string.IsNullOrWhiteSpace(description))
        {
            ToolTip.SetTip(label, description);
        }

        var divider = new Border
        {
            Background = s_dividerBrush,
            Width = 1,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        var editorHost = new Border
        {
            Padding = new Thickness(8, 3, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = editor,
        };

        Grid.SetColumn(label, 0);
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(editorHost, 2);
        rowGrid.Children.Add(label);
        rowGrid.Children.Add(divider);
        rowGrid.Children.Add(editorHost);

        var rowBorder = new Border { Child = rowGrid };
        rowBorder.Classes.Add("wk-prop-row");

        void SelectRow()
        {
            if (_selectedRow is not null && !ReferenceEquals(_selectedRow, rowBorder))
            {
                _selectedRow.Classes.Remove("selected");
            }

            _selectedRow = rowBorder;
            if (!rowBorder.Classes.Contains("selected"))
            {
                rowBorder.Classes.Add("selected");
            }

            PART_DescriptionTitle.Text = displayName;
            PART_DescriptionBody.Text = string.IsNullOrWhiteSpace(description)
                ? $"{prop.Name} ({type.Name})"
                : description;
        }

        rowBorder.PointerPressed += (_, _) => SelectRow();
        rowBorder.GotFocus += (_, _) => SelectRow();
        return rowBorder;
    }

    private static Control BuildBoolEditor(ISettingsManager settings, PropertyInfo prop)
    {
        var cb = new CheckBox
        {
            IsChecked = (bool?)prop.GetValue(settings) == true,
            MinHeight = 22,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        cb.IsCheckedChanged += (_, _) => prop.SetValue(settings, cb.IsChecked == true);
        return cb;
    }

    private static Control BuildEnumEditor(ISettingsManager settings, PropertyInfo prop, Type enumType)
    {
        var combo = new ComboBox
        {
            ItemsSource = Enum.GetValues(enumType),
            SelectedItem = prop.GetValue(settings),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 24,
            FontSize = 12,
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not null)
            {
                prop.SetValue(settings, combo.SelectedItem);
            }
        };
        return combo;
    }

    private static Control BuildTextEditor(ISettingsManager settings, PropertyInfo prop)
    {
        var tb = new TextBox
        {
            Text = prop.GetValue(settings)?.ToString() ?? string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 24,
            FontSize = 12,
        };

        void Commit() => prop.SetValue(settings, tb.Text);

        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
            }
        };
        return tb;
    }

    /// <summary>
    /// Exact 1:1 port of upstream PathEditorView.xaml:
    /// FolderOpened icon button on the left (Column 0) + TextBox on the right (Column 1).
    /// </summary>
    private static Control BuildPathEditor(ISettingsManager settings, PropertyInfo prop, string displayName, bool isFile)
    {
        var tb = new TextBox
        {
            Text = prop.GetValue(settings)?.ToString() ?? string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 24,
            FontSize = 12,
        };

        void Commit() => prop.SetValue(settings, tb.Text);

        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
            }
        };

        var pickBtn = new Button
        {
            Padding = new Thickness(4),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new IconBox
            {
                IconPack = IconPackType.Codicons,
                Kind = "FolderOpened",
                Size = 16,
                Foreground = Brushes.White,
            },
        };
        pickBtn.Classes.Add("wk-surface");
        ToolTip.SetTip(pickBtn, isFile ? "Browse for file..." : "Browse for folder...");
        pickBtn.Click += (_, _) =>
        {
            string? picked;
            if (isFile)
            {
                var filter = OperatingSystem.IsMacOS()
                    ? "Cyberpunk 2077|Cyberpunk2077;*.app;*.exe|All files|*.*"
                    : "Cyberpunk2077.exe|*.exe|All files|*.*";
                var files = Interactions.ShowOpenFileDialog(("Select Cyberpunk 2077 executable", filter, false, null));
                picked = files.FirstOrDefault();
            }
            else
            {
                picked = Interactions.ShowOpenFolderDialog(($"Select {displayName}", tb.Text));
            }

            if (!string.IsNullOrWhiteSpace(picked))
            {
                tb.Text = picked;
                prop.SetValue(settings, picked);
            }
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 4,
        };
        Grid.SetColumn(pickBtn, 0);
        Grid.SetColumn(tb, 1);
        grid.Children.Add(pickBtn);
        grid.Children.Add(tb);
        return grid;
    }

    private static Control BuildNumericEditor(ISettingsManager settings, PropertyInfo prop, Type numericType)
    {
        var tb = new TextBox
        {
            Text = prop.GetValue(settings)?.ToString() ?? "0",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 24,
            FontSize = 12,
        };

        void Commit()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(tb.Text))
                {
                    var converted = Convert.ChangeType(tb.Text.Trim(), numericType, CultureInfo.InvariantCulture);
                    prop.SetValue(settings, converted);
                }
            }
            catch
            {
                tb.Text = prop.GetValue(settings)?.ToString() ?? "0";
            }
        }

        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
            }
        };
        return tb;
    }

    private static Control BuildUiScaleEditor(ISettingsManager settings, PropertyInfo prop)
    {
        var current = Convert.ToInt32(prop.GetValue(settings) ?? 100);
        if (current < 100)
        {
            current = 100;
        }

        var upDown = new NumericUpDown
        {
            Minimum = 100,
            Maximum = 900,
            Increment = 10,
            Value = current,
            FormatString = "0",
            Width = 140,
            MinHeight = 24,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        var suffix = new TextBlock
        {
            Text = "% (100 - 900)",
            Foreground = s_mutedBrush,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };

        upDown.ValueChanged += (_, _) =>
        {
            if (upDown.Value.HasValue)
            {
                var rounded = Math.Clamp((int)Math.Round(upDown.Value.Value), 100, 900);
                prop.SetValue(settings, rounded);
            }
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { upDown, suffix },
        };
    }

    /// <summary>
    /// Exact 1:1 port of upstream PropertyGridEditors.BrushEditor (ColorPickerPalette with #DF2935 default).
    /// </summary>
    private static Control BuildBrushEditor(ISettingsManager settings, PropertyInfo prop)
    {
        var currentColor = settings.GetThemeAccent();

        var picker = new ColorPicker
        {
            Color = currentColor,
            IsAlphaEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var hexText = new TextBlock
        {
            Text = currentColor.ToString(),
            Foreground = s_mutedBrush,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 76,
        };

        var resetBtn = new Button
        {
            Content = "Reset",
            Padding = new Thickness(8, 3),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        };
        resetBtn.Classes.Add("wk-surface");

        picker.ColorChanged += (_, e) =>
        {
            var hex = e.NewColor.ToString();
            hexText.Text = hex;
            prop.SetValue(settings, hex);
        };

        resetBtn.Click += (_, _) =>
        {
            var defaultRed = Color.Parse("#DF2935");
            picker.Color = defaultRed;
            hexText.Text = defaultRed.ToString();
            prop.SetValue(settings, defaultRed.ToString());
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { picker, hexText, resetBtn },
        };
    }
}
