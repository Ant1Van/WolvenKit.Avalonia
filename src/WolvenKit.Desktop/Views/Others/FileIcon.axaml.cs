using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WolvenKit.Desktop.Views.Others;

public partial class FileIcon : UserControl
{
    public static readonly StyledProperty<string> FullIconProperty =
        AvaloniaProperty.Register<FileIcon, string>(nameof(FullIcon), string.Empty);

    public static readonly StyledProperty<string> IconProperty =
        AvaloniaProperty.Register<FileIcon, string>(nameof(Icon), string.Empty);

    public static readonly StyledProperty<string> TypeProperty =
        AvaloniaProperty.Register<FileIcon, string>(nameof(Type), string.Empty);

    static FileIcon()
    {
        IconProperty.Changed.AddClassHandler<FileIcon>((x, _) => x.SyncFullIconAndVisual());
        TypeProperty.Changed.AddClassHandler<FileIcon>((x, _) => x.SyncFullIconAndVisual());
        FullIconProperty.Changed.AddClassHandler<FileIcon>((x, _) => x.UpdateVisual());
        WidthProperty.Changed.AddClassHandler<FileIcon>((x, _) => x.SyncSizes());
        HeightProperty.Changed.AddClassHandler<FileIcon>((x, _) => x.SyncSizes());
    }

    public FileIcon()
    {
        InitializeComponent();
        UpdateVisual();
    }

    public string FullIcon
    {
        get => GetValue(FullIconProperty);
        set => SetValue(FullIconProperty, value);
    }

    public string Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Type
    {
        get => GetValue(TypeProperty);
        set => SetValue(TypeProperty, value);
    }

    private void SyncFullIconAndVisual()
    {
        FullIcon = (Icon ?? string.Empty) + (Type ?? string.Empty);
        UpdateVisual();
    }

    private void SyncSizes()
    {
        if (PART_Image is null || PART_VectorIcon is null)
        {
            return;
        }

        if (!double.IsNaN(Width))
        {
            PART_Image.Width = Width;
            PART_VectorIcon.Width = Width;
        }

        if (!double.IsNaN(Height))
        {
            PART_Image.Height = Height;
            PART_VectorIcon.Height = Height;
        }
    }

    private void UpdateVisual()
    {
        if (PART_Image is null || PART_VectorIcon is null)
        {
            return;
        }

        SyncSizes();

        if (FileIconCatalog.TryResolveVectorIcon(Icon, FullIcon, out var materialKind, out var brushKey))
        {
            PART_Image.IsVisible = false;
            PART_Image.Source = null;
            PART_VectorIcon.IsVisible = true;
            PART_VectorIcon.Kind = materialKind;
            if (this.TryFindResource(brushKey, ActualThemeVariant, out var res) && res is IBrush brush)
            {
                PART_VectorIcon.Foreground = brush;
            }
            return;
        }

        PART_VectorIcon.IsVisible = false;
        PART_Image.IsVisible = true;
        PART_Image.Source = FileIconCatalog.GetBitmap(!string.IsNullOrEmpty(Icon) ? Icon : FullIcon);
    }
}
