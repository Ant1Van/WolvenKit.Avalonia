using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Tools;

public record LocKeyViewModel(ulong PrimaryKey, string SecondaryKey, string Content);

/// <summary>
/// Cross-platform 1-to-1 port of upstream WolvenKit.App.ViewModels.Tools.LocKeyBrowserViewModel.
/// </summary>
public partial class LocKeyBrowserViewModel : ToolViewModel
{
    public const string ToolContentId = "LocKeyBrowser_Tool";
    public const string ToolTitle = "LocKey Browser";

    private readonly ILocKeyService _locKeyService;
    private readonly IArchiveManager _archiveManager;

    public string Extension { get; set; } = "json";

    [ObservableProperty] private string _searchText = string.Empty;

    public LocKeyBrowserViewModel(
        IArchiveManager archive,
        ILocKeyService locKeyService) : base(ToolTitle)
    {
        ContentId = ToolContentId;
        _archiveManager = archive;
        _locKeyService = locKeyService;

        _archiveManager.PropertyChanged += ArchiveManager_PropertyChanged;
        if (_archiveManager.IsManagerLoaded)
        {
            SetupLocKeys();
        }

        _locKeyService.PropertyChanged += LocKeyService_OnPropertyChanged;
    }

    private void ArchiveManager_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IArchiveManager.IsManagerLoaded))
        {
            SetupLocKeys();
        }
    }

    private void LocKeyService_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ILocKeyService.Language))
        {
            SetupLocKeys();
        }
    }

    partial void OnSearchTextChanged(string value) => SetupLocKeys(value);

    public ObservableCollection<LocKeyViewModel> LocKeys { get; set; } = new();

    public string StatusText => $"{LocKeys.Count:N0} entries ({_locKeyService.Language})";

    public void SetupLocKeys()
    {
        SetupLocKeys(SearchText);
    }

    public void SetupLocKeys(string filter)
    {
        var entries = _locKeyService.GetEntries();
        var filtered = string.IsNullOrWhiteSpace(filter)
            ? entries
            : entries.Where(x => MatchesFilter(x, filter));
        var list = new ObservableCollection<LocKeyViewModel>(
            filtered.Select(x => new LocKeyViewModel(x.PrimaryKey, x.SecondaryKey, x.FemaleVariant)));

        void Apply()
        {
            LocKeys = list;
            OnPropertyChanged(nameof(LocKeys));
            OnPropertyChanged(nameof(StatusText));
        }

        if (Avalonia.Application.Current is not null && !Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
        }
        else
        {
            Apply();
        }
    }

    private static bool MatchesFilter(localizationPersistenceOnScreenEntry entry, string filter)
    {
        var valueOnly = false;
        var keyOnly = false;

        if (filter.Contains(':', StringComparison.OrdinalIgnoreCase))
        {
            valueOnly = filter.Contains("value:", StringComparison.OrdinalIgnoreCase);
            keyOnly = filter.Contains("key:", StringComparison.OrdinalIgnoreCase);
            filter = (filter.Split(':').LastOrDefault() ?? "").Trim();
        }

        var matchesKey = entry.SecondaryKey.ToString().Contains(filter, StringComparison.InvariantCultureIgnoreCase)
            || entry.PrimaryKey.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase);
        if (keyOnly)
        {
            return matchesKey;
        }

        var matchesValue = entry.FemaleVariant.ToString().Contains(filter, StringComparison.InvariantCultureIgnoreCase)
            || (entry.MaleVariant.ToString() is string s && !string.IsNullOrEmpty(s) &&
                s.Contains(filter, StringComparison.InvariantCultureIgnoreCase));
        if (valueOnly)
        {
            return matchesValue;
        }

        return matchesKey || matchesValue;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedContent))]
    [NotifyPropertyChangedFor(nameof(SelectedPrimaryKey))]
    [NotifyPropertyChangedFor(nameof(SelectedSecondaryKey))]
    private LocKeyViewModel? _selectedLocKey;

    public string SelectedContent => SelectedLocKey?.Content ?? "";
    public string SelectedPrimaryKey => SelectedLocKey?.PrimaryKey.ToString() ?? "";
    public string SelectedSecondaryKey => SelectedLocKey?.SecondaryKey ?? "";
}
