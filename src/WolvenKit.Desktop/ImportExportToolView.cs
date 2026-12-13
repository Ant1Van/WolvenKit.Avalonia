using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Tools;

namespace WolvenKit.Desktop;

/// <summary>
/// Minimal Avalonia panel bound directly to upstream-ported ExportViewModel / ImportViewModel.
/// </summary>
public sealed class ImportExportToolView : UserControl
{
    private AbstractImportExportViewModel? vm;
    private Action<string>? onStatus;
    private Action<string>? onError;
    private Action? onProjectChanged;

    private readonly Button refreshBtn;
    private readonly Button selectAllBtn;
    private readonly Button deselectAllBtn;
    private readonly Button processSelectedBtn;
    private readonly Button processAllBtn;
    private readonly Button copyTemplateBtn;
    private readonly Button pasteTemplateBtn;
    private readonly Button importSettingsBtn;
    private readonly Button defaultSettingsBtn;
    private readonly TextBlock statusText;
    private readonly ListBox itemsList;
    private readonly StackPanel propertiesHost;

    public ImportExportToolView()
    {
        refreshBtn = new Button { Content = "Refresh" };
        selectAllBtn = new Button { Content = "Select All" };
        deselectAllBtn = new Button { Content = "Clear Selection" };
        processSelectedBtn = new Button { Content = "Process Selected", Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White };
        processAllBtn = new Button { Content = "Process All" };
        copyTemplateBtn = new Button { Content = "Copy Settings" };
        pasteTemplateBtn = new Button { Content = "Paste Settings" };
        importSettingsBtn = new Button { Content = "Import Settings" };
        defaultSettingsBtn = new Button { Content = "Default Settings", IsVisible = false };
        statusText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };

