using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog.Core;
using Serilog.Events;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Scripting;
using WolvenKit.Core;
using WolvenKit.Core.Interfaces;
using WolvenKit.Modkit.Scripting;

namespace WolvenKit.App.ViewModels.Tools;

public enum AppLogLevel
{
    Debug = 0,
    Info = 1,
    Success = 2,
    Warning = 3,
    Error = 4
}

public sealed record AppLogEntry(DateTimeOffset Timestamp, AppLogLevel Level, string Message, Uri? InfoUri = null)
{
    public string FormattedTime => Timestamp.LocalDateTime.ToString("G");
    public string LevelTag => Level switch
    {
        AppLogLevel.Debug => "Debug    ",
        AppLogLevel.Info => "Important",
        AppLogLevel.Success => "Success  ",
        AppLogLevel.Warning => "Warning  ",
        AppLogLevel.Error => "Error    ",
        _ => "Normal   "
    };
    public string FormattedLine => $"[{FormattedTime}] [{LevelTag}] {Message}";
}

/// <summary>
/// Thread-safe Serilog sink that forwards ILoggerService / Serilog.Log events to LogViewModel.
/// </summary>
public sealed class AppLogSink : ILogEventSink
{
    public event Action<AppLogEntry>? EntryReceived;

    public void Emit(LogEvent logEvent)
    {
        var isSuccess = logEvent.Properties.TryGetValue(WolvenKit.Core.Constants.IsSuccess, out var prop) &&
                        prop is ScalarValue { Value: true };
        var level = logEvent.Level switch
        {
            LogEventLevel.Error or LogEventLevel.Fatal => AppLogLevel.Error,
            LogEventLevel.Warning => AppLogLevel.Warning,
            LogEventLevel.Debug or LogEventLevel.Verbose => AppLogLevel.Debug,
            _ => isSuccess ? AppLogLevel.Success : AppLogLevel.Info
        };

        var msg = logEvent.RenderMessage();
        if (logEvent.Exception is not null)
        {
            msg = string.IsNullOrEmpty(msg) ? logEvent.Exception.ToString() : $"{msg}\n{logEvent.Exception}";
        }

        Uri? infoUri = null;
        if (logEvent.Properties.TryGetValue(WolvenKit.Core.Constants.InfoCode, out var infoCodeObj) &&
            infoCodeObj is ScalarValue { Value: int infoCode })
        {
            infoUri = LogCodeHelper.GetUrl(infoCode);
        }

        EntryReceived?.Invoke(new AppLogEntry(logEvent.Timestamp, level, msg, infoUri));
    }
}

/// <summary>
/// Cross-platform Avalonia port of upstream WolvenKit.App.ViewModels.Tools.LogViewModel.
/// Replaces WPF FlowDocument with an observable collection of structured log entries.
/// </summary>
public partial class LogViewModel : ToolViewModel, IDisposable
{
    public const string ToolContentId = "Log_Tool";
    public const string ToolTitle = "Log";
    private const int MaxEntries = 2000;

    private readonly AppLogSink _sink;
    private readonly ILoggerService _loggerService;
    private readonly AppScriptService _scriptService;
    private readonly ISettingsManager _settingsManager;
    private readonly List<AppLogEntry> _allEntries = [];

    [ObservableProperty]
    private bool[] _filterByLevel = [false, true, true, true, true];

    [ObservableProperty]
    private string _searchText = string.Empty;

    public ObservableCollection<AppLogEntry> Entries { get; } = new();

