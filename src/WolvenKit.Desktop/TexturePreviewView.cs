using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Desktop;

/// <summary>
/// Minimal Avalonia texture preview tab bound to RDTTextureViewModel.
/// </summary>
public sealed class TexturePreviewView : UserControl
{
    private RDTTextureViewModel? vm;
    private readonly Image previewImage;
    private readonly TextBlock infoText;
    private readonly Button replaceBtn;
    private readonly Button savePngBtn;

    public TexturePreviewView()
    {
        infoText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };
        replaceBtn = new Button { Content = "Replace Texture…", Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White, IsVisible = false };
        savePngBtn = new Button { Content = "Save PNG…" };

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 8)
        };
        toolbar.Children.Add(replaceBtn);
        toolbar.Children.Add(savePngBtn);
        toolbar.Children.Add(infoText);

        previewImage = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var frame = new Border
        {
            Background = Brush.Parse("#181A1F"),
            BorderBrush = Brush.Parse("#3B3E45"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12),
            Child = previewImage
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(frame, 1);
        root.Children.Add(toolbar);
        root.Children.Add(frame);
        Content = root;

        DataContextChanged += (_, _) => Attach(DataContext as RDTTextureViewModel);
        replaceBtn.Click += async (_, _) => await ReplaceTextureAsync();
        savePngBtn.Click += async (_, _) => await SavePngAsync();
    }

    private void Attach(RDTTextureViewModel? next)
    {
        if (vm is not null)
            vm.PropertyChanged -= OnVmPropertyChanged;
        vm = next;
        if (vm is not null)
        {
            vm.PropertyChanged += OnVmPropertyChanged;
            vm.OnSelected();
            SyncFromVm();
        }
        else
        {
            previewImage.Source = null;
            infoText.Text = "";
            replaceBtn.IsVisible = false;
            savePngBtn.IsEnabled = false;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RDTTextureViewModel.Image) or nameof(RDTTextureViewModel.IsRendered))
            SyncFromVm();
    }

    private void SyncFromVm()
    {
        if (vm is null) return;
        previewImage.Source = vm.Image;
        replaceBtn.IsVisible = vm.CanReplaceTexture;
        savePngBtn.IsEnabled = vm.Image is not null;
        infoText.Text = vm.Width > 0
            ? $"{vm.Width}×{vm.Height} · {vm.FormatName} · Mips: {vm.MipLevels}" + (vm.ArraySize > 1 ? $" · Slices: {vm.ArraySize}" : "")
            : "Texture preview unavailable for this format.";
    }

    private async Task ReplaceTextureAsync()
    {
        if (vm is null || TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage })
            return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Replacement Texture",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Textures") { Patterns = ["*.png", "*.tga", "*.dds", "*.bmp", "*.jpg", "*.jpeg"] }
            ]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await vm.ReplaceFromFileAsync(path);
    }

    private async Task SavePngAsync()
    {
        if (vm?.GetPngBytes() is not { Length: > 0 } pngBytes || TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage })
            return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Texture Preview as PNG",
            SuggestedFileName = Path.GetFileNameWithoutExtension(vm.FilePath) + ".png",
            DefaultExtension = "png",
            FileTypeChoices = [new FilePickerFileType("PNG Image") { Patterns = ["*.png"] }]
        });
        if (file?.TryGetLocalPath() is { } path)
            await File.WriteAllBytesAsync(path, pngBytes);
    }
}

/// <summary>
/// Minimal Avalonia inkTextureAtlas part mapping viewer bound to RDTInkTextureAtlasViewModel.
/// </summary>
public sealed class InkTextureAtlasView : UserControl
{
    private RDTInkTextureAtlasViewModel? vm;
    private readonly ComboBox slotCombo;
    private readonly TextBox filterBox;
    private readonly Button copyRedscriptBtn;
    private readonly Button savePartBtn;
    private readonly TextBlock statusText;
    private readonly Image atlasImage;
    private readonly ListBox partsList;

