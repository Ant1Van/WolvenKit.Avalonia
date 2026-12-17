using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop;

/// <summary>
/// Complete inline Avalonia property editor bound directly to upstream ChunkViewModel.Data,
/// matching WolvenKit's WPF editors (Bool, Enum, BitField, Ref, Color, FixedPoint, Vector2/3/4,
/// Quaternion, EulerAngles, WorldPosition, ChunkMask, LocalizationString, CRUID, TweakDBID, NodeRef,
/// ResourcePath, CName, CString, CDateTime, and all numeric primitives).
/// </summary>
public sealed class RedPropertyEditor : ContentControl
{
    private static readonly FontFamily MonoFont = new("Menlo, Consolas, monospace");
    private ChunkViewModel? current;
    private bool updating;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (current is not null)
            current.PropertyChanged -= OnChunkChanged;

        current = DataContext as ChunkViewModel;
        if (current is not null)
            current.PropertyChanged += OnChunkChanged;

        Rebuild();
    }

    private void OnChunkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (updating)
            return;
        if (e.PropertyName is nameof(ChunkViewModel.Data) or nameof(ChunkViewModel.Value) or nameof(ChunkViewModel.IsReadOnly))
            Rebuild();
    }

    private void Rebuild()
    {
        if (current is null)
        {
            Content = null;
            return;
        }

        var effectiveData = UnwrapData(current.Data);
        if (current.IsReadOnly || effectiveData is null || !IsEditableType(effectiveData))
        {
            var block = new SelectableTextBlock
            {
                MinWidth = 180,
                FontFamily = MonoFont,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            block.Bind(TextBlock.TextProperty, new Binding(nameof(ChunkViewModel.Value)));
            block.Bind(ToolTip.TipProperty, new Binding(nameof(ChunkViewModel.Descriptor)));
            Content = block;
            return;
        }

        Content = effectiveData switch
        {
            CBool redBool => BuildBoolEditor(redBool),
            IRedEnum redEnum => BuildEnumEditor(redEnum),
            IRedBitField bitField => BuildBitFieldEditor(bitField),
            IRedRef redRef => BuildRedRefEditor(redRef),
            CColor color => BuildColorEditor(color),
            LocalizationString loc => BuildLocalizationEditor(loc),
            Vector2 v2 => BuildVectorEditor(
                ("X", () => (float)v2.X, val => { v2.X = val; NotifyCompoundChanged(); }),
                ("Y", () => (float)v2.Y, val => { v2.Y = val; NotifyCompoundChanged(); })),
            Vector3 v3 => BuildVectorEditor(
                ("X", () => (float)v3.X, val => { v3.X = val; NotifyCompoundChanged(); }),
                ("Y", () => (float)v3.Y, val => { v3.Y = val; NotifyCompoundChanged(); }),
                ("Z", () => (float)v3.Z, val => { v3.Z = val; NotifyCompoundChanged(); })),
            Vector4 v4 => BuildVectorEditor(
                ("X", () => (float)v4.X, val => { v4.X = val; NotifyCompoundChanged(); }),
                ("Y", () => (float)v4.Y, val => { v4.Y = val; NotifyCompoundChanged(); }),
                ("Z", () => (float)v4.Z, val => { v4.Z = val; NotifyCompoundChanged(); }),
                ("W", () => (float)v4.W, val => { v4.W = val; NotifyCompoundChanged(); })),
            Quaternion q => BuildVectorEditor(
                ("I", () => (float)q.I, val => { q.I = val; NotifyCompoundChanged(); }),
                ("J", () => (float)q.J, val => { q.J = val; NotifyCompoundChanged(); }),
                ("K", () => (float)q.K, val => { q.K = val; NotifyCompoundChanged(); }),
                ("R", () => (float)q.R, val => { q.R = val; NotifyCompoundChanged(); })),
            EulerAngles ea => BuildVectorEditor(
                ("R", () => (float)ea.Roll, val => { ea.Roll = val; NotifyCompoundChanged(); }),
                ("P", () => (float)ea.Pitch, val => { ea.Pitch = val; NotifyCompoundChanged(); }),
                ("Y", () => (float)ea.Yaw, val => { ea.Yaw = val; NotifyCompoundChanged(); })),
            WorldPosition wp => BuildVectorEditor(
                ("X", () => (float)wp.X, val => { wp.X = (FixedPoint)val; NotifyCompoundChanged(); }),
                ("Y", () => (float)wp.Y, val => { wp.Y = (FixedPoint)val; NotifyCompoundChanged(); }),
                ("Z", () => (float)wp.Z, val => { wp.Z = (FixedPoint)val; NotifyCompoundChanged(); })),
            CUInt64 mask when string.Equals(current.PropertyName, "chunkMask", StringComparison.OrdinalIgnoreCase) => BuildChunkMaskEditor(mask),
            CRUID cruid => BuildCruidEditor(cruid),
            _ => BuildTextEditor(effectiveData)
        };
    }

    private Control BuildBoolEditor(CBool redBool)
    {
        var check = new CheckBox
        {
            IsChecked = (bool)redBool,
            VerticalAlignment = VerticalAlignment.Center
        };
        check.IsCheckedChanged += (_, _) =>
        {
            if (updating || current is null) return;
            ApplyValue(current, (CBool)(check.IsChecked == true));
        };
        return check;
    }

    private Control BuildEnumEditor(IRedEnum redEnum)
    {
        var combo = new ComboBox
        {
            ItemsSource = Enum.GetNames(redEnum.GetInnerType()),
            SelectedItem = redEnum.ToEnumString(),
            MinWidth = 180,
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = MonoFont,
            FontSize = 12
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (updating || current is null || combo.SelectedItem is not string selected) return;
            if (UnwrapData(current.Data) is IRedEnum activeEnum)
                ApplyValue(current, CEnum.Parse(activeEnum.GetInnerType(), selected));
        };
        return combo;
    }

    private Control BuildBitFieldEditor(IRedBitField initial)
    {
        var enumType = initial.GetInnerType();
        var names = Enum.GetNames(enumType);
        var active = new HashSet<string>(
            (initial.ToString() ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);

        var button = new Button
        {
            Content = active.Count == 0 ? "0" : string.Join(", ", active),
            MinWidth = 180,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(8, 3),
            VerticalAlignment = VerticalAlignment.Center
        };

        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(4) };
        foreach (var flagName in names)
        {
            var cb = new CheckBox
            {
                Content = flagName,
                IsChecked = active.Contains(flagName),
                FontFamily = MonoFont,
                FontSize = 12
            };
            cb.IsCheckedChanged += (_, _) =>
            {
                if (updating || current is null) return;
                if (cb.IsChecked == true) active.Add(flagName);
                else active.Remove(flagName);
                var joined = active.Count == 0 ? "0" : string.Join(", ", active);
                try
                {
                    var parsed = CBitField.Parse(enumType, joined);
                    button.Content = joined;
                    ApplyValue(current, parsed);
                }
                catch { }
            };
            panel.Children.Add(cb);
        }

        button.Flyout = new Flyout
        {
            Content = new ScrollViewer { MaxHeight = 260, Content = panel }
        };
        return button;
    }

    private Control BuildRedRefEditor(IRedRef initialRef)
    {
        var panel = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            MinWidth = 260
        };
        var pathBox = new TextBox
        {
            Text = FormatDepotPath(initialRef.DepotPath),
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(6, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        var flagsCombo = new ComboBox
        {
            ItemsSource = Enum.GetNames<InternalEnums.EImportFlags>(),
            SelectedItem = initialRef.Flags.ToString(),
            FontFamily = MonoFont,
            FontSize = 11,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        void CommitRef()
        {
            if (updating || UnwrapData(current?.Data) is not IRedRef activeRef) return;
            var rawPath = (pathBox.Text ?? "").Trim();
            var depot = ulong.TryParse(rawPath, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hash) && rawPath.All(char.IsDigit)
                ? (ResourcePath)hash
                : (ResourcePath)rawPath;
            var flags = flagsCombo.SelectedItem is string flagName && Enum.TryParse<InternalEnums.EImportFlags>(flagName, out var parsedFlags)
                ? parsedFlags
                : activeRef.Flags;
            if (depot == activeRef.DepotPath && flags == activeRef.Flags)
                return;
            if (CreateRedRef(activeRef.GetType(), depot, flags) is { } updated && current is not null)
                ApplyValue(current, updated);
        }

        pathBox.LostFocus += (_, _) => CommitRef();
        pathBox.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter) { CommitRef(); args.Handled = true; }
            else if (args.Key == Key.Escape && UnwrapData(current?.Data) is IRedRef activeRef)
            {
                updating = true;
                try { pathBox.Text = FormatDepotPath(activeRef.DepotPath); }
                finally { updating = false; }
                args.Handled = true;
            }
        };
        flagsCombo.SelectionChanged += (_, _) => CommitRef();

        Grid.SetColumn(pathBox, 0);
        Grid.SetColumn(flagsCombo, 1);
        panel.Children.Add(pathBox);
        panel.Children.Add(flagsCombo);
        return panel;
    }

    private Control BuildColorEditor(CColor initial)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        var swatch = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(3),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(initial.Alpha, initial.Red, initial.Green, initial.Blue))
        };
        var box = new TextBox
        {
            Text = FormatEditableText(initial),
            Width = 110,
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(6, 2)
        };
        void Commit()
        {
            if (updating || current is null) return;
            if (TryParseColor(box.Text ?? "", out var parsed))
            {
                swatch.Background = new SolidColorBrush(Color.FromArgb(parsed.Alpha, parsed.Red, parsed.Green, parsed.Blue));
                ApplyValue(current, parsed);
            }
            else if (UnwrapData(current.Data) is CColor activeColor)
            {
                updating = true;
                try { box.Text = FormatEditableText(activeColor); }
                finally { updating = false; }
            }
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter) { Commit(); args.Handled = true; }
        };
        panel.Children.Add(swatch);
        panel.Children.Add(box);
        return panel;
    }

    private Control BuildLocalizationEditor(LocalizationString initial)
    {
        var panel = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            MinWidth = 240
        };
        var keyBox = new TextBox
        {
            Text = initial.Unk1.ToString(CultureInfo.InvariantCulture),
            Width = 90,
            FontFamily = MonoFont,
            FontSize = 11,
            Padding = new Thickness(4, 2),
            Margin = new Thickness(0, 0, 4, 0)
        };
        ToolTip.SetTip(keyBox, "PrimaryKey (Unk1)");
        var valBox = new TextBox
        {
            Text = initial.Value ?? "",
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(6, 2)
        };
        void Commit()
        {
            if (updating || UnwrapData(current?.Data) is not LocalizationString activeLoc || current is null) return;
            var key = ulong.TryParse(keyBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? k : activeLoc.Unk1;
            var val = valBox.Text ?? "";
            if (key == activeLoc.Unk1 && val == activeLoc.Value) return;
            ApplyValue(current, new LocalizationString { Unk1 = key, Value = val });
        }
        keyBox.LostFocus += (_, _) => Commit();
        valBox.LostFocus += (_, _) => Commit();
        keyBox.KeyDown += (_, a) => { if (a.Key == Key.Enter) { Commit(); a.Handled = true; } };
        valBox.KeyDown += (_, a) => { if (a.Key == Key.Enter) { Commit(); a.Handled = true; } };
        Grid.SetColumn(keyBox, 0);
        Grid.SetColumn(valBox, 1);
        panel.Children.Add(keyBox);
        panel.Children.Add(valBox);
        return panel;
    }

    private Control BuildVectorEditor(params (string Label, Func<float> Get, Action<float> Set)[] components)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var (label, get, set) in components)
        {
            panel.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = Brushes.LightGray,
                VerticalAlignment = VerticalAlignment.Center
            });
            var box = new TextBox
            {
                Text = get().ToString("G7", CultureInfo.InvariantCulture),
                Width = 76,
                FontFamily = MonoFont,
                FontSize = 11,
                Padding = new Thickness(4, 2)
            };
            void Commit()
            {
                if (updating || current is null) return;
                if (float.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                {
                    if (Math.Abs(parsed - get()) > 1e-7f)
                        set(parsed);
                }
                else
                {
                    updating = true;
                    try { box.Text = get().ToString("G7", CultureInfo.InvariantCulture); }
                    finally { updating = false; }
                }
            }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, a) => { if (a.Key == Key.Enter) { Commit(); a.Handled = true; } };
            panel.Children.Add(box);
        }
        return panel;
    }

    private Control BuildChunkMaskEditor(CUInt64 initial)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        var box = new TextBox
        {
            Text = "0x" + ((ulong)initial).ToString("X", CultureInfo.InvariantCulture),
            Width = 175,
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(6, 2)
        };
        void Commit()
        {
            if (updating || current is null) return;
            var raw = (box.Text ?? "").Trim();
            bool ok = raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ulong.TryParse(raw[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)
                : ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out hex);
            if (ok)
                ApplyValue(current, (CUInt64)hex);
            else if (UnwrapData(current.Data) is CUInt64 cur)
                box.Text = "0x" + ((ulong)cur).ToString("X", CultureInfo.InvariantCulture);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, a) => { if (a.Key == Key.Enter) { Commit(); a.Handled = true; } };
        var allBtn = new Button { Content = "All", Padding = new Thickness(6, 2), FontSize = 11 };
        allBtn.Click += (_, _) =>
        {
            if (current is null) return;
            box.Text = "0xFFFFFFFFFFFFFFFF";
            ApplyValue(current, (CUInt64)ulong.MaxValue);
        };
        var noneBtn = new Button { Content = "None", Padding = new Thickness(6, 2), FontSize = 11 };
        noneBtn.Click += (_, _) =>
        {
            if (current is null) return;
            box.Text = "0x0";
            ApplyValue(current, (CUInt64)0UL);
        };
        panel.Children.Add(box);
        panel.Children.Add(allBtn);
        panel.Children.Add(noneBtn);
        return panel;
    }

    private Control BuildCruidEditor(CRUID initial)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        var box = new TextBox
        {
            Text = ((ulong)initial).ToString(CultureInfo.InvariantCulture),
            Width = 175,
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(6, 2)
        };
        void Commit()
        {
            if (updating || current is null) return;
            if (ulong.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
                ApplyValue(current, (CRUID)val);
            else if (UnwrapData(current.Data) is CRUID cur)
                box.Text = ((ulong)cur).ToString(CultureInfo.InvariantCulture);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, a) => { if (a.Key == Key.Enter) { Commit(); a.Handled = true; } };
        var genBtn = new Button { Content = "New", Padding = new Thickness(6, 2), FontSize = 11 };
        genBtn.Click += (_, _) =>
        {
            if (current is null) return;
            var generated = GenerateRandomCruid();
            box.Text = ((ulong)generated).ToString(CultureInfo.InvariantCulture);
            ApplyValue(current, generated);
        };
        panel.Children.Add(box);
        panel.Children.Add(genBtn);
        return panel;
    }

    private Control BuildTextEditor(IRedType initialData)
    {
        var textBox = new TextBox
        {
            Text = FormatEditableText(initialData),
            MinWidth = 180,
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = MonoFont,
            FontSize = 12,
            Padding = new Thickness(6, 2)
        };
        void Commit()
        {
            if (updating || current is null) return;
            var raw = textBox.Text ?? "";
            if (TryParseEditableValue(current.Data, raw, out var parsed))
            {
                if (!Equals(parsed, current.Data))
                    ApplyValue(current, parsed);
            }
            else
            {
                updating = true;
                try { textBox.Text = FormatEditableText(current.Data); }
                finally { updating = false; }
            }
        }
        textBox.LostFocus += (_, _) => Commit();
        textBox.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter) { Commit(); args.Handled = true; }
            else if (args.Key == Key.Escape && current is not null)
            {
                updating = true;
                try { textBox.Text = FormatEditableText(current.Data); }
                finally { updating = false; }
                args.Handled = true;
            }
        };
        return textBox;
    }

    private void NotifyCompoundChanged()
    {
        if (current is null) return;
        updating = true;
        try
        {
            current.CalculateValue();
            current.CalculateDescriptor();
            current.Tab?.Parent.SetIsDirty(true);
            current.Parent?.NotifyChain(nameof(ChunkViewModel.Data));
        }
        finally
        {
            updating = false;
        }
    }

    private void ApplyValue(ChunkViewModel chunk, IRedType value)
    {
        updating = true;
        try
        {
            chunk.Data = chunk.Data is CVariant && value is not CVariant
                ? new CVariant { Value = value }
                : value;
        }
        finally
        {
            updating = false;
        }
    }

    public static IRedType? UnwrapData(IRedType? data) =>
        data is CVariant variant ? variant.Value : data;

    public static CRUID GenerateRandomCruid()
    {
        Span<byte> bytes = stackalloc byte[8];
        ulong value;
        do
        {
            RandomNumberGenerator.Fill(bytes);
            value = BitConverter.ToUInt64(bytes);
        } while (value == 0);
        return (CRUID)value;
    }

    private static string FormatDepotPath(ResourcePath path) =>
        path.GetResolvedText() ?? ((ulong)path == 0 ? "" : ((ulong)path).ToString(CultureInfo.InvariantCulture));

    public static IRedType? CreateRedRef(Type refType, ResourcePath depotPath, InternalEnums.EImportFlags flags) =>
        System.Activator.CreateInstance(refType, depotPath, flags) as IRedType;

    public static bool IsEditableType(IRedType? data) => UnwrapData(data) is
        CBool or IRedEnum or IRedBitField or IRedRef or FixedPoint or
        Vector2 or Vector3 or Vector4 or Quaternion or EulerAngles or WorldPosition or
        CName or CString or ResourcePath or NodeRef or TweakDBID or CRUID or CDateTime or LocalizationString or CColor or
        CFloat or CDouble or CInt8 or CInt16 or CInt32 or CInt64 or
        CUInt8 or CUInt16 or CUInt32 or CUInt64;

    public static string FormatEditableText(IRedType data) => data switch
    {
        CVariant { Value: { } v } => FormatEditableText(v),
        IRedRef redRef => FormatDepotPath(redRef.DepotPath),
        CName cn => cn.GetResolvedText() ?? ((ulong)cn).ToString(CultureInfo.InvariantCulture),
        CString cs => cs.GetString() ?? "",
        ResourcePath rp => FormatDepotPath(rp),
        NodeRef nr => nr.GetResolvedText() ?? ((ulong)nr).ToString(CultureInfo.InvariantCulture),
        TweakDBID tid => tid.GetResolvedText() ?? ((ulong)tid).ToString(CultureInfo.InvariantCulture),
        CRUID cr => ((ulong)cr).ToString(CultureInfo.InvariantCulture),
        CDateTime dt => ((DateTime)dt).ToString("O", CultureInfo.InvariantCulture),
        LocalizationString ls => ls.Value ?? "",
        CColor c => $"#{(byte)c.Red:X2}{(byte)c.Green:X2}{(byte)c.Blue:X2}{(byte)c.Alpha:X2}",
        IRedBitField bf => bf.ToString() ?? "",
        FixedPoint fp => ((float)fp).ToString("G9", CultureInfo.InvariantCulture),
        CFloat f => ((float)f).ToString(CultureInfo.InvariantCulture),
        CDouble d => ((double)d).ToString(CultureInfo.InvariantCulture),
        CInt8 v => ((sbyte)v).ToString(CultureInfo.InvariantCulture),
        CInt16 v => ((short)v).ToString(CultureInfo.InvariantCulture),
        CInt32 v => ((int)v).ToString(CultureInfo.InvariantCulture),
        CInt64 v => ((long)v).ToString(CultureInfo.InvariantCulture),
        CUInt8 v => ((byte)v).ToString(CultureInfo.InvariantCulture),
        CUInt16 v => ((ushort)v).ToString(CultureInfo.InvariantCulture),
        CUInt32 v => ((uint)v).ToString(CultureInfo.InvariantCulture),
        CUInt64 v => ((ulong)v).ToString(CultureInfo.InvariantCulture),
        _ => data.ToString() ?? ""
    };

    public static bool TryParseEditableValue(IRedType currentData, string text, out IRedType result)
    {
        if (currentData is CVariant { Value: { } innerData })
        {
            if (TryParseEditableValue(innerData, text, out var parsedInner))
            {
                result = new CVariant { Value = parsedInner };
                return true;
            }
            result = currentData;
            return false;
        }
        switch (currentData)
        {
            case CName:
                result = ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cnHash) && text.All(char.IsDigit)
                    ? (CName)cnHash
                    : (CName)text;
                return true;
            case CString:
                result = (CString)text;
                return true;
            case IRedRef redRef:
                var nextPath = ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var refHash) && text.All(char.IsDigit)
                    ? (ResourcePath)refHash
                    : (ResourcePath)text;
                result = RedTypeManager.CreateRedType(redRef.GetType(), nextPath, redRef.Flags);
                return true;
            case ResourcePath:
                result = ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rpHash) && text.All(char.IsDigit)
                    ? (ResourcePath)rpHash
                    : (ResourcePath)text;
                return true;
            case NodeRef:
                result = ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nrHash) && text.All(char.IsDigit)
                    ? (NodeRef)nrHash
                    : (NodeRef)text;
                return true;
            case TweakDBID:
                result = ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tidHash) && text.All(char.IsDigit)
                    ? (TweakDBID)tidHash
                    : (TweakDBID)text;
                return true;
            case CRUID when ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cruidVal):
                result = (CRUID)cruidVal;
                return true;
            case CDateTime when DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtVal):
                result = (CDateTime)dtVal;
                return true;
            case LocalizationString ls:
                result = new LocalizationString { Unk1 = ls.Unk1, Value = text };
                return true;
            case CColor when TryParseColor(text, out var colorVal):
                result = colorVal;
                return true;
            case IRedBitField bf:
                try
                {
                    result = CBitField.Parse(bf.GetInnerType(), text);
                    return true;
                }
                catch
                {
                    result = currentData;
                    return false;
                }
            case FixedPoint when float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fpVal):
                result = (FixedPoint)fpVal;
                return true;
            case CFloat when float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f):
                result = (CFloat)f;
                return true;
            case CDouble when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d):
                result = (CDouble)d;
                return true;
            case CInt8 when sbyte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i8):
                result = (CInt8)i8;
                return true;
            case CInt16 when short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i16):
                result = (CInt16)i16;
                return true;
            case CInt32 when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i32):
                result = (CInt32)i32;
                return true;
            case CInt64 when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i64):
                result = (CInt64)i64;
                return true;
            case CUInt8 when byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u8):
                result = (CUInt8)u8;
                return true;
            case CUInt16 when ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u16):
                result = (CUInt16)u16;
                return true;
            case CUInt32 when uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u32):
                result = (CUInt32)u32;
                return true;
            case CUInt64 when ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u64):
                result = (CUInt64)u64;
                return true;
            default:
                result = currentData;
                return false;
        }
    }

    private static bool TryParseColor(string text, out CColor color)
    {
        var hex = text.Trim().TrimStart('#');
        if (hex.Length == 6) hex += "FF";
        if (hex.Length == 8 &&
            byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) &&
            byte.TryParse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a))
        {
            color = new CColor { Red = r, Green = g, Blue = b, Alpha = a };
            return true;
        }
        color = new CColor();
        return false;
    }
}
