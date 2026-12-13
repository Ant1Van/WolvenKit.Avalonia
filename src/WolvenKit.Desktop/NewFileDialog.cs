using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Common;
using WolvenKit.Common.Model;

namespace WolvenKit.Desktop;

/// <summary>
/// Avalonia dialog matching upstream WolvenKit NewFileView.xaml:
/// category list, filterable RED4 CR2W / TweakDB / ArchiveXL / Scripts file list,
/// filename input, live target path preview, and conflict validation.
/// </summary>
public sealed class NewFileDialog : Avalonia.Controls.Window
{
    private readonly NewFileViewModel vm;
    private readonly ListBox categoryList;
    private readonly TextBox filterBox;
    private readonly ListBox fileList;
    private readonly TextBox nameBox;
    private readonly CheckBox authorCheck;
    private readonly TextBlock fullPathText;
    private readonly TextBlock errorText;
    private readonly Button createButton;
    private AddFileModel[] visibleFiles = [];
    private bool syncingName;

    public string? CreatedFilePath { get; private set; }
    public EWolvenKitFile? CreatedFileType { get; private set; }

    public NewFileDialog(NewFileViewModel viewModel)
    {
        vm = viewModel;
        Title = vm.Title;
        Width = 780;
        Height = 580;
        MinWidth = 620;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush.Parse("#25272C");

        categoryList = new ListBox
        {
            ItemsSource = vm.Categories,
            SelectedItem = vm.SelectedCategory,
            Background = Brush.Parse("#2C2F35"),
            ItemTemplate = new FuncDataTemplate<FileCategoryModel>((cat, _) =>
                new TextBlock
                {
                    Text = cat?.Name ?? "",
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(6, 4)
                })
        };

        filterBox = new TextBox
        {
            PlaceholderText = "Filter by class name or .extension (e.g. mesh, mi, app, ent, yaml)…",
            Margin = new Thickness(0, 0, 0, 8)
        };

        fileList = new ListBox
        {
            Background = Brush.Parse("#2C2F35"),
            ItemTemplate = new FuncDataTemplate<AddFileModel>((file, _) =>
            {
                var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 2) };
                var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                header.Children.Add(new TextBlock
                {
                    Text = file?.Name ?? "",
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brush.Parse("#ECEEF1")
                });
                if (!string.IsNullOrWhiteSpace(file?.Extension))
                {
                    header.Children.Add(new TextBlock
                    {
                        Text = "." + file.Extension,
                        FontFamily = new FontFamily("Menlo, Consolas, monospace"),
                        FontSize = 12,
                        Foreground = Brush.Parse("#7FB4FF"),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                panel.Children.Add(header);
                panel.Children.Add(new TextBlock
                {
                    Text = file?.Description ?? "",
                    FontSize = 12,
                    Foreground = Brush.Parse("#AEB5C0")
                });
                return panel;
            })
        };

        nameBox = new TextBox
        {
            PlaceholderText = "File name (subfolders allowed, e.g. base/my_mod/item.mesh)"
        };

        authorCheck = new CheckBox
        {
            Content = "Use author subfolder for tweaks and scripts",
            IsVisible = false,
            Margin = new Thickness(0, 6, 0, 0)
        };

        fullPathText = new TextBlock
        {
            FontSize = 12,
            Foreground = Brush.Parse("#AEB5C0"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0)
        };

        errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = Brush.Parse("#FF8A93"),
            IsVisible = false,
            Margin = new Thickness(0, 4, 0, 0)
        };

        createButton = new Button
        {
            Content = "Create",
            IsDefault = true,
            IsEnabled = false,
            Background = Brush.Parse("#3C78C7"),
            Foreground = Brushes.White
        };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };

        categoryList.SelectionChanged += (_, _) =>
        {
            if (categoryList.SelectedItem is FileCategoryModel cat)
            {
                vm.SelectedCategory = cat;
                RefreshFileList();
            }
        };

        filterBox.TextChanged += (_, _) => RefreshFileList();

