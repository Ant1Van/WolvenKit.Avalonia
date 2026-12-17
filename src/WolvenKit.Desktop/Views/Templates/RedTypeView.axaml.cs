using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Splat;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Events;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.Views.Templates;

public partial class RedTypeView : UserControl
{
    private static readonly IBrush BrushText = Brush.Parse("#EBEBEB");
    private static readonly IBrush BrushDefaultMuted = Brush.Parse("#5A5A5A");
    private static readonly IBrush BrushGrey1 = Brush.Parse("#ABABAB");
    private static readonly IBrush BrushBorderAlt = Brush.Parse("#474747");
    private static readonly IBrush BrushTan = Brush.Parse("#D0A467");
    private static readonly IBrush BrushCyan = Brush.Parse("#52F1FF");
    private static readonly IBrush BrushYellow = Brush.Parse("#FFEA0A");
    private static readonly IBrush BrushRed = Brush.Parse("#DF2935");
    private static readonly IBrush BrushControlBg = Brush.Parse("#252525");

    private ChunkViewModel? _chunk;
    private readonly DocumentTools? _documentTools;

    public RedTypeView()
    {
        InitializeComponent();
        _documentTools = Locator.Current.GetService<DocumentTools>();

        PropertiesList.ItemTemplate = new FuncDataTemplate<ChunkViewModel>(BuildPropertyRow, supportsRecycling: false);
        DataContextChanged += OnDataContextChanged;
    }