    public InkTextureAtlasView()
    {
        slotCombo = new ComboBox { MinWidth = 110 };
        filterBox = new TextBox { PlaceholderText = "Filter parts…", MinWidth = 180 };
        copyRedscriptBtn = new Button { Content = "Copy Redscript", IsEnabled = false };
        savePartBtn = new Button { Content = "Save Part PNG…", IsEnabled = false };
        statusText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
        foreach (var ctrl in new Control[] { slotCombo, filterBox, copyRedscriptBtn, savePartBtn, statusText })
        {
            ctrl.Margin = new Thickness(0, 0, 6, 4);
            toolbar.Children.Add(ctrl);
        }

        atlasImage = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var atlasFrame = new Border
        {
            Background = Brush.Parse("#181A1F"),
            BorderBrush = Brush.Parse("#3B3E45"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = atlasImage
        };

        partsList = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel>((part, _) =>
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*"), Margin = new Thickness(2) };
                var thumb = new Border
                {
                    Width = 36,
                    Height = 36,
                    Background = Brush.Parse("#181A1F"),
                    CornerRadius = new CornerRadius(3),
                    Child = new Image { Source = part?.Image, Stretch = Stretch.Uniform }
                };
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                info.Children.Add(new TextBlock { Text = part?.PartName ?? "", FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock
                {
                    Text = part is null ? "" : $"{(int)part.Width}×{(int)part.Height} at ({(int)part.Left}, {(int)part.Top})",
                    FontSize = 11,
                    Foreground = Brush.Parse("#AEB5C0")
                });
                Grid.SetColumn(info, 1);
                row.Children.Add(thumb);
                row.Children.Add(info);
                return row;
            })
        };

        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,280") };
        Grid.SetColumn(atlasFrame, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brush.Parse("#3B3E45") };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(partsList, 2);
        split.Children.Add(atlasFrame);
        split.Children.Add(splitter);
        split.Children.Add(partsList);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(split, 1);
        root.Children.Add(toolbar);
        root.Children.Add(split);
        Content = root;

        DataContextChanged += (_, _) => Attach(DataContext as RDTInkTextureAtlasViewModel);
        slotCombo.SelectionChanged += (_, _) =>
        {
            if (vm is not null && slotCombo.SelectedItem is string label &&
                label.StartsWith("Slot ", StringComparison.Ordinal) &&
                int.TryParse(label["Slot ".Length..], out var slotIndex) &&
                slotIndex != vm.CurrentSlot)
            {
                vm.RenderAtlas(slotIndex);
                SyncFromVm();
            }
        };
        filterBox.TextChanged += (_, _) => ApplyFilter();
        partsList.SelectionChanged += (_, _) =>
        {
            var selected = partsList.SelectedItem as RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel;
            if (vm is not null) vm.SelectedItem = selected;
            copyRedscriptBtn.IsEnabled = selected is not null;
            savePartBtn.IsEnabled = selected?.Image is not null;
        };
        copyRedscriptBtn.Click += async (_, _) =>
        {
            if (partsList.SelectedItem is RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel part &&
                TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(part.RedscriptExample);
                statusText.Text = $"Copied Redscript for {part.PartName}.";
            }
        };
        savePartBtn.Click += async (_, _) =>
        {
            if (partsList.SelectedItem is RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel part &&
                TopLevel.GetTopLevel(this) is { StorageProvider: { } storage })
            {
                var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save Atlas Part as PNG",
                    SuggestedFileName = part.PartName + ".png",
                    DefaultExtension = "png",
                    FileTypeChoices = [new FilePickerFileType("PNG Image") { Patterns = ["*.png"] }]
                });
                if (file?.TryGetLocalPath() is { } path && part.SaveImageToFile(path))
                    statusText.Text = $"Saved {part.PartName}.png";
            }
        };
    }

    private void Attach(RDTInkTextureAtlasViewModel? next)
    {
        vm = next;
        if (vm is null)
        {
            atlasImage.Source = null;
            partsList.ItemsSource = null;
            return;
        }

        var slots = vm.GetUsedSlotNames();
        slotCombo.ItemsSource = slots;
        if (slots.Count > 0)
            slotCombo.SelectedIndex = 0;
        SyncFromVm();
    }

    private void SyncFromVm()
    {
        if (vm is null) return;
        atlasImage.Source = vm.Image;
        ApplyFilter();
        statusText.Text = $"{vm.OverlayItems.Count} part(s)";
    }

    private void ApplyFilter()
    {
        if (vm is null) return;
        var q = filterBox.Text?.Trim();
        partsList.ItemsSource = string.IsNullOrEmpty(q)
            ? vm.OverlayItems
            : vm.OverlayItems.Where(p => p.PartName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
