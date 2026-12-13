using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.App.ViewModels.Tools.EditorDifficultyLevel;
using WolvenKit.Common;
using WolvenKit.Common.Services;

namespace WolvenKit.Desktop;

/// <summary>
/// Minimal Avalonia panel bound directly to upstream-ported TweakBrowserViewModel.
/// </summary>
public sealed class TweakBrowserView : UserControl
{
    private static readonly FontFamily MonoFont = new("Menlo, Consolas, monospace");
    private TweakBrowserViewModel? vm;
    private Func<string?>? getGameRoot;
    private Func<string?>? getProjectRoot;
    private Action<string>? onStatus;
    private Action<string>? onError;
    private Action? onProjectChanged;

    private readonly TextBox searchBox;
    private readonly ComboBox typeCombo;
    private readonly CheckBox inlineCheck;
    private readonly CheckBox unresolvedCheck;
    private readonly Button loadBtn;
    private readonly Button yamlBtn;
    private readonly Button copyNameBtn;
    private readonly TextBlock statusText;
    private readonly TabItem recordsTab;
    private readonly TabItem flatsTab;
    private readonly TabItem queriesTab;
    private readonly TabItem groupTagsTab;
    private readonly ListBox recordsList;
    private readonly ListBox flatsList;
    private readonly ListBox queriesList;
    private readonly ListBox groupTagsList;
    private readonly TreeView inspectTree;

    public TweakBrowserView()
    {
        searchBox = new TextBox { PlaceholderText = "Search TweakDB name, decimal ID, or hex…", MinWidth = 220 };
        typeCombo = new ComboBox { MinWidth = 150, PlaceholderText = "All record types" };
        inlineCheck = new CheckBox { Content = "Inline", VerticalAlignment = VerticalAlignment.Center };
        unresolvedCheck = new CheckBox { Content = "Unresolved", VerticalAlignment = VerticalAlignment.Center };
        loadBtn = new Button { Content = "Load TweakDB", Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White };
        yamlBtn = new Button { Content = "Export TweakXL YAML", IsEnabled = false };
        copyNameBtn = new Button { Content = "Copy ID", IsEnabled = false };
        statusText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };

        recordsList = BuildEntryList();
        flatsList = BuildEntryList();
        queriesList = BuildEntryList();
        groupTagsList = BuildEntryList();

        recordsTab = new TabItem { Header = "Records (0)", Content = recordsList };
        flatsTab = new TabItem { Header = "Flats (0)", Content = flatsList };
        queriesTab = new TabItem { Header = "Queries (0)", Content = queriesList };
        groupTagsTab = new TabItem { Header = "GroupTags (0)", Content = groupTagsList };

        var tabs = new TabControl { ItemsSource = new[] { recordsTab, flatsTab, queriesTab, groupTagsTab } };