        fileList.SelectionChanged += (_, _) =>
        {
            vm.SelectedFile = fileList.SelectedItem as AddFileModel;
            SyncFromViewModel();
        };

        fileList.DoubleTapped += async (_, _) =>
        {
            if (vm.CanCreate) await CreateAndCloseAsync();
        };

        nameBox.TextChanged += (_, _) =>
        {
            if (syncingName) return;
            vm.FileName = nameBox.Text;
            SyncPathAndValidation();
        };

        authorCheck.IsCheckedChanged += (_, _) =>
        {
            vm.UseAuthorNameAsSubfolder = authorCheck.IsChecked == true;
            SyncPathAndValidation();
        };

        createButton.Click += async (_, _) => await CreateAndCloseAsync();
        cancelButton.Click += (_, _) => Close();

        var rightPane = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(filterBox, 0);
        Grid.SetRow(fileList, 1);
        rightPane.Children.Add(filterBox);
        rightPane.Children.Add(fileList);

        var topGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("210,10,*")
        };
        var leftWrap = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        leftWrap.Children.Add(new TextBlock
        {
            Text = "Categories",
            FontSize = 12,
            Foreground = Brush.Parse("#AEB5C0"),
            Margin = new Thickness(2, 0, 0, 6)
        });
        Grid.SetRow(categoryList, 1);
        leftWrap.Children.Add(categoryList);

        Grid.SetColumn(leftWrap, 0);
        Grid.SetColumn(rightPane, 2);
        topGrid.Children.Add(leftWrap);
        topGrid.Children.Add(rightPane);

        var nameRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(0, 12, 0, 0)
        };
        var nameLabel = new TextBlock
        {
            Text = "Name:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        Grid.SetColumn(nameLabel, 0);
        Grid.SetColumn(nameBox, 1);
        nameRow.Children.Add(nameLabel);
        nameRow.Children.Add(nameBox);

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { cancelButton, createButton }
        };

        var bottomStack = new StackPanel
        {
            Children = { nameRow, authorCheck, fullPathText, errorText, buttonRow }
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(14)
        };
        Grid.SetRow(topGrid, 0);
        Grid.SetRow(bottomStack, 1);
        root.Children.Add(topGrid);
        root.Children.Add(bottomStack);
        Content = root;

        RefreshFileList();
        Opened += (_, _) => filterBox.Focus();
    }

    private void RefreshFileList()
    {
        var query = (filterBox.Text ?? "").Trim();
        var source = vm.SelectedCategory?.Files ?? [];
        visibleFiles = string.IsNullOrEmpty(query)
            ? source.ToArray()
            : source.Where(f =>
                (f.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
                (f.Extension?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
                (f.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)).ToArray();

        fileList.ItemsSource = visibleFiles;
        fileList.SelectedItem = visibleFiles.FirstOrDefault();
    }

    private void SyncFromViewModel()
    {
        syncingName = true;
        try
        {
            nameBox.Text = vm.FileName ?? "";
        }
        finally
        {
            syncingName = false;
        }

        authorCheck.IsVisible = vm.SelectedFile?.Type is EWolvenKitFile.TweakXl or EWolvenKitFile.RedScript;
        SyncPathAndValidation();
    }

    private void SyncPathAndValidation()
    {
        fullPathText.Text = string.IsNullOrWhiteSpace(vm.FullPath) ? "" : $"Target: {vm.FullPath}";
        ToolTip.SetTip(fullPathText, vm.FullPath);
        errorText.Text = vm.WhyNotCreate ?? "";
        errorText.IsVisible = !string.IsNullOrWhiteSpace(vm.WhyNotCreate);
        createButton.IsEnabled = vm.CanCreate;
    }

    private async Task CreateAndCloseAsync()
    {
        if (!vm.CanCreate) return;
        createButton.IsEnabled = false;
        try
        {
            CreatedFileType = vm.SelectedFile?.Type;
            CreatedFilePath = await vm.CreateFileAsync();
            Close();
        }
        catch (Exception error)
        {
            errorText.Text = error.Message;
            errorText.IsVisible = true;
            createButton.IsEnabled = vm.CanCreate;
        }
    }
}
