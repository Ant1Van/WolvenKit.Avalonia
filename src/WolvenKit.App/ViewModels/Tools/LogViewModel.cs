using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog.Core;
using Serilog.Events;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.Docking;
using WolvenKit.Core;

namespace WolvenKit.App.ViewModels.Tools;

public enum AppLogLevel
{
    Debug = 0,
    Info = 1,
    Success = 2,
    Warning = 3,
    Error = 4
}

public sealed record AppLogEntry(DateTimeOffset Timestamp, AppLogLevel Level, string Message)
{
    public string FormattedTime => Timestamp.LocalDateTime.ToString("HH:mm:ss");
    public string LevelTag => Level switch
    {
        AppLogLevel.Debug => "DBG",
        AppLogLevel.Info => "INF",
        AppLogLevel.Success => "OK ",
        AppLogLevel.Warning => "WRN",
        AppLogLevel.Error => "ERR",
        _ => "INF"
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

        EntryReceived?.Invoke(new AppLogEntry(logEvent.Timestamp, level, msg));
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
    private readonly List<AppLogEntry> _allEntries = [];

    [ObservableProperty]
    private bool[] _filterByLevel = [false, true, true, true, true];

    [ObservableProperty]
    private string _searchText = string.Empty;

    public ObservableCollection<AppLogEntry> Entries { get; } = new();

    public string Summary => $"{Entries.Count} / {_allEntries.Count} messages";

    public LogViewModel(AppLogSink sink) : base(ToolTitle)
    {
        _sink = sink;
        ContentId = ToolContentId;
        SideInDockedMode = DockSide.Bottom;
        _sink.EntryReceived += OnEntryReceived;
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