        inspectTree = new TreeView
        {
            ItemTemplate = new FuncTreeDataTemplate<ChunkViewModel>(
                (chunk, _) =>
                {
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,150,*"), MinHeight = 24 };
                    var name = new TextBlock { Text = chunk?.DisplayName ?? "", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                    var type = new TextBlock { Text = chunk?.Type ?? "", FontFamily = MonoFont, FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                    var val = new SelectableTextBlock { Text = chunk?.Value ?? "", FontFamily = MonoFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(type, 1);
                    Grid.SetColumn(val, 2);
                    grid.Children.Add(name);
                    grid.Children.Add(type);
                    grid.Children.Add(val);
                    return grid;
                },
                chunk => chunk.TVProperties)
        };

        var controls = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        controls.Children.Add(loadBtn);
        controls.Children.Add(new Border { Width = 6 });
        controls.Children.Add(searchBox);
        controls.Children.Add(new Border { Width = 6 });
        controls.Children.Add(typeCombo);
        controls.Children.Add(new Border { Width = 8 });
        controls.Children.Add(inlineCheck);
        controls.Children.Add(new Border { Width = 8 });
        controls.Children.Add(unresolvedCheck);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(copyNameBtn);
        actions.Children.Add(yamlBtn);
        actions.Children.Add(statusText);

        var split = new Grid { RowDefinitions = new RowDefinitions("2*,6,*") };
        Grid.SetRow(tabs, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brush.Parse("#3B3E45") };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(inspectTree, 2);
        split.Children.Add(tabs);
        split.Children.Add(splitter);
        split.Children.Add(inspectTree);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(10) };
        Grid.SetRow(controls, 0);
        Grid.SetRow(split, 1);
        Grid.SetRow(actions, 2);
        root.Children.Add(controls);
        root.Children.Add(split);
        root.Children.Add(actions);
        Content = root;

        loadBtn.Click += async (_, _) => await TriggerLoadAsync();
        searchBox.TextChanged += (_, _) => { if (vm is not null) vm.SearchText = searchBox.Text ?? ""; };
        typeCombo.SelectionChanged += (_, _) => { if (vm is not null) vm.SelectedRecordType = typeCombo.SelectedItem as string ?? ""; };
        inlineCheck.IsCheckedChanged += (_, _) => { if (vm is not null) vm.ShowInlineEntries = inlineCheck.IsChecked == true; };
        unresolvedCheck.IsCheckedChanged += (_, _) => { if (vm is not null) vm.ShowNonResolvableEntries = unresolvedCheck.IsChecked == true; };

        recordsList.SelectionChanged += (_, _) =>
        {
            if (vm is null) return;
            vm.SelectedRecordEntry = recordsList.SelectedItem as TweakBrowserViewModel.TweakEntry;
            inspectTree.ItemsSource = vm.SelectedRecord;
            yamlBtn.IsEnabled = vm.SelectedRecordEntry is not null;
            copyNameBtn.IsEnabled = vm.SelectedRecordEntry is not null;
        };
        flatsList.SelectionChanged += (_, _) =>
        {
            if (vm is null) return;
            vm.SelectedFlatEntry = flatsList.SelectedItem as TweakBrowserViewModel.TweakEntry;
            inspectTree.ItemsSource = vm.SelectedFlat;
            yamlBtn.IsEnabled = false;
            copyNameBtn.IsEnabled = vm.SelectedFlatEntry is not null;
        };
        queriesList.SelectionChanged += (_, _) =>
        {
            if (vm is null) return;
            vm.SelectedQueryEntry = queriesList.SelectedItem as TweakBrowserViewModel.TweakEntry;
            inspectTree.ItemsSource = vm.SelectedQuery;
            yamlBtn.IsEnabled = false;
            copyNameBtn.IsEnabled = vm.SelectedQueryEntry is not null;
        };
        groupTagsList.SelectionChanged += (_, _) =>
        {
            if (vm is null) return;
            vm.SelectedGroupTagEntry = groupTagsList.SelectedItem as TweakBrowserViewModel.TweakEntry;
            inspectTree.ItemsSource = vm.SelectedGroupTag is { } tag ? new[] { tag } : Array.Empty<ChunkViewModel>();
            yamlBtn.IsEnabled = false;
            copyNameBtn.IsEnabled = vm.SelectedGroupTagEntry is not null;
        };

        copyNameBtn.Click += async (_, _) =>
        {
            var text = vm?.SelectedRecordEntry?.DisplayName
                ?? vm?.SelectedFlatEntry?.DisplayName
                ?? vm?.SelectedQueryEntry?.DisplayName
                ?? vm?.SelectedGroupTagEntry?.DisplayName;
            if (!string.IsNullOrEmpty(text) && TopLevel.GetTopLevel(this)?.Clipboard is { } cb)
            {
                await cb.SetTextAsync(text);
                onStatus?.Invoke($"Copied TweakDB ID: {text}");
            }
        };

        yamlBtn.Click += (_, _) =>
        {
            if (vm is null) return;
            try
            {
                var projectRoot = getProjectRoot?.Invoke();
                if (string.IsNullOrWhiteSpace(projectRoot))
                {
                    onError?.Invoke("Open or create a project before exporting TweakXL YAML.");
                    return;
                }
                var outPath = vm.ConvertToYaml(projectRoot);
                if (outPath is not null)
                {
                    onProjectChanged?.Invoke();
                    onStatus?.Invoke($"Exported TweakXL YAML: {Path.GetFileName(outPath)}");
                }
            }
            catch (Exception ex) { onError?.Invoke($"TweakXL export failed: {ex.Message}"); }
        };
    }

    private static ListBox BuildEntryList() => new()
    {
        Background = Brushes.Transparent,
        ItemTemplate = new FuncDataTemplate<TweakBrowserViewModel.TweakEntry>((entry, _) =>
            new TextBlock
            {
                Text = entry?.DisplayName ?? "",
                FontFamily = MonoFont,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            })
    };

    public void Connect(
        TweakBrowserViewModel viewModel,
        Func<string?> gameRootProvider,
        Func<string?> projectRootProvider,
        Action<string> reportStatus,
        Action<string> reportError,
        Action refreshProject)
    {
        if (vm is not null) vm.PropertyChanged -= OnVmChanged;
        vm = viewModel;
        getGameRoot = gameRootProvider;
        getProjectRoot = projectRootProvider;
        onStatus = reportStatus;
        onError = reportError;
        onProjectChanged = refreshProject;
        vm.PropertyChanged += OnVmChanged;
        SyncLists();
    }

    public async Task TriggerLoadAsync()
    {
        if (vm is null) return;
        loadBtn.IsEnabled = false;
        statusText.Text = "Loading TweakDB…";
        try
        {
            var gameRoot = getGameRoot?.Invoke();
            var ok = await vm.LoadTweakDBAsync(gameRoot);
            statusText.Text = ok ? "TweakDB loaded." : "Select a Cyberpunk 2077 installation (r6/cache/tweakdb.bin) first.";
        }
        catch (Exception ex)
        {
            statusText.Text = ex.Message;
            onError?.Invoke($"Load TweakDB failed: {ex.Message}");
        }
        finally
        {
            loadBtn.IsEnabled = true;
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TweakBrowserViewModel.Records)
            or nameof(TweakBrowserViewModel.Flats)
            or nameof(TweakBrowserViewModel.Queries)
            or nameof(TweakBrowserViewModel.GroupTags)
            or nameof(TweakBrowserViewModel.RecordTypes)
            or nameof(TweakBrowserViewModel.IsLoading))
        {
            if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                Avalonia.Threading.Dispatcher.UIThread.Post(SyncLists);
            else
                SyncLists();
        }
    }

