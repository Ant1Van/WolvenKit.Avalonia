using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Scripting;
using WolvenKit.Modkit.Scripting;

namespace WolvenKit.Desktop;

/// <summary>
/// Minimal Avalonia Scripts panel bound directly to upstream-ported ScriptManagerViewModel,
/// AppScriptService, and WScriptDocumentViewModel.
/// </summary>
public sealed class ScriptManagerView : UserControl
{
    private ScriptManagerViewModel? vm;
    private AppScriptService? scriptService;
    private WScriptDocumentViewModel? activeDocument;
    private Action<string>? onStatus;
    private Action<string>? onError;
    private Action? onProjectChanged;

    private readonly Button refreshBtn;
    private readonly Button newBtn;
    private readonly Button saveBtn;
    private readonly Button runBtn;
    private readonly Button stopBtn;
    private readonly Button reloadUiBtn;
    private readonly Button deleteBtn;
    private readonly TextBox newScriptNameBox;
    private readonly ListBox scriptsList;
    private readonly TextBox codeEditor;
    private readonly TextBlock headerText;
    private readonly TextBlock statusText;
    private bool loadingEditor;

    public ScriptManagerView()
    {
        refreshBtn = new Button { Content = "Refresh" };
        newScriptNameBox = new TextBox { PlaceholderText = "new_script.wscript", MinWidth = 150 };
        newBtn = new Button { Content = "+ New" };
        saveBtn = new Button { Content = "Save", IsEnabled = false };
        runBtn = new Button { Content = "Run", Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White };
        stopBtn = new Button { Content = "Stop", IsEnabled = false };
        reloadUiBtn = new Button { Content = "Reload UI Scripts" };
        deleteBtn = new Button { Content = "Delete", IsEnabled = false };

        headerText = new TextBlock
        {
            Text = "Scratch WScript (or select a script above)",
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 4)
        };
        statusText = new TextBlock
        {
            Text = "Ready. Output appears in the Log tab.",
            FontSize = 12,
            Foreground = Brush.Parse("#AEB5C0"),
            Margin = new Thickness(0, 6, 0, 0)
        };

        scriptsList = new ListBox
        {
            Background = Brushes.Transparent,
            SelectionMode = SelectionMode.Single,
            ItemTemplate = new FuncDataTemplate<ScriptFileViewModel>((item, _) =>
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                var enabledCheck = new CheckBox
                {
                    IsChecked = item.Enabled,
                    IsVisible = item.CanEnable,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                enabledCheck.IsCheckedChanged += (_, _) => item.Enabled = enabledCheck.IsChecked == true;

                var name = new TextBlock
                {
                    Text = item.Name,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                var badge = new TextBlock
                {
                    Text = $"{item.Source} / {item.Type}",
                    FontSize = 11,
                    Foreground = Brush.Parse("#AEB5C0"),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(enabledCheck, 0);
                Grid.SetColumn(name, 1);
                Grid.SetColumn(badge, 2);
                row.Children.Add(enabledCheck);
                row.Children.Add(name);
                row.Children.Add(badge);
                return row;
            })
        };

        codeEditor = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Menlo, Consolas, Monospace"),
            FontSize = 12,
            Text = "// WScript (V8) — available globals: wkit, logger\nlogger.Info(`WolvenKit ${wkit.ProgramVersion()} — FNV1A64: ${wkit.HashString('base\\\\sound\\\\soundbanks\\\\sfx_container.opusinfo', 'fnv1a64')}`);\n"
        };

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var ctrl in new Control[] { refreshBtn, newScriptNameBox, newBtn, saveBtn, runBtn, stopBtn, reloadUiBtn, deleteBtn })
        {
            ctrl.Margin = new Thickness(0, 0, 6, 4);
            toolbar.Children.Add(ctrl);
        }

        var editorPane = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(headerText, 0);
        Grid.SetRow(codeEditor, 1);
        editorPane.Children.Add(headerText);
        editorPane.Children.Add(codeEditor);

