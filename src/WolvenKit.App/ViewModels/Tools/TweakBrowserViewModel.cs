using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Factories;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common.Services;
using WolvenKit.Core.Extensions;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Types;
using YamlDotNet.Serialization;

namespace WolvenKit.App.ViewModels.Tools;

/// <summary>
/// Cross-platform 1-to-1 port of upstream WolvenKit.App.ViewModels.Tools.TweakBrowserViewModel.
/// Replaces WPF ICollectionView/Clipboard with plain filtered lists while preserving upstream
/// TweakDBService loading, record inspection via ChunkViewModel, and TweakXL YAML serialization.
/// </summary>
public partial class TweakBrowserViewModel : ToolViewModel
{
    public const string ToolContentId = "TweakBrowser_Tool";
    public const string ToolTitle = "Tweak Browser";

    private readonly AppViewModel _appViewModel;
    private readonly IChunkViewmodelFactory _chunkViewmodelFactory;
    private readonly ISettingsManager _settingsManager;
    private readonly INotificationService _notificationService;
    private readonly IProjectManager _projectManager;
    private readonly ILoggerService _loggerService;
    private readonly ITweakDBService _tweakDB;
    private readonly ILocKeyService _locKeyService;

    private List<TweakEntry> _allRecords = [];
    private List<TweakEntry> _allFlats = [];
    private List<TweakEntry> _allQueries = [];
    private List<TweakEntry> _allGroupTags = [];

    public string Extension { get; set; } = "tweak";

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _showNonResolvableEntries;
    [ObservableProperty] private bool _showInlineEntries;
    [ObservableProperty] private string _selectedRecordType = "";

    [ObservableProperty] private TweakEntry? _selectedRecordEntry;
    [ObservableProperty] private TweakEntry? _selectedFlatEntry;
    [ObservableProperty] private TweakEntry? _selectedQueryEntry;
    [ObservableProperty] private TweakEntry? _selectedGroupTagEntry;

    public TweakBrowserViewModel(
        AppViewModel appViewModel,
        IChunkViewmodelFactory chunkViewmodelFactory,
        ISettingsManager settingsManager,
        INotificationService notificationService,
        IProjectManager projectManager,
        ILoggerService loggerService,
        ITweakDBService tweakDbService,
        ILocKeyService locKeyService
    ) : base(ToolTitle)
    {
        ContentId = ToolContentId;
        _appViewModel = appViewModel;
        _chunkViewmodelFactory = chunkViewmodelFactory;
        _settingsManager = settingsManager;
        _notificationService = notificationService;
        _projectManager = projectManager;
        _loggerService = loggerService;
        _tweakDB = tweakDbService;
        _locKeyService = locKeyService;
        _tweakDB.Loaded += Load;

        PropertyChanged += InternalPropertyChanged;
        if (_tweakDB.IsLoaded)
        {
            Load(this, EventArgs.Empty);
        }
    }