    private void SyncLists()
    {
        if (vm is null) return;
        recordsTab.Header = vm.RecordsHeader;
        flatsTab.Header = vm.FlatsHeader;
        queriesTab.Header = vm.QueriesHeader;
        groupTagsTab.Header = vm.GroupTagsHeader;
        recordsList.ItemsSource = vm.Records;
        flatsList.ItemsSource = vm.Flats;
        queriesList.ItemsSource = vm.Queries;
        groupTagsList.ItemsSource = vm.GroupTags;
        if (!ReferenceEquals(typeCombo.ItemsSource, vm.RecordTypes))
            typeCombo.ItemsSource = vm.RecordTypes;
    }
}

/// <summary>
/// Minimal Avalonia panel bound directly to upstream-ported LocKeyBrowserViewModel.
/// </summary>
public sealed class LocKeyBrowserView : UserControl
{
    private static readonly FontFamily MonoFont = new("Menlo, Consolas, monospace");
    private LocKeyBrowserViewModel? vm;
    private Action<string>? onStatus;

    private readonly TextBox searchBox;
    private readonly Button refreshBtn;
    private readonly Button copyPrimaryBtn;
    private readonly Button copySecondaryBtn;
    private readonly TextBlock statusText;
    private readonly ListBox list;
    private readonly TextBox contentBox;

