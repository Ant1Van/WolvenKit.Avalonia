using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Interaction;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public static class UtilityModalDialogs
{
    public static Window CreateDropdownDialog(
        IReadOnlyList<string> options,
        string? title,
        string? text,
        bool showInputBar,
        string? buttonText)
    {
        var window = new Window
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Select Option" : title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var combo = new ComboBox
        {
            ItemsSource = options,
            SelectedIndex = options.Count > 0 ? 0 : -1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var inputBox = new TextBox
        {
            IsVisible = showInputBar,
            PlaceholderText = "Or type custom value...",
        };

        var okBtn = new Button
        {
            Content = string.IsNullOrWhiteSpace(buttonText) ? "OK" : buttonText,
            MinWidth = 84,
            IsDefault = true,
        };
        okBtn.Classes.Add("wk-accent");

        var cancelBtn = new Button
        {
            Content = "Cancel",
            MinWidth = 84,
            IsCancel = true,
        };
        cancelBtn.Classes.Add("wk-surface");

        okBtn.Click += (_, _) =>
        {
            var value = showInputBar && !string.IsNullOrWhiteSpace(inputBox.Text)
                ? inputBox.Text
                : combo.SelectedItem?.ToString() ?? string.Empty;
            window.Close(value);
        };
        cancelBtn.Click += (_, _) => window.Close(string.Empty);

        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(20) };
        if (!string.IsNullOrWhiteSpace(text))
        {
            stack.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        }

        stack.Children.Add(combo);
        stack.Children.Add(inputBox);
        stack.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { okBtn, cancelBtn },
        });

        window.Content = stack;
        return window;
    }

    public static Window CreateCopyableDictionaryDialog(ShowDictAsCopyableListDialogOptions options)
    {
        var window = new Window
        {
            Title = string.IsNullOrWhiteSpace(options.Title) ? "Results" : options.Title,
            Width = 640,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var sb = new StringBuilder();
        foreach (var (key, values) in options.ValueDictionary)
        {
            sb.AppendLine(key);
            foreach (var v in values)
            {
                sb.AppendLine($"  {v}");
            }

            sb.AppendLine();
        }

        var fullText = sb.ToString().TrimEnd();

        var editor = new TextBox
        {
            Text = fullText,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("JetBrains Mono, Menlo, Consolas, monospace"),
        };

        var copyBtn = new Button { Content = "Copy All", MinWidth = 96 };
        copyBtn.Classes.Add("wk-accent");
        copyBtn.Click += (_, _) => Interactions.SetClipboardText(fullText);

        var closeBtn = new Button { Content = "Close", MinWidth = 84, IsCancel = true, IsDefault = true };
        closeBtn.Classes.Add("wk-surface");
        closeBtn.Click += (_, _) => window.Close(true);

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(20),
            RowSpacing = 12,
        };

        if (!string.IsNullOrWhiteSpace(options.Text))
        {
            var desc = new TextBlock { Text = options.Text, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(desc, 0);
            grid.Children.Add(desc);
        }

        Grid.SetRow(editor, 1);
        grid.Children.Add(editor);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { copyBtn, closeBtn },
        };
        Grid.SetRow(buttons, 2);
        grid.Children.Add(buttons);

        window.Content = grid;
        return window;
    }

    public static Window CreateChecklistDialog(ChecklistDialogOptions options)
    {
        var vm = new ShowChecklistDialogViewModel(options);
        var window = new Window
        {
            Title = string.IsNullOrWhiteSpace(options.Title) ? "Select Items" : options.Title,
            Width = 520,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var checkBoxes = new List<(string Key, CheckBox Box)>();
        var listPanel = new StackPanel { Spacing = 4 };
        foreach (var (key, isChecked) in options.ChecklistOptions)
        {
            var cb = new CheckBox { Content = key, IsChecked = isChecked };
            checkBoxes.Add((key, cb));
            listPanel.Children.Add(cb);
        }

        var filterBox = new TextBox
        {
            PlaceholderText = "Filter...",
            Text = options.FilterDefaultValue,
        };
        filterBox.TextChanged += (_, _) =>
        {
            var q = filterBox.Text?.Trim() ?? string.Empty;
            foreach (var (key, cb) in checkBoxes)
            {
                cb.IsVisible = string.IsNullOrEmpty(q) || key.Contains(q, StringComparison.OrdinalIgnoreCase);
            }
        };

        var inputBox = new TextBox
        {
            IsVisible = options.ShowInputField,
            PlaceholderText = options.InputFieldLabel,
            Text = options.InputFieldDefaultValue,
        };

        var okBtn = new Button { Content = "OK", MinWidth = 84, IsDefault = true };
        okBtn.Classes.Add("wk-accent");
        okBtn.Click += (_, _) =>
        {
            vm.SelectedOptions = checkBoxes.Where(x => x.Box.IsChecked == true).Select(x => x.Key).ToList();
            vm.InputFieldText = inputBox.Text ?? string.Empty;
            vm.FilterText = filterBox.Text ?? string.Empty;
            window.Close(vm);
        };

        var cancelBtn = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true };
        cancelBtn.Classes.Add("wk-surface");
        cancelBtn.Click += (_, _) => window.Close((ShowChecklistDialogViewModel?)null);

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
            Margin = new Thickness(20),
            RowSpacing = 10,
        };

        if (!string.IsNullOrWhiteSpace(options.Text))
        {
            var desc = new TextBlock { Text = options.Text, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(desc, 0);
            grid.Children.Add(desc);
        }

        Grid.SetRow(filterBox, 1);
        grid.Children.Add(filterBox);

        var scroller = new ScrollViewer { Content = listPanel };
        Grid.SetRow(scroller, 2);
        grid.Children.Add(scroller);

        Grid.SetRow(inputBox, 3);
        grid.Children.Add(inputBox);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { okBtn, cancelBtn },
        };
        Grid.SetRow(buttons, 4);
        grid.Children.Add(buttons);

        window.Content = grid;
        return window;
    }
}
