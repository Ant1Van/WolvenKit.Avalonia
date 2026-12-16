using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ClearScript.V8;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Scripting;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common;
using WolvenKit.Common.Interfaces;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Modkit.Scripting;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.Services;

public partial class AppScriptService : ScriptService
{
    private readonly AppScriptFunctions _wkit;

    private readonly ISettingsManager _settingsManager;
    private readonly IHookService _hookService;
    private readonly object _scriptsLock = new();

    public Dictionary<string, object> DefaultHostObject { get; }

    public static string GetSystemScriptsDir() => Path.Combine(ISettingsManager.GetAppData(), "Resources", "Scripts");

    public AppScriptService(
        ISettingsManager settingsManager,
        ILoggerService loggerService,
        IProjectManager projectManager,
        IArchiveManager archiveManager,
        Red4ParserService red4ParserService,
        IModTools modTools,
        ImportExportHelper importExportHelper,
        IHookService hookService,
        GeometryCacheService geometryCacheService,
        RedTypeTemplateService templateService,
        IProjectEvents projectEvents) : base(loggerService)
    {
        _settingsManager = settingsManager;
        _hookService = hookService;

        _wkit = new AppScriptFunctions(
            _loggerService,
            projectManager,
            archiveManager,
            red4ParserService,
            modTools,
            importExportHelper,
            geometryCacheService,
            settingsManager,
            templateService,
            projectEvents);
        _ui = new UiScriptFunctions(this);

        DefaultHostObject = new() { { "wkit", _wkit } };

        RegisterHooks();

        if (GetScripts().Any(s => s.Type == ScriptType.Ui))
        {
            RefreshUIScripts();
        }
    }

    public async Task ExecuteAsync(string code, bool enableDebugging = false)
    {
        await ExecuteAsync(code, DefaultHostObject, null, enableDebugging);
    }

    public void SetAppViewModel(AppViewModel appViewModel) => _wkit.AppViewModel = appViewModel;

    public override IList<ScriptFile> GetScripts(string path)
    {
        lock (_scriptsLock)
        {
            return base.GetScripts(path);
        }
    }

    public IList<ScriptFile> GetScripts()
    {
        lock (_scriptsLock)
        {
            var result = base.GetScripts(ISettingsManager.GetWScriptDir());

            foreach (var scriptFile in base.GetScripts(GetSystemScriptsDir()))
            {
                if (result.All(x => x.Name != scriptFile.Name))
                {
                    result.Add(scriptFile);
                }
            }

            return result;
        }
    }

    protected override V8ScriptEngine GetScriptEngine(Dictionary<string, object>? hostObjects = null, List<string>? searchPaths = null, bool enableDebugging = false)
    {
        searchPaths ??= new List<string> { ISettingsManager.GetWScriptDir(), Path.GetFullPath(GetSystemScriptsDir()) };

        var engine = base.GetScriptEngine(hostObjects, searchPaths, enableDebugging);

        engine.AddHostType(typeof(EUncookExtension));
        engine.AddHostType(typeof(MeshExporterType));
        engine.AddHostType(typeof(MeshExportType));
        engine.AddHostType(typeof(WemExportTypes));

        engine.AddHostType(typeof(WMessageBoxImage));
        engine.AddHostType(typeof(WMessageBoxButtons));
        engine.AddHostType(typeof(WMessageBoxResult));

        return engine;
    }
}