    public LocKeyBrowserView()
    {
        searchBox = new TextBox { PlaceholderText = "Search LocKeys (supports key: or value: prefix)…" };
        refreshBtn = new Button { Content = "Refresh" };
        copyPrimaryBtn = new Button { Content = "Copy PrimaryKey", IsEnabled = false };
        copySecondaryBtn = new Button { Content = "Copy SecondaryKey", IsEnabled = false };
        statusText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };

        list = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<LocKeyViewModel>((item, _) =>
            {
                var panel = new StackPanel { Spacing = 2 };
                panel.Children.Add(new TextBlock
                {
                    Text = $"{item?.PrimaryKey}  ·  {item?.SecondaryKey}",
                    FontFamily = MonoFont,
                    FontSize = 12,
                    Foreground = Brush.Parse("#7FB4FF"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                panel.Children.Add(new TextBlock
                {
                    Text = item?.Content ?? "",
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                return panel;
            })
        };

        contentBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 90,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        Grid.SetColumn(searchBox, 0);
        Grid.SetColumn(refreshBtn, 1);
        refreshBtn.Margin = new Thickness(6, 0, 0, 0);
        top.Children.Add(searchBox);
        top.Children.Add(refreshBtn);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(copyPrimaryBtn);
        actions.Children.Add(copySecondaryBtn);
        actions.Children.Add(statusText);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(10) };
        Grid.SetRow(top, 0);
        Grid.SetRow(list, 1);
        Grid.SetRow(contentBox, 2);
        Grid.SetRow(actions, 3);
        root.Children.Add(top);
        root.Children.Add(list);
        root.Children.Add(contentBox);
        root.Children.Add(actions);
        Content = root;

        searchBox.TextChanged += (_, _) => { if (vm is not null) vm.SearchText = searchBox.Text ?? ""; };
        refreshBtn.Click += (_, _) => vm?.SetupLocKeys();
        list.SelectionChanged += (_, _) =>
        {
            if (vm is null) return;
            vm.SelectedLocKey = list.SelectedItem as LocKeyViewModel;
            contentBox.Text = vm.SelectedContent;
            copyPrimaryBtn.IsEnabled = vm.SelectedLocKey is not null;
            copySecondaryBtn.IsEnabled = !string.IsNullOrEmpty(vm.SelectedSecondaryKey);
        };
        copyPrimaryBtn.Click += async (_, _) =>
        {
            if (!string.IsNullOrEmpty(vm?.SelectedPrimaryKey) && TopLevel.GetTopLevel(this)?.Clipboard is { } cb)
            {
                await cb.SetTextAsync(vm.SelectedPrimaryKey);
                onStatus?.Invoke($"Copied PrimaryKey: {vm.SelectedPrimaryKey}");
            }
        };
        copySecondaryBtn.Click += async (_, _) =>
        {
            if (!string.IsNullOrEmpty(vm?.SelectedSecondaryKey) && TopLevel.GetTopLevel(this)?.Clipboard is { } cb)
            {
                await cb.SetTextAsync(vm.SelectedSecondaryKey);
                onStatus?.Invoke($"Copied SecondaryKey: {vm.SelectedSecondaryKey}");
            }
        };
    }

    public void Connect(LocKeyBrowserViewModel viewModel, Action<string> reportStatus)
    {
        if (vm is not null) vm.PropertyChanged -= OnVmChanged;
        vm = viewModel;
        onStatus = reportStatus;
        vm.PropertyChanged += OnVmChanged;
        Sync();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LocKeyBrowserViewModel.LocKeys) or nameof(LocKeyBrowserViewModel.StatusText))
        {
            if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                Avalonia.Threading.Dispatcher.UIThread.Post(Sync);
            else
                Sync();
        }
    }

    private void Sync()
    {
        if (vm is null) return;
        list.ItemsSource = vm.LocKeys;
        statusText.Text = vm.StatusText;
    }
}

/// <summary>
/// Minimal Avalonia panel bound directly to LogViewModel.
/// </summary>
public sealed class LogToolView : UserControl
{
    private static readonly FontFamily MonoFont = new("Menlo, Consolas, monospace");
    private LogViewModel? vm;