    public event EventHandler<ChunkViewModel>? CurveEditorRequested;
    public event EventHandler<ValueChangedEventArgs>? CNameValueChanged;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Detach(_chunk);
        _chunk = DataContext as ChunkViewModel;
        Attach(_chunk);
    }

    private void Detach(ChunkViewModel? chunk)
    {
        if (chunk is null)
        {
            return;
        }

        chunk.PropertyChanged -= OnChunkPropertyChanged;
        chunk.DisplayProperties.CollectionChanged -= OnDisplayPropertiesChanged;
    }

    private void Attach(ChunkViewModel? chunk)
    {
        if (chunk is null)
        {
            HeaderBorder.IsVisible = false;
            PropertiesList.ItemsSource = null;
            return;
        }

        chunk.CalculateProperties();
        chunk.PropertyChanged += OnChunkPropertyChanged;
        chunk.DisplayProperties.CollectionChanged += OnDisplayPropertiesChanged;

        RefreshHeader();
        RefreshProperties();
    }

    private void OnChunkPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChunkViewModel.Type)
            or nameof(ChunkViewModel.ResolvedType)
            or nameof(ChunkViewModel.XPath)
            or nameof(ChunkViewModel.PropertyCount)
            or nameof(ChunkViewModel.Data))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                RefreshHeader();
                RefreshProperties();
            });
        }
    }

    private void OnDisplayPropertiesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshProperties);
    }

    private void RefreshHeader()
    {
        if (_chunk is null)
        {
            HeaderBorder.IsVisible = false;
            return;
        }

        HeaderBorder.IsVisible = true;
        RelativePathText.Text = _chunk.Tab?.Parent.RelativePath ?? _chunk.Tab?.RelativeFilePath ?? string.Empty;
        RelativePathText.IsVisible = !string.IsNullOrEmpty(RelativePathText.Text);
        XPathText.Text = _chunk.XPath;
        TypeText.Text = _chunk.Type;
        ResolvedTypePanel.IsVisible = _chunk.TypesDiffer && !string.IsNullOrEmpty(_chunk.ResolvedType);
        ResolvedTypeText.Text = _chunk.ResolvedType;

        HeaderActionsPanel.Children.Clear();
        AppendChunkActionButtons(HeaderActionsPanel, _chunk, includeCurve: true);
    }

    public void RefreshProperties()
    {
        if (_chunk is null)
        {
            PropertiesList.ItemsSource = null;
            return;
        }

        var visible = _chunk.DisplayProperties
            .Where(p => !p.IsHiddenByEditorDifficultyLevel)
            .ToList();
        PropertiesList.ItemsSource = visible;
    }

    private Control BuildPropertyRow(ChunkViewModel? prop, INameScope _)
    {
        if (prop is null)
        {
            return new Border();
        }

        var border = new Border
        {
            MinHeight = 27,
            BorderBrush = BrushBorderAlt,
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsEnabled = !prop.IsReadOnly,
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("168,Auto,1,*"),
        };

        // Col 0: Property Name
        var nameBlock = new TextBlock
        {
            Text = prop.Name,
            Margin = new Thickness(6, 5, 6, 4),
            VerticalAlignment = VerticalAlignment.Top,
            FontSize = 12,
            Foreground = prop.IsDefault ? BrushDefaultMuted : BrushText,
            FontStyle = prop.IsDefault ? FontStyle.Italic : FontStyle.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(nameBlock, prop.XPath);
        Grid.SetColumn(nameBlock, 0);
        grid.Children.Add(nameBlock);

        // Col 1: Two-step Delete button for deletable array elements
        if (prop.IsDeletable && prop.IsInArray)
        {
            var deletePanel = BuildTwoStepDeleteControl(prop.DeleteItemCommand, "Delete Element");
            deletePanel.Margin = new Thickness(0, 3, 4, 0);
            deletePanel.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(deletePanel, 1);
            grid.Children.Add(deletePanel);
        }

        // Col 2: 1px vertical separator matching upstream RedTypeView.xaml
        var divider = new Border
        {
            Width = 1,
            Background = BrushBorderAlt,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Grid.SetColumn(divider, 2);
        grid.Children.Add(divider);

        // Col 3: Specialized RED4 inline value editor
        var editorControl = BuildEditorForProperty(prop);
        editorControl.Margin = new Thickness(4, 2, 4, 2);
        editorControl.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(editorControl, prop.Type);
        Grid.SetColumn(editorControl, 3);
        grid.Children.Add(editorControl);

        border.Child = grid;
        return border;
    }

    private Control BuildEditorForProperty(ChunkViewModel prop)
    {
        // 1. Curve editor shortcut
        if (prop.IsCurve)
        {
            return BuildCurveInlineEditor(prop);
        }

        // 2. DisplayAsEnum / DisplayAsBitfield (integer displayed as enum/flags)
        if (prop.DisplayAsEnumType is { } enumType && prop.ResolvedData is IRedInteger)
        {
            return BuildIntegerAsEnumEditor(prop, enumType);
        }

        // 3. IRedRef -> exact upstream 2-row RedRefEditor (DepotPath + Hash, Flags + TypeName)
        var unwrapped = RedPropertyEditor.UnwrapData(prop.Data);
        if (unwrapped is IRedRef redRef)
        {
            return BuildRedRefEditor(prop, redRef);
        }

        // 4. Filterable Dropdown via CvmDropdownHelper (CName, CString, ResourcePath hash)
        if (!prop.IsReadOnly && CvmDropdownHelper.HasDropdownOptions(prop))
        {
            return BuildFilterableDropdownEditor(prop);
        }

        // 5. HDRColor / CColor with Avalonia ColorPicker flyout
        if (!prop.IsReadOnly && unwrapped is HDRColor hdrColor)
        {
            return BuildHdrColorEditor(prop, hdrColor);
        }

        if (!prop.IsReadOnly && unwrapped is CColor cColor)
        {
            return BuildCColorPickerEditor(prop, cColor);
        }

        // 5. LocalizationString with LocKey browser popup
        if (!prop.IsReadOnly && unwrapped is LocalizationString locString)
        {
            return BuildLocalizationStringEditor(prop, locString);
        }

        // 6. Editable scalar/vector/enum/bitfield/ref types -> battle-tested RedPropertyEditor
        if (unwrapped is not null && RedPropertyEditor.IsEditableType(unwrapped))
        {
            var editor = new RedPropertyEditor { DataContext = prop };
            if (unwrapped is CName)
            {
                var before = prop.Value ?? string.Empty;
                prop.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(ChunkViewModel.Data))
                    {
                        var after = prop.Value ?? string.Empty;
                        if (!string.Equals(before, after, StringComparison.Ordinal))
                        {
                            CNameValueChanged?.Invoke(this, new ValueChangedEventArgs(before, after, typeof(CName)));
                            before = after;
                        }
                    }
                };
            }

            return editor;
        }

        // 7. Container / Array / Handle summary row (RedArrayEditor / RedTypeViewer)
        return BuildContainerSummaryEditor(prop);
    }

    private Control BuildCurveInlineEditor(ChunkViewModel prop)
    {
        var count = prop.ResolvedData is IRedLegacySingleChannelCurve curve ? curve.Count : 0;
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

        var info = new TextBlock
        {
            Text = $"{prop.Type} ({count} pts)",
            Foreground = BrushTan,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0),
        };
        Grid.SetColumn(info, 0);
        panel.Children.Add(info);

        var openBtn = new Button
        {
            Padding = new Thickness(8, 2),
            Background = BrushControlBg,
            BorderBrush = BrushBorderAlt,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children =
                {
                    new IconBox { IconPack = IconPackType.Material, Kind = "ChartBellCurve", Size = 14, Foreground = BrushCyan },
                    new TextBlock { Text = "Edit Curve", FontSize = 11, Foreground = BrushCyan, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        openBtn.Click += (_, _) => CurveEditorRequested?.Invoke(this, prop);
        Grid.SetColumn(openBtn, 1);
        panel.Children.Add(openBtn);
        return panel;
    }

    /// <summary>
    /// 1:1 Avalonia port of upstream WolvenKit/Views/Templates/RedRefEditor.xaml:
    /// Row 0: DepotPath | clean path TextBox/AutoCompleteBox | HashBox (#666666)
    /// Row 1: Flags     | Flags ComboBox                     | TypeName (WolvenKitTan #D0A467)
    /// </summary>
    private Control BuildRedRefEditor(ChunkViewModel prop, IRedRef initialRef)
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnDefinitions = new ColumnDefinitions("Auto,*,140"),
            Margin = new Thickness(0, 1),
        };

        var sepRow = new Border
        {
            BorderBrush = BrushBorderAlt,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        Grid.SetRow(sepRow, 0);
        Grid.SetColumnSpan(sepRow, 3);
        grid.Children.Add(sepRow);

        var depotLabel = new TextBlock
        {
            Text = "DepotPath",
            FontSize = 11,
            Foreground = Brush.Parse("#969696"),
            Margin = new Thickness(4, 3, 8, 3),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(depotLabel, 0);
        Grid.SetColumn(depotLabel, 0);
        grid.Children.Add(depotLabel);

        var hashBox = new TextBox
        {
            Text = ((ulong)initialRef.DepotPath).ToString(CultureInfo.InvariantCulture),
            FontSize = 11,
            FontFamily = new FontFamily("Consolas, Menlo, Monaco, monospace"),
            Foreground = Brush.Parse("#666666"),
            Background = Brush.Parse("#1F1F1F"),
            BorderBrush = BrushBorderAlt,
            BorderThickness = new Thickness(1, 0, 0, 1),
            Padding = new Thickness(6, 2),
            MinHeight = 24,
            IsReadOnly = prop.IsReadOnly,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(hashBox, 0);
        Grid.SetColumn(hashBox, 2);
        grid.Children.Add(hashBox);

        var pathText = RedPropertyEditor.FormatEditableText(initialRef);
        var hasDropdown = !prop.IsReadOnly && CvmDropdownHelper.HasDropdownOptions(prop);
        Dictionary<string, string> dropdownOptions = [];
        if (hasDropdown && _documentTools is not null)
        {
            try { dropdownOptions = CvmDropdownHelper.GetDropdownOptions(prop, _documentTools); }
            catch { dropdownOptions = []; }
        }

        void CommitDepotPath(string? raw)
        {
            if (prop.IsReadOnly || RedPropertyEditor.UnwrapData(prop.Data) is not IRedRef activeRef)
                return;
            var text = (raw ?? string.Empty).Trim();
            if (dropdownOptions.TryGetValue(text, out var mapped) && !string.IsNullOrEmpty(mapped))
                text = mapped;
            var currentFormatted = RedPropertyEditor.FormatEditableText(activeRef);
            if (string.Equals(currentFormatted, text, StringComparison.Ordinal))
                return;
            if (RedPropertyEditor.TryParseEditableValue(activeRef, text, out var parsed) && parsed is IRedRef newRef)
            {
                prop.Data = prop.Data is CVariant ? new CVariant { Value = newRef } : newRef;
                prop.Tab?.Parent.SetIsDirty(true);
                prop.RecalculateProperties();
                hashBox.Text = ((ulong)newRef.DepotPath).ToString(CultureInfo.InvariantCulture);
            }
        }

        if (hasDropdown && dropdownOptions.Count > 0)
        {
            var autoBox = new AutoCompleteBox
            {
                Text = pathText,
                ItemsSource = dropdownOptions.Keys.ToList(),
                FilterMode = AutoCompleteFilterMode.Contains,
                MinimumPrefixLength = 0,
                FontSize = 12,
                MinHeight = 24,
                Background = BrushControlBg,
                Margin = new Thickness(0, 0, 2, 1),
            };
            autoBox.LostFocus += (_, _) => CommitDepotPath(autoBox.Text);
            autoBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { CommitDepotPath(autoBox.Text); e.Handled = true; }
            };
            Grid.SetRow(autoBox, 0);
            Grid.SetColumn(autoBox, 1);
            grid.Children.Add(autoBox);
        }
        else
        {
            var pathBox = new TextBox
            {
                Text = pathText,
                FontSize = 12,
                MinHeight = 24,
                Padding = new Thickness(6, 2),
                Background = BrushControlBg,
                BorderBrush = BrushBorderAlt,
                IsReadOnly = prop.IsReadOnly,
                Margin = new Thickness(0, 0, 2, 1),
                VerticalAlignment = VerticalAlignment.Center,
            };
            pathBox.LostFocus += (_, _) => CommitDepotPath(pathBox.Text);
            pathBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { CommitDepotPath(pathBox.Text); e.Handled = true; }
            };
            Grid.SetRow(pathBox, 0);
            Grid.SetColumn(pathBox, 1);
            grid.Children.Add(pathBox);
        }

        hashBox.LostFocus += (_, _) =>
        {
            if (prop.IsReadOnly || RedPropertyEditor.UnwrapData(prop.Data) is not IRedRef activeRef)
                return;
            if (ulong.TryParse(hashBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hashVal)
                && hashVal != (ulong)activeRef.DepotPath)
            {
                var updated = RedTypeManager.CreateRedType(activeRef.GetType(), (ResourcePath)hashVal, activeRef.Flags);
                prop.Data = prop.Data is CVariant ? new CVariant { Value = updated } : updated;
                prop.Tab?.Parent.SetIsDirty(true);
                prop.RecalculateProperties();
            }
        };

        var flagsLabel = new TextBlock
        {
            Text = "Flags",
            FontSize = 11,
            Foreground = Brush.Parse("#969696"),
            Margin = new Thickness(4, 3, 8, 3),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(flagsLabel, 1);
        Grid.SetColumn(flagsLabel, 0);
        grid.Children.Add(flagsLabel);

        var flagsCombo = new ComboBox
        {
            ItemsSource = Enum.GetValues<InternalEnums.EImportFlags>(),
            SelectedItem = initialRef.Flags,
            FontSize = 11,
            MinHeight = 24,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = !prop.IsReadOnly,
            Margin = new Thickness(0, 2, 2, 1),
        };
        flagsCombo.SelectionChanged += (_, _) =>
        {
            if (prop.IsReadOnly || RedPropertyEditor.UnwrapData(prop.Data) is not IRedRef activeRef)
                return;
            if (flagsCombo.SelectedItem is InternalEnums.EImportFlags newFlags && newFlags != activeRef.Flags)
            {
                var updated = RedTypeManager.CreateRedType(activeRef.GetType(), activeRef.DepotPath, newFlags);
                prop.Data = prop.Data is CVariant ? new CVariant { Value = updated } : updated;
                prop.Tab?.Parent.SetIsDirty(true);
                prop.RecalculateProperties();
            }
        };
        Grid.SetRow(flagsCombo, 1);
        Grid.SetColumn(flagsCombo, 1);
        grid.Children.Add(flagsCombo);

        var typeName = initialRef.GetType().IsGenericType
            ? initialRef.GetType().GetGenericArguments()[0].Name
            : initialRef.GetType().Name;
        var typeText = new TextBlock
        {
            Text = typeName,
            FontSize = 11,
            Foreground = BrushTan,
            Margin = new Thickness(8, 2, 4, 2),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetRow(typeText, 1);
        Grid.SetColumn(typeText, 2);
        grid.Children.Add(typeText);

        return grid;
    }

    private Control BuildFilterableDropdownEditor(ChunkViewModel prop)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        var currentText = prop.Data is not null ? RedPropertyEditor.FormatEditableText(prop.Data) : string.Empty;

        Dictionary<string, string> options;
        try
        {
            options = _documentTools is not null
                ? CvmDropdownHelper.GetDropdownOptions(prop, _documentTools)
                : [];
        }
        catch
        {
            options = [];
        }

        var box = new AutoCompleteBox
        {
            Text = currentText,
            ItemsSource = options.Keys.ToList(),
            FilterMode = AutoCompleteFilterMode.Contains,
            MinimumPrefixLength = 0,
            FontSize = 12,
            MinHeight = 24,
            Background = BrushControlBg,
        };

        void CommitValue(string? raw)
        {
            var text = raw ?? string.Empty;
            if (options.TryGetValue(text, out var mapped) && !string.IsNullOrEmpty(mapped))
            {
                text = mapped;
            }

            if (prop.Data is null)
            {
                return;
            }

            var oldValue = RedPropertyEditor.FormatEditableText(prop.Data);
            if (string.Equals(oldValue, text, StringComparison.Ordinal))
            {
                return;
            }

            if (RedPropertyEditor.TryParseEditableValue(prop.Data, text, out var parsed))
            {
                prop.Data = parsed;
                prop.Tab?.Parent.SetIsDirty(true);
                if (parsed is CName)
                {
                    CNameValueChanged?.Invoke(this, new ValueChangedEventArgs(oldValue, text, typeof(CName)));
                }
            }
        }

        box.LostFocus += (_, _) => CommitValue(box.Text);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitValue(box.Text);
                e.Handled = true;
            }
        };

        Grid.SetColumn(box, 0);
        grid.Children.Add(box);

        var refreshBtn = new Button
        {
            Content = new IconBox { IconPack = IconPackType.Material, Kind = "Refresh", Size = 13, Foreground = BrushGrey1 },
        };
        refreshBtn.Classes.Add("rtv-icon-btn");
        ToolTip.SetTip(refreshBtn, "Refresh dropdown options");
        refreshBtn.Click += (_, _) =>
        {
            if (_documentTools is not null)
            {
                try
                {
                    options = CvmDropdownHelper.GetDropdownOptions(prop, _documentTools, forceCacheRefresh: true);
                    box.ItemsSource = options.Keys.ToList();
                }
                catch
                {
                    // Ignore cache refresh errors on incomplete project setups
                }
            }
        };
        Grid.SetColumn(refreshBtn, 1);
        grid.Children.Add(refreshBtn);

        return grid;
    }

    private Control BuildCColorPickerEditor(ChunkViewModel prop, CColor color)
    {
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*"), ColumnSpacing = 6 };
        var swatch = new Border
        {
            Width = 24,
            Height = 20,
            CornerRadius = new CornerRadius(2),
            BorderBrush = BrushBorderAlt,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue)),
            Cursor = new Cursor(StandardCursorType.Hand),
        };

        var picker = new ColorPicker
        {
            Color = Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue),
        };
        picker.ColorChanged += (_, args) =>
        {
            var nc = args.NewColor;
            var updated = new CColor { Red = nc.R, Green = nc.G, Blue = nc.B, Alpha = nc.A };
            prop.Data = updated;
            swatch.Background = new SolidColorBrush(nc);
            prop.Tab?.Parent.SetIsDirty(true);
        };

        var flyout = new Flyout { Content = picker };
        swatch.PointerPressed += (_, _) => flyout.ShowAt(swatch);

        Grid.SetColumn(swatch, 0);
        panel.Children.Add(swatch);

        var fallbackEditor = new RedPropertyEditor { DataContext = prop };
        Grid.SetColumn(fallbackEditor, 1);
        panel.Children.Add(fallbackEditor);

        return panel;
    }

    private Control BuildHdrColorEditor(ChunkViewModel prop, HDRColor hdr)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,*,*,*"), ColumnSpacing = 4 };
        static byte ToByte(float v) => (byte)Math.Clamp(Math.Round(v * 255f), 0, 255);

        var swatch = new Border
        {
            Width = 24,
            Height = 20,
            CornerRadius = new CornerRadius(2),
            BorderBrush = BrushBorderAlt,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(255, ToByte(hdr.Red), ToByte(hdr.Green), ToByte(hdr.Blue))),
            Cursor = new Cursor(StandardCursorType.Hand),
        };

        var rBox = MakeHdrChannelBox("R", hdr.Red, v => { hdr.Red = v; UpdateHdr(); });
        var gBox = MakeHdrChannelBox("G", hdr.Green, v => { hdr.Green = v; UpdateHdr(); });
        var bBox = MakeHdrChannelBox("B", hdr.Blue, v => { hdr.Blue = v; UpdateHdr(); });
        var aBox = MakeHdrChannelBox("A", hdr.Alpha, v => { hdr.Alpha = v; UpdateHdr(); });

        void UpdateHdr()
        {
            swatch.Background = new SolidColorBrush(Color.FromArgb(255, ToByte(hdr.Red), ToByte(hdr.Green), ToByte(hdr.Blue)));
            prop.RecalculateProperties();
            prop.Tab?.Parent.SetIsDirty(true);
        }

        var picker = new ColorPicker
        {
            Color = Color.FromArgb(ToByte(hdr.Alpha), ToByte(hdr.Red), ToByte(hdr.Green), ToByte(hdr.Blue)),
        };
        picker.ColorChanged += (_, args) =>
        {
            var nc = args.NewColor;
            hdr.Red = nc.R / 255f;
            hdr.Green = nc.G / 255f;
            hdr.Blue = nc.B / 255f;
            hdr.Alpha = nc.A / 255f;
            rBox.Text = ((float)hdr.Red).ToString("0.###", CultureInfo.InvariantCulture);
            gBox.Text = ((float)hdr.Green).ToString("0.###", CultureInfo.InvariantCulture);
            bBox.Text = ((float)hdr.Blue).ToString("0.###", CultureInfo.InvariantCulture);
            aBox.Text = ((float)hdr.Alpha).ToString("0.###", CultureInfo.InvariantCulture);
            UpdateHdr();
        };

        var flyout = new Flyout { Content = picker };
        swatch.PointerPressed += (_, _) => flyout.ShowAt(swatch);

        Grid.SetColumn(swatch, 0);
        Grid.SetColumn(rBox, 1);
        Grid.SetColumn(gBox, 2);
        Grid.SetColumn(bBox, 3);
        Grid.SetColumn(aBox, 4);
        grid.Children.Add(swatch);
        grid.Children.Add(rBox);
        grid.Children.Add(gBox);
        grid.Children.Add(bBox);
        grid.Children.Add(aBox);

        return grid;
    }

    private static TextBox MakeHdrChannelBox(string label, float value, Action<float> onCommit)
    {
        var tb = new TextBox
        {
            Text = value.ToString("0.###", CultureInfo.InvariantCulture),
            PlaceholderText = label,
            FontSize = 11,
            MinHeight = 22,
            Height = 22,
            Padding = new Thickness(4, 1),
            Background = BrushControlBg,
        };
        void Commit()
        {
            if (float.TryParse(tb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
            {
                onCommit(f);
            }
        }

        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
        };
        return tb;
    }

    private Control BuildLocalizationStringEditor(ChunkViewModel prop, LocalizationString loc)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        var editor = new RedPropertyEditor { DataContext = prop };
        Grid.SetColumn(editor, 0);
        grid.Children.Add(editor);

        var browseBtn = new Button
        {
            Content = new IconBox { IconPack = IconPackType.Material, Kind = "BookSearch", Size = 14, Foreground = BrushCyan },
        };
        browseBtn.Classes.Add("rtv-icon-btn");
        ToolTip.SetTip(browseBtn, "Browse LocKeys");
        browseBtn.Click += async (_, _) =>
        {
            var popup = new LocalizationStringPopup();
            var owner = TopLevel.GetTopLevel(this) as Avalonia.Controls.Window;
            var picked = owner is not null
                ? await popup.ShowDialog<LocalizationStringPopup.LocEntryItem?>(owner)
                : null;
            if (picked is not null)
            {
                prop.Data = new LocalizationString
                {
                    Unk1 = picked.PrimaryKey,
                    Value = !string.IsNullOrEmpty(picked.SecondaryKey) ? picked.SecondaryKey : loc.Value,
                };
                prop.Tab?.Parent.SetIsDirty(true);
                RefreshProperties();
            }
        };
        Grid.SetColumn(browseBtn, 1);
        grid.Children.Add(browseBtn);
        return grid;
    }

    private Control BuildIntegerAsEnumEditor(ChunkViewModel prop, Type enumType)
    {
        var names = Enum.GetNames(enumType);
        var combo = new ComboBox
        {
            ItemsSource = names,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 12,
            MinHeight = 24,
            Background = BrushControlBg,
        };

        if (prop.ResolvedData is IRedInteger redInt)
        {
            var currentVal = Convert.ToInt64(redInt.ToString(), CultureInfo.InvariantCulture);
            var matchedName = Enum.GetName(enumType, Convert.ChangeType(currentVal, Enum.GetUnderlyingType(enumType)));
            combo.SelectedItem = matchedName;
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string name && prop.Data is not null)
            {
                var enumVal = Convert.ToInt64(Enum.Parse(enumType, name), CultureInfo.InvariantCulture);
                if (RedPropertyEditor.TryParseEditableValue(prop.Data, enumVal.ToString(CultureInfo.InvariantCulture), out var parsed))
                {
                    prop.Data = parsed;
                    prop.Tab?.Parent.SetIsDirty(true);
                }
            }
        };

        return combo;
    }

    private Control BuildContainerSummaryEditor(ChunkViewModel prop)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

        var infoStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0),
        };

        infoStack.Children.Add(new IconBox
        {
            IconPack = IconPackType.Codicons,
            Kind = prop.IsArray ? "SymbolArray" : "SymbolClass",
            Size = 12,
            Foreground = BrushGrey1,
            VerticalAlignment = VerticalAlignment.Center,
        });

        infoStack.Children.Add(new TextBlock
        {
            Text = prop.Type,
            Foreground = BrushTan,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });

        if (prop.TypesDiffer && !string.IsNullOrEmpty(prop.ResolvedType))
        {
            infoStack.Children.Add(new IconBox
            {
                IconPack = IconPackType.Codicons,
                Kind = "ArrowRight",
                Size = 10,
                Foreground = BrushGrey1,
                VerticalAlignment = VerticalAlignment.Center,
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = prop.ResolvedType,
                Foreground = BrushTan,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        if (!string.IsNullOrEmpty(prop.Descriptor))
        {
            infoStack.Children.Add(new TextBlock
            {
                Text = prop.Descriptor,
                Foreground = BrushText,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        // Double-click navigates directly into this child chunk!
        infoStack.DoubleTapped += (_, _) =>
        {
            if (prop.Tab is { } tab)
            {
                tab.SelectedChunk = prop;
            }
        };

        Grid.SetColumn(infoStack, 0);
        grid.Children.Add(infoStack);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AppendChunkActionButtons(actions, prop, includeCurve: false);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);

        return grid;
    }

    private void AppendChunkActionButtons(Panel target, ChunkViewModel cvm, bool includeCurve)
    {
        if (includeCurve && cvm.IsCurve)
        {
            var curveBtn = new Button
            {
                Content = new IconBox { IconPack = IconPackType.Material, Kind = "ChartBellCurve", Size = 14, Foreground = BrushCyan },
            };
            curveBtn.Classes.Add("rtv-icon-btn");
            ToolTip.SetTip(curveBtn, "Open Curve Editor");
            curveBtn.Click += (_, _) => CurveEditorRequested?.Invoke(this, cvm);
            target.Children.Add(curveBtn);
        }

        if (cvm.AddItemToArrayCommand.CanExecute(null))
        {
            target.Children.Add(MakeActionButton(cvm.AddItemToArrayCommand, "PlusCircle", BrushYellow, "Add New Element"));
        }

        if (cvm.AddItemToCompiledDataCommand.CanExecute(null))
        {
            target.Children.Add(MakeActionButton(cvm.AddItemToCompiledDataCommand, "PlusCircle", BrushYellow, "Add New Chunk"));
        }

        if (cvm.CreateDynamicPropertyCommand.CanExecute(null))
        {
            target.Children.Add(MakeActionButton(cvm.CreateDynamicPropertyCommand, "PlusCircle", BrushYellow, "Add Dynamic Property"));
        }

        if (cvm.RenameDynamicClassCommand.CanExecute(null))
        {
            target.Children.Add(MakeActionButton(cvm.RenameDynamicClassCommand, "CursorDefault", BrushCyan, "Rename Dynamic Class"));
        }

        if (cvm.AddHandleCommand.CanExecute(null))
        {
            target.Children.Add(MakeActionButton(cvm.AddHandleCommand, "PlusCircle", BrushYellow, "Add Handle"));
        }

        if (cvm.IsArray && cvm.DeleteAllCommand.CanExecute(null))
        {
            target.Children.Add(BuildTwoStepDeleteControl(cvm.DeleteAllCommand, "Delete All Items"));
        }
    }

    private static Button MakeActionButton(System.Windows.Input.ICommand command, string kind, IBrush brush, string tooltip)
    {
        var btn = new Button
        {
            Command = command,
            Content = new IconBox { IconPack = IconPackType.Material, Kind = kind, Size = 14, Foreground = brush },
        };
        btn.Classes.Add("rtv-icon-btn");
        ToolTip.SetTip(btn, tooltip);
        return btn;
    }

    /// <summary>
    /// Upstream two-step confirm delete button (RedTypeView.xaml lines 158-335):
    /// Clicking trash toggles to "Confirm?" + real red trash button.
    /// </summary>
    private static StackPanel BuildTwoStepDeleteControl(System.Windows.Input.ICommand deleteCommand, string tooltip)
    {
        var container = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var trashIcon = new IconBox { IconPack = IconPackType.Material, Kind = "Delete", Size = 14, Foreground = BrushRed };
        var confirmText = new TextBlock { Text = "Confirm?", FontSize = 11, Foreground = BrushRed, VerticalAlignment = VerticalAlignment.Center };

        var toggle = new ToggleButton
        {
            Content = trashIcon,
        };
        toggle.Classes.Add("rtv-confirm-toggle");
        ToolTip.SetTip(toggle, tooltip);

        var confirmBtn = new Button
        {
            IsVisible = false,
            Command = deleteCommand,
            Content = new IconBox { IconPack = IconPackType.Material, Kind = "Delete", Size = 14, Foreground = BrushRed },
        };
        confirmBtn.Classes.Add("rtv-icon-btn");
        ToolTip.SetTip(confirmBtn, "Confirm " + tooltip);

        toggle.IsCheckedChanged += (_, _) =>
        {
            var armed = toggle.IsChecked == true;
            toggle.Content = armed ? confirmText : trashIcon;
            confirmBtn.IsVisible = armed;
        };

        confirmBtn.Click += (_, _) =>
        {
            toggle.IsChecked = false;
        };

        container.Children.Add(toggle);
        container.Children.Add(confirmBtn);
        return container;
    }
}