    public ObservableCollection<ScriptFileViewModel> ScriptFiles { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunScript))]
    private ScriptFileViewModel? _selectedScriptFile;

    [ObservableProperty]
    private bool _isRunningScript;

    public bool CanRunScript => SelectedScriptFile != null;

    public string Summary => $"{Entries.Count} / {_allEntries.Count} messages";

    public LogViewModel(
        AppLogSink sink,
        ILoggerService loggerService,
        AppScriptService scriptService,
        ISettingsManager settingsManager) : base(ToolTitle)
    {
        _sink = sink;
        _loggerService = loggerService;
        _scriptService = scriptService;
        _settingsManager = settingsManager;
        ContentId = ToolContentId;
        SideInDockedMode = DockSide.Bottom;
        _sink.EntryReceived += OnEntryReceived;
        GetScriptFiles();
    }

    private void OnEntryReceived(AppLogEntry entry)
    {
        void Append()
        {
            _allEntries.Add(entry);
            if (_allEntries.Count > MaxEntries)
            {
                var removed = _allEntries[0];
                _allEntries.RemoveAt(0);
                if (Entries.Count > 0 && ReferenceEquals(Entries[0], removed))
                {
                    Entries.RemoveAt(0);
                }
            }

            if (MatchesFilter(entry))
            {
                Entries.Add(entry);
            }
            OnPropertyChanged(nameof(Summary));
        }

        if (Avalonia.Application.Current is not null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(Append);
        }
        else
        {
            Append();
        }
    }

    partial void OnSearchTextChanged(string value) => RebuildFiltered();
    partial void OnFilterByLevelChanged(bool[] value) => RebuildFiltered();

    [RelayCommand]
    public void ToggleFilterLevel(string index)
    {
        if (!int.TryParse(index, out var level) || level < 0 || level >= FilterByLevel.Length)
        {
            return;
        }
        var copy = (bool[])FilterByLevel.Clone();
        copy[level] = !copy[level];
        if (copy.All(v => !v))
        {
            return;
        }
        FilterByLevel = copy;
    }

    [RelayCommand]
    public void Clear()
    {
        _allEntries.Clear();
        Entries.Clear();
        OnPropertyChanged(nameof(Summary));
    }

    [RelayCommand]
    public void UpdateScripts() => GetScriptFiles();

    [RelayCommand]
    public async Task RunScript()
    {
        if (!CanRunScript || IsRunningScript)
        {
            return;
        }

        var scriptFile = SelectedScriptFile!;
        if (!File.Exists(scriptFile.Path))
        {
            return;
        }

        scriptFile.Reload(_loggerService);
        IsRunningScript = true;
        try
        {
            await _scriptService.ExecuteAsync(scriptFile.Code);
        }
        finally
        {
            IsRunningScript = false;
        }
    }

    [RelayCommand]
    public void StopScript()
    {
        if (!IsRunningScript)
        {
            return;
        }

        _scriptService.Stop();
        IsRunningScript = false;
    }

    private void GetScriptFiles()
    {
        ScriptFiles.Clear();
        var collected = new List<ScriptFileViewModel>();
        ScanDir(ScriptSource.System, AppScriptService.GetSystemScriptsDir());
        ScanDir(ScriptSource.User, ISettingsManager.GetWScriptDir());

        foreach (var item in collected.OrderBy(s => s.Source).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            ScriptFiles.Add(item);
        }

        void ScanDir(ScriptSource scriptSource, string path)
        {
            var scripts = _scriptService.GetScripts(path)
                .Where(script => script.Type == ScriptType.General)
                .Select(script => new ScriptFileViewModel(_settingsManager, scriptSource, script));

            collected.AddRange(scripts);
        }
    }

    private void RebuildFiltered()
    {
        Entries.Clear();
        foreach (var entry in _allEntries)
        {
            if (MatchesFilter(entry))
            {
                Entries.Add(entry);
            }
        }
        OnPropertyChanged(nameof(Summary));
    }

    private bool MatchesFilter(AppLogEntry entry)
    {
        var idx = (int)entry.Level;
        if (idx >= 0 && idx < FilterByLevel.Length && !FilterByLevel[idx])
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(SearchText) &&
            !entry.Message.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    public void Dispose()
    {
        _sink.EntryReceived -= OnEntryReceived;
    }
}