        itemsList = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<ImportExportItemViewModel>((item, _) =>
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(2) };
                var check = new CheckBox { IsChecked = item?.IsChecked ?? false, VerticalAlignment = VerticalAlignment.Center };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (item is not null)
                    {
                        item.IsChecked = check.IsChecked == true;
                        UpdateActionButtons();
                    }
                };
                var name = new TextBlock
                {
                    Text = item?.Name ?? "",
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(6, 0, 8, 0)
                };
                var kind = new TextBlock
                {
                    Text = item?.Properties?.GetType().Name ?? "",
                    FontSize = 11,
                    Foreground = Brush.Parse("#AEB5C0"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(name, 1);
                Grid.SetColumn(kind, 2);
                row.Children.Add(check);
                row.Children.Add(name);
                row.Children.Add(kind);
                return row;
            })
        };

        propertiesHost = new StackPanel { Spacing = 8, Margin = new Thickness(8) };

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var btn in new[]
        {
            refreshBtn, selectAllBtn, deselectAllBtn, processSelectedBtn, processAllBtn,
            copyTemplateBtn, pasteTemplateBtn, importSettingsBtn, defaultSettingsBtn
        })
        {
            btn.Margin = new Thickness(0, 0, 6, 4);
            toolbar.Children.Add(btn);
        }

        var propsScroll = new ScrollViewer { Content = propertiesHost };
        var split = new Grid { RowDefinitions = new RowDefinitions("*,6,*") };
        Grid.SetRow(itemsList, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brush.Parse("#3B3E45") };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(propsScroll, 2);
        split.Children.Add(itemsList);
        split.Children.Add(splitter);
        split.Children.Add(propsScroll);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(10) };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(split, 1);
        Grid.SetRow(statusText, 2);
        statusText.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(toolbar);
        root.Children.Add(split);
        root.Children.Add(statusText);

        Content = root;

        refreshBtn.Click += async (_, _) => await RefreshAsync();
        selectAllBtn.Click += (_, _) => SetAllChecked(true);
        deselectAllBtn.Click += (_, _) => SetAllChecked(false);
        processSelectedBtn.Click += async (_, _) => await ProcessAsync(all: false);
        processAllBtn.Click += async (_, _) => await ProcessAsync(all: true);
        copyTemplateBtn.Click += (_, _) =>
        {
            if (vm?.CopyArgumentsTemplateToCommand.CanExecute(null) == true)
            {
                vm.CopyArgumentsTemplateToCommand.Execute(null);
                onStatus?.Invoke("Copied settings template from selected item.");
            }
        };
        pasteTemplateBtn.Click += (_, _) =>
        {
            if (vm?.PasteArgumentsTemplateToCommand.CanExecute(null) == true)
            {
                vm.PasteArgumentsTemplateToCommand.Execute(null);
                RebuildPropertiesEditor();
            }
        };
        importSettingsBtn.Click += (_, _) =>
        {
            if (vm is ExportViewModel evm && evm.ImportSettingsCommand.CanExecute(null))
                evm.ImportSettingsCommand.Execute(null);
            else if (vm is ImportViewModel ivm && ivm.ImportSettingsCommand.CanExecute(null))
                ivm.ImportSettingsCommand.Execute(null);
            RebuildPropertiesEditor();
        };
        defaultSettingsBtn.Click += (_, _) =>
        {
            if (vm is ImportViewModel ivm && ivm.DefaultSettingsCommand.CanExecute(null))
                ivm.DefaultSettingsCommand.Execute(null);
            RebuildPropertiesEditor();
        };
        itemsList.SelectionChanged += (_, _) =>
        {
            if (vm is not null)
                vm.SelectedObject = itemsList.SelectedItem as ImportExportItemViewModel;
            RebuildPropertiesEditor();
            UpdateActionButtons();
        };
        AttachedToVisualTree += async (_, _) => await RefreshAsync();
    }

    public void Connect(AbstractImportExportViewModel viewModel, Action<string> reportStatus, Action<string> reportError, Action projectChanged)
    {
        vm = viewModel;
        onStatus = reportStatus;
        onError = reportError;
        onProjectChanged = projectChanged;
        defaultSettingsBtn.IsVisible = viewModel is ImportViewModel;
        importSettingsBtn.Content = viewModel is ExportViewModel ? "Reset Settings" : "Settings from Game";
        itemsList.ItemsSource = viewModel.Items;
        UpdateActionButtons();
    }

    private async Task RefreshAsync()
    {
        if (vm is null) return;
        try
        {
            await vm.RefreshCommand.ExecuteAsync(null);
            itemsList.ItemsSource = null;
            itemsList.ItemsSource = vm.Items;
            statusText.Text = $"{vm.Items.Count} item(s) found.";
            RebuildPropertiesEditor();
            UpdateActionButtons();
        }
        catch (Exception ex)
        {
            onError?.Invoke($"Refresh failed: {ex.Message}");
        }
    }

    private void SetAllChecked(bool value)
    {
        if (vm is null) return;
        foreach (var item in vm.Items)
            item.IsChecked = value;
        itemsList.ItemsSource = null;
        itemsList.ItemsSource = vm.Items;
        UpdateActionButtons();
    }

    private async Task ProcessAsync(bool all)
    {
        if (vm is null) return;
        try
        {
            var cmd = all ? vm.ProcessAllCommand : vm.ProcessSelectedCommand;
            if (!cmd.CanExecute(null))
                return;
            statusText.Text = "Processing…";
            await cmd.ExecuteAsync(null);
            onProjectChanged?.Invoke();
            statusText.Text = $"Done ({vm.Items.Count} item(s)).";
        }
        catch (Exception ex)
        {
            onError?.Invoke($"Batch process failed: {ex.Message}");
            statusText.Text = $"Failed: {ex.Message}";
        }
        finally
        {
            UpdateActionButtons();
        }
    }

    private void UpdateActionButtons()
    {
        if (vm is null) return;
        var hasItems = vm.Items.Count > 0;
        var hasChecked = vm.Items.Any(x => x.IsChecked);
        processAllBtn.IsEnabled = hasItems && !vm.IsProcessing;
        processSelectedBtn.IsEnabled = hasChecked && !vm.IsProcessing;
        copyTemplateBtn.IsEnabled = hasChecked && vm.SelectedObject is not null;
        pasteTemplateBtn.IsEnabled = hasChecked;
        importSettingsBtn.IsEnabled = hasChecked;
        defaultSettingsBtn.IsEnabled = hasChecked;
    }

    private void RebuildPropertiesEditor()
    {
        propertiesHost.Children.Clear();
        var item = vm?.SelectedObject;
        if (item?.Properties is not { } args)
        {
            propertiesHost.Children.Add(new TextBlock
            {
                Text = "Select an item above to inspect or edit its export/import settings.",
                Foreground = Brush.Parse("#AEB5C0"),
                FontSize = 12
            });
            return;
        }

        propertiesHost.Children.Add(new TextBlock
        {
            Text = $"{item.Name} — {args.GetType().Name}",
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });

        var props = args.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<BrowsableAttribute>()?.Browsable != false)
            .OrderBy(p => p.Name, StringComparer.Ordinal);

        foreach (var prop in props)
        {
            var propType = prop.PropertyType;
            var labelText = prop.GetCustomAttribute<DisplayAttribute>()?.Name
                ?? prop.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName
                ?? prop.Name;

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), Margin = new Thickness(0, 1) };
            var label = new TextBlock
            {
                Text = labelText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            row.Children.Add(label);

            Control? editor = null;
            var currentVal = prop.GetValue(args);

            if (propType == typeof(bool))
            {
                var cb = new CheckBox { IsChecked = currentVal is true };
                cb.IsCheckedChanged += (_, _) => prop.SetValue(args, cb.IsChecked == true);
                editor = cb;
            }
            else if (propType.IsEnum)
            {
                var values = Enum.GetValues(propType);
                var combo = new ComboBox { ItemsSource = values, SelectedItem = currentVal, MinWidth = 180 };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is not null)
                        prop.SetValue(args, combo.SelectedItem);
                };
                editor = combo;
            }
            else if (propType == typeof(string) || propType == typeof(int) || propType == typeof(uint) || propType == typeof(float) || propType == typeof(double))
            {
                var tb = new TextBox { Text = currentVal?.ToString() ?? "" };
                tb.LostFocus += (_, _) =>
                {
                    try
                    {
                        var text = tb.Text ?? "";
                        if (propType == typeof(string)) prop.SetValue(args, text);
                        else if (propType == typeof(int) && int.TryParse(text, out var iv)) prop.SetValue(args, iv);
                        else if (propType == typeof(uint) && uint.TryParse(text, out var uv)) prop.SetValue(args, uv);
                        else if (propType == typeof(float) && float.TryParse(text, out var fv)) prop.SetValue(args, fv);
                        else if (propType == typeof(double) && double.TryParse(text, out var dv)) prop.SetValue(args, dv);
                    }
                    catch { /* keep previous valid value */ }
                };
                editor = tb;
            }

            if (editor is null)
                continue;

            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);
            propertiesHost.Children.Add(row);
        }
    }
}
