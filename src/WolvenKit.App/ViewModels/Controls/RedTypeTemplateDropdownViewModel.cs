using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Comparers;
using WolvenKit.App.Helpers;
using WolvenKit.Common;
using WolvenKit.Common.Model;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.App.ViewModels.Controls;

public partial class RedTypeTemplateDropdownViewModel : ObservableObject
{
    private readonly RedTypeTemplateService _redTypeTemplateService;
    private readonly ILoggerService _loggerService;
    private readonly List<RedTypeTemplateSelectionOption> _defaultList;
    private readonly RedTypeTemplateSelectionOptionComparer _comparer = new("default");

    public event EventHandler? PostRefresh;

    [ObservableProperty]
    private ObservableCollection<RedTypeTemplateSelectionOption> _currentRedTypeTemplates = new();

    [ObservableProperty]
    private RedTypeTemplateSelectionOption _selectedRedTypeTemplate;

    [ObservableProperty]
    private Type _requestedType;

    [ObservableProperty]
    private Dictionary<Type, List<RedTypeTemplateSelectionOption>> _templatesByType = new();

    public RedTypeTemplateDropdownViewModel(RedTypeTemplateService redTypeTemplateService, ILoggerService loggerService)
    {
        _redTypeTemplateService = redTypeTemplateService;
        _loggerService = loggerService;

        _defaultList =
        [
            new RedTypeTemplateSelectionOption("No Template", typeof(object), "", RedTypeTemplateSelectionOptionSource.Raw)
        ];

        _selectedRedTypeTemplate = _defaultList[0];
        _requestedType = typeof(object);
        RefreshFromRegistry();
    }

    partial void OnRequestedTypeChanged(Type value)
    {
        UpdateCurrentTemplates(value);
    }

    public void RefreshFromRegistry()
    {
        IndexRedTypeTemplates();
        UpdateCurrentTemplates(RequestedType);
    }

    private void UpdateCurrentTemplates(Type type)
    {
        var source = TemplatesByType.TryGetValue(type, out var list) ? list : _defaultList;
        var sorted = new List<RedTypeTemplateSelectionOption>(source);
        sorted.Sort((a, b) => _comparer.Compare(a, b));
        CurrentRedTypeTemplates = new ObservableCollection<RedTypeTemplateSelectionOption>(sorted);
        SelectedRedTypeTemplate = GetInitialTemplateForSelectedFile(sorted);
    }

    [RelayCommand]
    private async Task Refresh()
    {
        await Task.Run(() => RedTypeTemplateServiceHelper.UpdateSystemTemplatesFromRemote(_loggerService));
        _redTypeTemplateService.LoadTemplates();
        RefreshFromRegistry();

        PostRefresh?.Invoke(this, EventArgs.Empty);
    }

    private void IndexRedTypeTemplates()
    {
        TemplatesByType.Clear();

        var templates = _redTypeTemplateService.GetTemplateRegistrySnapshot();
        IndexTemplates(templates.User, RedTypeTemplateSelectionOptionSource.User);
        IndexTemplates(templates.System, RedTypeTemplateSelectionOptionSource.System);

        foreach (var kvp in TemplatesByType)
        {
            kvp.Value.Add(new RedTypeTemplateSelectionOption("No Template", kvp.Key, "", RedTypeTemplateSelectionOptionSource.Raw));
        }

        void IndexTemplates(IEnumerable<RedTypeTemplateDescriptor> items, RedTypeTemplateSelectionOptionSource source)
        {
            foreach (var template in items)
            {
                if (TemplatesByType.TryGetValue(template.Type, out var list))
                {
                    list.Add(new RedTypeTemplateSelectionOption(template, source));
                }
                else
                {
                    TemplatesByType.Add(template.Type, [new RedTypeTemplateSelectionOption(template, source)]);
                }
            }
        }
    }

    private RedTypeTemplateSelectionOption GetInitialTemplateForSelectedFile(List<RedTypeTemplateSelectionOption> templates)
    {
        var userDefault = templates.FirstOrDefault(rtt => rtt is { Name: "default", Source: RedTypeTemplateSelectionOptionSource.User });
        if (userDefault is not null)
        {
            return userDefault;
        }

        var systemDefault = templates.FirstOrDefault(rtt => rtt is { Name: "default", Source: RedTypeTemplateSelectionOptionSource.System });
        if (systemDefault is not null)
        {
            return systemDefault;
        }

        return templates.First(rtt => rtt.Source == RedTypeTemplateSelectionOptionSource.Raw);
    }
}