    private readonly TextBox searchBox;
    private readonly ListBox list;
    private readonly TextBlock summaryText;

    public LogToolView()
    {
        searchBox = new TextBox { PlaceholderText = "Filter log messages…", MinWidth = 200 };
        summaryText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };

        var debugCb = new CheckBox { Content = "Debug", IsChecked = false };
        var infoCb = new CheckBox { Content = "Info", IsChecked = true };
        var okCb = new CheckBox { Content = "Success", IsChecked = true };
        var warnCb = new CheckBox { Content = "Warn", IsChecked = true };
        var errCb = new CheckBox { Content = "Error", IsChecked = true };
        var clearBtn = new Button { Content = "Clear" };

        list = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<AppLogEntry>((entry, _) =>
                new SelectableTextBlock
                {
                    Text = entry?.FormattedLine ?? "",
                    FontFamily = MonoFont,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = entry?.Level switch
                    {
                        AppLogLevel.Error => Brush.Parse("#FF8A93"),
                        AppLogLevel.Warning => Brush.Parse("#FFD479"),
                        AppLogLevel.Success => Brush.Parse("#8BE0A4"),
                        AppLogLevel.Debug => Brush.Parse("#8F97A6"),
                        _ => Brush.Parse("#ECEEF1")
                    }
                })
        };

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        toolbar.Children.Add(searchBox);
        foreach (var cb in new[] { debugCb, infoCb, okCb, warnCb, errCb })
        {
            cb.Margin = new Thickness(8, 0, 0, 0);
            toolbar.Children.Add(cb);
        }
        clearBtn.Margin = new Thickness(10, 0, 0, 0);
        toolbar.Children.Add(clearBtn);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(10) };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(list, 1);
        Grid.SetRow(summaryText, 2);
        root.Children.Add(toolbar);
        root.Children.Add(list);
        root.Children.Add(summaryText);
        Content = root;

        void UpdateLevels()
        {
            if (vm is null) return;
            vm.FilterByLevel =
            [
                debugCb.IsChecked == true,
                infoCb.IsChecked == true,
                okCb.IsChecked == true,
                warnCb.IsChecked == true,
                errCb.IsChecked == true
            ];
        }

        searchBox.TextChanged += (_, _) => { if (vm is not null) vm.SearchText = searchBox.Text ?? ""; };
        debugCb.IsCheckedChanged += (_, _) => UpdateLevels();
        infoCb.IsCheckedChanged += (_, _) => UpdateLevels();
        okCb.IsCheckedChanged += (_, _) => UpdateLevels();
        warnCb.IsCheckedChanged += (_, _) => UpdateLevels();
        errCb.IsCheckedChanged += (_, _) => UpdateLevels();
        clearBtn.Click += (_, _) => vm?.Clear();
    }

    public void Connect(LogViewModel viewModel)
    {
        if (vm is not null) vm.PropertyChanged -= OnVmChanged;
        vm = viewModel;
        vm.PropertyChanged += OnVmChanged;
        list.ItemsSource = vm.Entries;
        summaryText.Text = vm.Summary;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LogViewModel.Summary) && vm is not null)
        {
            if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (vm is not null) summaryText.Text = vm.Summary; });
            else
                summaryText.Text = vm.Summary;
        }
    }
}

