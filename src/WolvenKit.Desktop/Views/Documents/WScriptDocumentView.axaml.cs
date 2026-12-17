using System;
using System.ComponentModel;
using System.Text;
using System.Xml;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Desktop.Views.Documents;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/Documents/WScriptDocumentView.xaml(.cs).
/// Hosts AvaloniaEdit with bundled JavaScript-DarkMode.xshd, host-object autocomplete, and Run/Debug/Stop/Reload UI.
/// </summary>
public partial class WScriptDocumentView : UserControl
{
    private static IHighlightingDefinition? s_jsDarkModeHighlighting;
    private WScriptDocumentViewModel? _vm;
    private CompletionWindow? _completionWindow;
    private bool _syncingDocument;

    public WScriptDocumentView()
    {
        InitializeComponent();

        ScriptTextEditor.Document = new TextDocument();
        ScriptTextEditor.SyntaxHighlighting = LoadJsDarkModeHighlighting();
        ScriptTextEditor.Document.TextChanged += OnEditorTextChanged;
        ScriptTextEditor.TextArea.TextEntered += OnTextAreaTextEntered;

        DataContextChanged += (_, _) => Attach(DataContext as WScriptDocumentViewModel);
    }

    public WScriptDocumentView(WScriptDocumentViewModel vm) : this()
    {
        DataContext = vm;
    }

    public static IHighlightingDefinition? LoadJsDarkModeHighlighting()
    {
        if (s_jsDarkModeHighlighting is not null)
            return s_jsDarkModeHighlighting;

        try
        {
            var uri = new Uri("avares://WolvenKit.Desktop/Assets/SyntaxHighlighting/JavaScript-DarkMode.xshd");
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                using var reader = XmlReader.Create(stream);
                s_jsDarkModeHighlighting = HighlightingLoader.Load(reader, HighlightingManager.Instance);
                return s_jsDarkModeHighlighting;
            }
        }
        catch
        {
            // Fallback to built-in JavaScript highlighting if available
        }

        return HighlightingManager.Instance.GetDefinition("JavaScript");
    }

    private void Attach(WScriptDocumentViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.RunCommand.CanExecuteChanged -= OnCommandStateChanged;
            _vm.StopCommand.CanExecuteChanged -= OnCommandStateChanged;
        }

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.RunCommand.CanExecuteChanged += OnCommandStateChanged;
            _vm.StopCommand.CanExecuteChanged += OnCommandStateChanged;
            SyncFromViewModel();
        }
        else
        {
            _syncingDocument = true;
            try { ScriptTextEditor.Document.Text = string.Empty; }
            finally { _syncingDocument = false; }
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(SyncFromViewModel);
    }

    private void OnCommandStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(UpdateToolbarState);
    }

    private void SyncFromViewModel()
    {
        if (_vm is null) return;

        if (ScriptTextEditor.Document.Text != _vm.Text)
        {
            _syncingDocument = true;
            try { ScriptTextEditor.Document.Text = _vm.Text ?? string.Empty; }
            finally { _syncingDocument = false; }
        }

        ScriptTextEditor.IsReadOnly = _vm.IsReadOnly;
        UpdateToolbarState();
    }

    private void UpdateToolbarState()
    {
        if (_vm is null) return;
        RunButton.IsVisible = _vm.IsNormalScript;
        DebugButton.IsVisible = _vm.IsNormalScript;
        StopButton.IsVisible = _vm.IsNormalScript;
        ReloadUIButton.IsVisible = _vm.IsUIScript;

        RunButton.IsEnabled = _vm.RunCommand.CanExecute(null);
        DebugButton.IsEnabled = _vm.DebugCommand.CanExecute(null);
        StopButton.IsEnabled = _vm.StopCommand.CanExecute(null);
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_syncingDocument || _vm is null) return;
        var text = ScriptTextEditor.Document.Text;
        if (_vm.Text != text)
        {
            _vm.Text = text;
            _vm.SetIsDirty(true);
        }
    }

    private void OnTextAreaTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_vm is null) return;
        _vm.SetIsDirty(true);
        if (e.Text == ".")
            ShowCompletionWindow();
    }

    private string GetCurrentVarNameBeforeDot()
    {
        var caretOffset = ScriptTextEditor.TextArea.Caret.Offset;
        if (caretOffset < 2) return string.Empty;
        var line = ScriptTextEditor.Document.GetLineByOffset(caretOffset);
        var relEnd = caretOffset - line.Offset - 2;
        if (relEnd < 0) return string.Empty;
        var lineText = ScriptTextEditor.Document.GetText(line);
        var sb = new StringBuilder();
        for (var i = Math.Min(relEnd, lineText.Length - 1); i >= 0; i--)
        {
            if (!char.IsLetterOrDigit(lineText[i]) && lineText[i] != '_')
                break;
            sb.Insert(0, lineText[i]);
        }
        return sb.ToString();
    }

    private void ShowCompletionWindow()
    {
        if (_vm is null) return;
        var varName = GetCurrentVarNameBeforeDot();
        if (!_vm.CompletionData.TryGetValue(varName, out var entries) || entries.Count == 0)
            return;

        _completionWindow = new CompletionWindow(ScriptTextEditor.TextArea);
        foreach (var (name, desc) in entries)
            _completionWindow.CompletionList.CompletionData.Add(new WScriptCompletionData(name, desc));
        _completionWindow.Closed += (_, _) => _completionWindow = null;
        _completionWindow.Show();
    }

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.RunCommand.CanExecute(null) == true)
            _vm.RunCommand.Execute(null);
    }

    private void OnDebugClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.DebugCommand.CanExecute(null) == true)
            _vm.DebugCommand.Execute(null);
    }

    private void OnStopClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.StopCommand.CanExecute(null) == true)
            _vm.StopCommand.Execute(null);
    }

    private void OnReloadUIClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.ReloadUICommand.CanExecute(null) == true)
            _vm.ReloadUICommand.Execute(null);
    }

    private void OnUndoClick(object? sender, RoutedEventArgs e) => ScriptTextEditor.Undo();
    private void OnRedoClick(object? sender, RoutedEventArgs e) => ScriptTextEditor.Redo();
    private void OnCutClick(object? sender, RoutedEventArgs e) => ScriptTextEditor.Cut();
    private void OnCopyClick(object? sender, RoutedEventArgs e) => ScriptTextEditor.Copy();
    private void OnPasteClick(object? sender, RoutedEventArgs e) => ScriptTextEditor.Paste();

    private sealed class WScriptCompletionData : ICompletionData
    {
        public WScriptCompletionData(string text, string? description)
        {
            Text = text;
            Description = description;
        }

        public IImage? Image => null;
        public string Text { get; }
        public object Content => Text;
        public object? Description { get; }
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(completionSegment, Text);
        }
    }
}