        var split = new Grid { RowDefinitions = new RowDefinitions("*,6,2*") };
        Grid.SetRow(scriptsList, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brush.Parse("#3B3E45") };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(editorPane, 2);
        split.Children.Add(scriptsList);
        split.Children.Add(splitter);
        split.Children.Add(editorPane);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(10) };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(split, 1);
        Grid.SetRow(statusText, 2);
        root.Children.Add(toolbar);
        root.Children.Add(split);
        root.Children.Add(statusText);
        Content = root;

        refreshBtn.Click += (_, _) => RefreshList();
        newBtn.Click += (_, _) => CreateScript();
        saveBtn.Click += async (_, _) => await SaveActiveAsync();
        runBtn.Click += async (_, _) => await RunCurrentAsync();
        stopBtn.Click += (_, _) => scriptService?.Stop();
        reloadUiBtn.Click += (_, _) =>
        {
            scriptService?.RefreshUIScripts();
            statusText.Text = "Reloaded UI scripts.";
        };
        deleteBtn.Click += async (_, _) => await DeleteSelectedAsync();

        scriptsList.SelectionChanged += (_, _) => OpenSelectedScript();
        codeEditor.TextChanged += (_, _) =>
        {
            if (loadingEditor || activeDocument is null) return;
            activeDocument.Text = codeEditor.Text ?? "";
            activeDocument.SetIsDirty(true);
            UpdateHeaderAndButtons();
        };
        AttachedToVisualTree += (_, _) => RefreshList();
    }

    public void Connect(
        ScriptManagerViewModel managerVm,
        AppScriptService appScriptService,
        Action<string> reportStatus,
        Action<string> reportError,
        Action projectChanged)
    {
        if (scriptService is not null)
        {
            scriptService.PropertyChanged -= OnScriptServicePropertyChanged;
        }

        vm = managerVm;
        scriptService = appScriptService;
        onStatus = reportStatus;
        onError = reportError;
        onProjectChanged = projectChanged;
        scriptService.PropertyChanged += OnScriptServicePropertyChanged;
        RefreshList();
    }

    private void OnScriptServicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScriptService.IsRunning))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateHeaderAndButtons);
        }
    }

    private void RefreshList()
    {
        if (vm is null) return;
        vm.GetScriptFiles();
        var flat = vm.Scripts
            .OfType<ScriptDirectoryViewModel>()
            .SelectMany(d => d.Files)
            .OfType<ScriptFileViewModel>()
            .ToList();
        scriptsList.ItemsSource = flat;
        statusText.Text = $"{flat.Count} script(s) in {ISettingsManager.GetWScriptDir()}";
        UpdateHeaderAndButtons();
    }

    private void CreateScript()
    {
        if (vm is null) return;
        var name = string.IsNullOrWhiteSpace(newScriptNameBox.Text)
            ? $"script_{DateTime.Now:HHmmss}.wscript"
            : newScriptNameBox.Text.Trim();
        vm.AddScript(name, ScriptType.General);
        newScriptNameBox.Text = "";
        RefreshList();

        var createdName = name.EndsWith(".wscript", StringComparison.OrdinalIgnoreCase) ? name : $"{name}.wscript";
        if (scriptsList.ItemsSource is IEnumerable<ScriptFileViewModel> items)
        {
            var match = items.FirstOrDefault(s => s.Name.Equals(createdName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                scriptsList.SelectedItem = match;
            }
        }
    }

    private void OpenSelectedScript()
    {
        if (scriptService is null || scriptsList.SelectedItem is not ScriptFileViewModel item || !File.Exists(item.Path))
        {
            activeDocument = null;
            UpdateHeaderAndButtons();
            return;
        }

        activeDocument = new WScriptDocumentViewModel(item.Path, scriptService);
        loadingEditor = true;
        codeEditor.Text = activeDocument.Text;
        loadingEditor = false;
        UpdateHeaderAndButtons();
    }

    private async Task SaveActiveAsync()
    {
        if (activeDocument is null) return;
        try
        {
            activeDocument.Text = codeEditor.Text ?? "";
            await activeDocument.Save(new object());
            statusText.Text = $"Saved {Path.GetFileName(activeDocument.FilePath)}.";
            onStatus?.Invoke(statusText.Text);
        }
        catch (Exception ex)
        {
            onError?.Invoke($"Save script failed: {ex.Message}");
        }
        UpdateHeaderAndButtons();
    }

    private async Task RunCurrentAsync()
    {
        if (scriptService is null) return;
        var code = codeEditor.Text ?? "";
        if (string.IsNullOrWhiteSpace(code)) return;

        try
        {
            statusText.Text = "Running script…";
            UpdateHeaderAndButtons();
            await scriptService.ExecuteAsync(code);
            onProjectChanged?.Invoke();
            statusText.Text = "Script finished. See Log tab for output.";
            onStatus?.Invoke(statusText.Text);
        }
        catch (Exception ex)
        {
            statusText.Text = $"Script error: {ex.Message}";
            onError?.Invoke(statusText.Text);
        }
        finally
        {
            UpdateHeaderAndButtons();
        }
    }

    private async Task DeleteSelectedAsync()
    {
        if (vm is null || scriptsList.SelectedItem is not ScriptFileViewModel item) return;
        await vm.DeleteFile(item);
        if (activeDocument is not null && string.Equals(activeDocument.FilePath, item.Path, StringComparison.OrdinalIgnoreCase))
        {
            activeDocument = null;
        }
        RefreshList();
    }

    private void UpdateHeaderAndButtons()
    {
        var running = scriptService?.IsRunning == true;
        runBtn.IsEnabled = !running;
        stopBtn.IsEnabled = running;
        saveBtn.IsEnabled = activeDocument is not null && !activeDocument.IsReadOnly;
        deleteBtn.IsEnabled = scriptsList.SelectedItem is ScriptFileViewModel { CanDelete: true };

        if (activeDocument is not null)
        {
            var dirtyMark = activeDocument.IsDirty ? " *" : "";
            var apiCount = activeDocument.CompletionData.TryGetValue("wkit", out var methods) ? methods.Count : 0;
            headerText.Text = $"{Path.GetFileName(activeDocument.FilePath)}{dirtyMark}  (wkit: {apiCount} methods)";
        }
        else
        {
            headerText.Text = "Scratch WScript (select a script above or click + New to save)";
        }
    }
}