/// <summary>
/// Application settings dialog bound directly to upstream ISettingsManager.
/// </summary>
public sealed class SettingsDialog : Avalonia.Controls.Window
{
    public SettingsDialog(ISettingsManager settings, ILocKeyService locKeyService)
    {
        Title = "Settings";
        Width = 520;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush.Parse("#25272C");

        var modderNameBox = new TextBox { Text = settings.ModderName ?? "" };
        var modderEmailBox = new TextBox { Text = settings.ModderEmail ?? "" };
        var langCombo = new ComboBox
        {
            ItemsSource = Enum.GetValues<EGameLanguage>(),
            SelectedItem = settings.GameLanguage,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var difficultyCombo = new ComboBox
        {
            ItemsSource = Enum.GetValues<EditorDifficultyLevel>(),
            SelectedItem = settings.DefaultEditorDifficultyLevel,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var authorSubfolderCb = new CheckBox { Content = "Use author name as subfolder for scripts & tweaks", IsChecked = settings.UseAuthorNameAsSubfolder };
        var cnameHexCb = new CheckBox { Content = "Show CName as hex", IsChecked = settings.ShowCNameAsHex };
        var resPathHexCb = new CheckBox { Content = "Show ResourcePath as hex", IsChecked = settings.ShowResourcePathAsHex };
        var nodeRefHexCb = new CheckBox { Content = "Show NodeRef as hex", IsChecked = settings.ShowNodeRefAsHex };
        var tweakHexCb = new CheckBox { Content = "Show TweakDBID as hex", IsChecked = settings.ShowTweakDBIDAsHex };
        var treeGroupsCb = new CheckBox { Content = "Group large CR2W arrays in TreeView", IsChecked = settings.TreeViewGroups };
        var verboseLogCb = new CheckBox { Content = "Show verbose log output", IsChecked = settings.ShowVerboseLogOutput };

        var saveBtn = new Button { Content = "Save", IsDefault = true, Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        saveBtn.Click += (_, _) =>
        {
            settings.ModderName = string.IsNullOrWhiteSpace(modderNameBox.Text) ? null : modderNameBox.Text.Trim();
            settings.ModderEmail = string.IsNullOrWhiteSpace(modderEmailBox.Text) ? null : modderEmailBox.Text.Trim();
            if (langCombo.SelectedItem is EGameLanguage lang)
            {
                settings.GameLanguage = lang;
                locKeyService.Language = lang;
            }
            if (difficultyCombo.SelectedItem is EditorDifficultyLevel diff)
                settings.DefaultEditorDifficultyLevel = diff;
            settings.UseAuthorNameAsSubfolder = authorSubfolderCb.IsChecked == true;
            settings.ShowCNameAsHex = cnameHexCb.IsChecked == true;
            settings.ShowResourcePathAsHex = resPathHexCb.IsChecked == true;
            settings.ShowNodeRefAsHex = nodeRefHexCb.IsChecked == true;
            settings.ShowTweakDBIDAsHex = tweakHexCb.IsChecked == true;
            settings.TreeViewGroups = treeGroupsCb.IsChecked == true;
            settings.ShowVerboseLogOutput = verboseLogCb.IsChecked == true;
            settings.Save();
            Close();
        };
        cancelBtn.Click += (_, _) => Close();

        var form = new StackPanel { Spacing = 8 };
        form.Children.Add(new TextBlock { Text = "Modder Name", FontSize = 12, Foreground = Brush.Parse("#AEB5C0") });
        form.Children.Add(modderNameBox);
        form.Children.Add(new TextBlock { Text = "Modder Email", FontSize = 12, Foreground = Brush.Parse("#AEB5C0") });
        form.Children.Add(modderEmailBox);
        form.Children.Add(new TextBlock { Text = "Game Language (LocKey Browser)", FontSize = 12, Foreground = Brush.Parse("#AEB5C0") });
        form.Children.Add(langCombo);
        form.Children.Add(new TextBlock { Text = "Default Editor Difficulty Level", FontSize = 12, Foreground = Brush.Parse("#AEB5C0") });
        form.Children.Add(difficultyCombo);
        form.Children.Add(authorSubfolderCb);
        form.Children.Add(cnameHexCb);
        form.Children.Add(resPathHexCb);
        form.Children.Add(nodeRefHexCb);
        form.Children.Add(tweakHexCb);
        form.Children.Add(treeGroupsCb);
        form.Children.Add(verboseLogCb);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { cancelBtn, saveBtn }
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(16) };
        var scroll = new ScrollViewer { Content = form };
        Grid.SetRow(scroll, 0);
        Grid.SetRow(buttons, 1);
        root.Children.Add(scroll);
        root.Children.Add(buttons);
        Content = root;
    }
}