    private void InternalPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SearchText):
            case nameof(ShowNonResolvableEntries):
            case nameof(ShowInlineEntries):
            case nameof(SelectedRecordType):
                Refresh();
                break;

            case nameof(SelectedRecordEntry):
            {
                SelectedRecord.Clear();
                if (SelectedRecordEntry != null && _tweakDB.IsLoaded &&
                    TweakDBService.GetRecord(SelectedRecordEntry.Item) is { } record)
                {
                    var vm = _chunkViewmodelFactory.ChunkViewModel(
                        record, SelectedRecordEntry.DisplayName, _appViewModel, null, true);
                    vm.IsExpanded = true;
                    SelectedRecord.Add(vm);
                }
                OnPropertyChanged(nameof(SelectedRecord));
                break;
            }

            case nameof(SelectedFlatEntry):
            {
                SelectedFlat.Clear();
                if (SelectedFlatEntry != null && _tweakDB.IsLoaded &&
                    TweakDBService.GetFlat(SelectedFlatEntry.Item) is { } flat)
                {
                    var vm = _chunkViewmodelFactory.ChunkViewModel(flat, flat.GetType().Name, _appViewModel, null, true);
                    vm.IsExpanded = true;
                    SelectedFlat.Add(vm);
                }
                OnPropertyChanged(nameof(SelectedFlat));
                break;
            }

            case nameof(SelectedQueryEntry):
            {
                SelectedQuery.Clear();
                if (SelectedQueryEntry != null && _tweakDB.IsLoaded &&
                    TweakDBService.GetQuery(SelectedQueryEntry.Item) is { } queries)
                {
                    var arr = new CArray<TweakDBID>();
                    foreach (var query in queries)
                    {
                        arr.Add(query);
                    }

                    var vm = _chunkViewmodelFactory.ChunkViewModel(arr, nameof(CArray<TweakDBID>), _appViewModel, null, true);
                    vm.IsExpanded = true;
                    SelectedQuery.Add(vm);
                }
                OnPropertyChanged(nameof(SelectedQuery));
                break;
            }

            case nameof(SelectedGroupTagEntry):
            {
                if (SelectedGroupTagEntry != null && _tweakDB.IsLoaded)
                {
                    var u = TweakDBService.GetGroupTagAsFlag(SelectedGroupTagEntry.Item);
                    SelectedGroupTag =
                        _chunkViewmodelFactory.ChunkViewModel((CBitField<InternalEnums.EGroupTag>)u, "Tags", _appViewModel, null, true);
                }
                else
                {
                    SelectedGroupTag = null;
                }
                OnPropertyChanged(nameof(SelectedGroupTag));
                break;
            }
        }
    }

    [ObservableProperty] private IReadOnlyList<TweakEntry> _records = [];
    [ObservableProperty] private IReadOnlyList<TweakEntry> _flats = [];
    [ObservableProperty] private IReadOnlyList<TweakEntry> _queries = [];
    [ObservableProperty] private IReadOnlyList<TweakEntry> _groupTags = [];
    [ObservableProperty] private List<string> _recordTypes = [];

    public string RecordsHeader => $"Records ({Records.Count:N0})";
    public string FlatsHeader => $"Flats ({Flats.Count:N0})";
    public string QueriesHeader => $"Queries ({Queries.Count:N0})";
    public string GroupTagsHeader => $"GroupTags ({GroupTags.Count:N0})";

    public ObservableCollection<ChunkViewModel> SelectedRecord { get; set; } = new();
    public ObservableCollection<ChunkViewModel> SelectedFlat { get; set; } = new();
    public ObservableCollection<ChunkViewModel> SelectedQuery { get; set; } = new();
    [ObservableProperty] private ChunkViewModel? _selectedGroupTag;

    public async Task<bool> LoadTweakDBAsync(string? gameRootOverride = null)
    {
        if (_tweakDB.IsLoaded)
        {
            if (_allRecords.Count == 0)
            {
                Load(this, EventArgs.Empty);
            }
            return true;
        }

        var gameRoot = !string.IsNullOrWhiteSpace(gameRootOverride)
            ? gameRootOverride
            : TryGetSettingsGameRoot();
        if (string.IsNullOrWhiteSpace(gameRoot))
        {
            IsLoading = false;
            return false;
        }

        var dbPath = Path.Combine(gameRoot, "r6", "cache", "tweakdb_ep1.bin");
        if (!File.Exists(dbPath))
        {
            dbPath = Path.Combine(gameRoot, "r6", "cache", "tweakdb.bin");
        }

        if (!File.Exists(dbPath))
        {
            IsLoading = false;
            _loggerService.Warning($"TweakDB binary not found under '{gameRoot}/r6/cache'.");
            return false;
        }

        IsLoading = true;
        await _tweakDB.LoadDB(dbPath);
        return _tweakDB.IsLoaded;
    }

    private string? TryGetSettingsGameRoot()
    {
        try
        {
            return _settingsManager.GetRED4GameRootDir();
        }
        catch
        {
            return null;
        }
    }

    private void Load(object? sender, EventArgs eventArgs)
    {
        var records = PrepareList(TweakDBService.GetRecords(), true);
        var flats = PrepareList(TweakDBService.GetFlats());
        var queries = PrepareList(TweakDBService.GetQueries());
        var groupTags = PrepareList(TweakDBService.GetGroupTags());

        var classesSet = new HashSet<string>(StringComparer.Ordinal) { "" };
        foreach (var record in records)
        {
            if (!string.IsNullOrEmpty(record.RecordTypeName))
            {
                classesSet.Add(record.RecordTypeName);
            }
        }
        var classes = classesSet.OrderBy(x => x, StringComparer.Ordinal).ToList();

        void ApplyLoaded()
        {
            _allRecords = records;
            _allFlats = flats;
            _allQueries = queries;
            _allGroupTags = groupTags;
            RecordTypes = classes;

            Refresh();

            IsLoading = false;
            _notificationService.Success("Tweak Browser is initialized");
        }

        if (Avalonia.Application.Current is not null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(ApplyLoaded);
        }
        else
        {
            ApplyLoaded();
        }

        static List<TweakEntry> PrepareList(List<TweakDBID> tweaks, bool isRecord = false)
        {
            var tmpRecords = new ConcurrentQueue<TweakEntry>();
            Parallel.ForEach(tweaks, record => tmpRecords.Enqueue(new TweakEntry(record, isRecord)));
            return tmpRecords.AsParallel().OrderBy(x => x.DisplayName, StringComparer.Ordinal).ToList();
        }
    }

    public void Refresh()
    {
        SelectedRecordEntry = null;

        Records = _allRecords.Where(Filter).ToList();
        Flats = _allFlats.Where(Filter).ToList();
        Queries = _allQueries.Where(Filter).ToList();
        GroupTags = _allGroupTags.Where(Filter).ToList();

        OnPropertyChanged(nameof(RecordsHeader));
        OnPropertyChanged(nameof(FlatsHeader));
        OnPropertyChanged(nameof(QueriesHeader));
        OnPropertyChanged(nameof(GroupTagsHeader));

        if (Records.Count == 1)
        {
            SelectedRecordEntry = Records[0];
        }
    }

    private bool Filter(TweakEntry entry)
    {
        if (!ShowNonResolvableEntries && !entry.IsResolved)
        {
            return false;
        }

        if (!ShowInlineEntries && entry.IsInlineRecord)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(SelectedRecordType) && entry.RecordTypeName != SelectedRecordType)
        {
            return false;
        }

        if (string.IsNullOrEmpty(SearchText))
        {
            return true;
        }

        if (ulong.TryParse(SearchText, out var u1) && entry.Item == u1)
        {
            return true;
        }

        if (ulong.TryParse(SearchText, NumberStyles.HexNumber, CultureInfo.CurrentCulture, out var u2) && entry.Item == u2)
        {
            return true;
        }

        return entry.IsResolved && entry.DisplayName.Contains(SearchText, StringComparison.InvariantCultureIgnoreCase);
    }

    public string? GenerateSelectedRecordYaml()
    {
        if (SelectedRecordEntry is null || !_tweakDB.IsLoaded)
        {
            return null;
        }

        var baseRecord = TweakDBService.GetRecord(SelectedRecordEntry.Item);
        if (baseRecord is null)
        {
            return null;
        }

        var txl = new TweakXL
        {
            ID = SelectedRecordEntry.Item,
            Type = "gamedata" + SelectedRecordEntry.RecordTypeName + "_Record"
        };

        foreach (var name in baseRecord.GetPropertyNames())
        {
            if (baseRecord.GetProperty(name) is { } val)
            {
                txl.Properties.Add(name, val);
            }
        }

        var txlFile = new TweakXLFile { txl };
        var serializer = new SerializerBuilder()
            .WithTypeConverter(new TweakXLYamlTypeConverter(_locKeyService, _tweakDB))
            .WithIndentedSequences()
            .Build();

        return serializer.Serialize(txlFile);
    }

    [RelayCommand]
    private void ExecuteConvertToYaml() => ConvertToYaml();

    public string? ConvertToYaml(string? projectRootOverride = null)
    {
        if (SelectedRecordEntry is null)
        {
            return null;
        }

        var yaml = GenerateSelectedRecordYaml();
        if (yaml is null)
        {
            return null;
        }

        string tweakDirectory;
        if (!string.IsNullOrWhiteSpace(projectRootOverride))
        {
            var subFolder = _settingsManager.UseAuthorNameAsSubfolder && !string.IsNullOrWhiteSpace(_settingsManager.ModderName)
                ? _settingsManager.ModderName
                : Path.GetFileName(projectRootOverride.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            tweakDirectory = Path.Combine(projectRootOverride, "source", "resources", "r6", "tweaks", subFolder);
            Directory.CreateDirectory(tweakDirectory);
        }
        else if (_projectManager.ActiveProject is not null)
        {
            tweakDirectory = _projectManager.ActiveProject.GetResourceTweakDirectory(_settingsManager.UseAuthorNameAsSubfolder, true);
        }
        else
        {
            return null;
        }

        var path = Path.Combine(tweakDirectory, $"{SelectedRecordEntry.DisplayName}.yaml");
        try
        {
            File.WriteAllText(path, yaml);
            _loggerService.Success($"{SelectedRecordEntry.DisplayName} TweakXL written to: {path}");
            return path;
        }
        catch (Exception ex)
        {
            _loggerService.Error($"Failed to create TweakXL yaml. Error: {ex}");
            throw;
        }
    }

    public class TweakEntry
    {
        private static readonly Regex s_inlineRegex = new("_inline[0-9]+", RegexOptions.Compiled);

        public TweakDBID Item { get; }
        public uint CRC32 => (uint)(Item & 0xFFFFFFFF);
        public uint Length => (uint)(Item >> 32);

        public string DisplayName { get; }
        public bool IsResolved { get; }
        public bool IsInlineRecord { get; }
        public string? RecordTypeName { get; }

        public TweakEntry(TweakDBID item, bool isRecord = false)
        {
            Item = item;
            DisplayName = $"<TDBID:{CRC32:X8}:{Length:X2}>";
            if (Item.ResolvedText != null)
            {
                DisplayName = Item.ResolvedText;
                IsResolved = true;
            }

            if (isRecord)
            {
                if (Item.ResolvedText != null)
                {
                    IsInlineRecord = s_inlineRegex.IsMatch(Item.ResolvedText);
                }

                if (TweakDBService.TryGetType(Item, out var type) && type.Name.Length > 15)
                {
                    RecordTypeName = type.Name[8..^7];
                }
            }
        }
    }
}
