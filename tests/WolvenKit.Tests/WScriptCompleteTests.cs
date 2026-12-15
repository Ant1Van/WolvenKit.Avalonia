using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Interaction;
using WolvenKit.App.Scripting;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Scripting;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common.FNV1A;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.Modkit.Scripting;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class WScriptCompleteTests
{
    private sealed class MockScriptableControl : IScriptableControl
    {
        public string ScriptingName { get; set; } = "TestMenu";
        public List<ScriptFunctionWrapper> Added { get; } = [];
        public void AddScriptedElements(List<ScriptFunctionWrapper> scriptEntries) => Added.AddRange(scriptEntries);
        public void RemoveScriptedElements() => Added.Clear();
        public void Dispose() { }
    }

    [Fact]
    public void AppScriptService_And_ScriptManagerViewModel_ResolveFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var appScript = host.Services.GetRequiredService<AppScriptService>();
        var baseScript = host.Services.GetRequiredService<ScriptService>();
        var manager = host.Services.GetRequiredService<ScriptManagerViewModel>();

        Assert.Same(appScript, baseScript);
        Assert.NotNull(manager);
        Assert.NotEmpty(manager.Scripts);
    }

    [Fact]
    public async Task AppScriptService_ExecutesWkitHostApi_Hash_CreateInstance_MessageBox_And_Settings()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var appScript = host.Services.GetRequiredService<AppScriptService>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();
        appScript.SetAppViewModel(appVm);

        var logSink = host.Services.GetRequiredService<AppLogSink>();
        var logged = new List<string>();
        void OnLog(AppLogEntry entry) => logged.Add(entry.Message);
        logSink.EntryReceived += OnLog;

        var prevConfirm = Interactions.ShowConfirmation;
        var prevSettings = Interactions.ShowScriptSettingsView;
        try
        {
            Interactions.ShowConfirmation = args => args.caption == "TestCap" ? WMessageBoxResult.Yes : WMessageBoxResult.No;
            Interactions.ShowScriptSettingsView = dict =>
            {
                if (dict.ContainsKey("count"))
                {
                    dict["count"] = 99;
                }
                return true;
            };

            const string testPath = @"base\sound\soundbanks\sfx_container.opusinfo";
            var expectedPrefix = FNV1A64HashAlgorithm.HashString(testPath).ToString()[..12];

            var code = """
                const hash = wkit.HashString("base\\sound\\soundbanks\\sfx_container.opusinfo", "fnv1a64");
                const json = wkit.CreateInstanceAsJSON("CBitmapTexture");
                const res = wkit.ShowMessageBox("Proceed?", "TestCap", WMessageBoxImage.Question, WMessageBoxButtons.YesNo);
                const settings = { count: 1 };
                const changed = wkit.ShowSettings(settings);
                logger.Info(`HASH=${hash}`);
                logger.Info(`HAS_XBM=${json.includes("CBitmapTexture")}`);
                logger.Info(`MSG=${res === WMessageBoxResult.Yes}`);
                logger.Info(`SETTINGS=${changed}:${settings.count}`);
                """;

            await appScript.ExecuteAsync(code);

            Assert.Contains(logged, m => m.Contains($"HASH={expectedPrefix}", StringComparison.Ordinal));
            Assert.Contains(logged, m => m.Contains("HAS_XBM=true", StringComparison.Ordinal));
            Assert.Contains(logged, m => m.Contains("MSG=true", StringComparison.Ordinal));
            Assert.Contains(logged, m => m.Contains("SETTINGS=true:99", StringComparison.Ordinal));
        }
        finally
        {
            logSink.EntryReceived -= OnLog;
            Interactions.ShowConfirmation = prevConfirm;
            Interactions.ShowScriptSettingsView = prevSettings;
        }
    }

    [Fact]
    public async Task AppScriptService_HookAndUiScripts_ExecuteEndToEnd()
    {
        var wscriptDir = ISettingsManager.GetWScriptDir();
        Directory.CreateDirectory(wscriptDir);

        var hookPath = Path.Combine(wscriptDir, $"hook_test_{Guid.NewGuid():N}.wscript");
        var uiPath = Path.Combine(wscriptDir, $"ui_test_{Guid.NewGuid():N}.wscript");

        File.WriteAllText(hookPath, """
            // @type hook
            // @hook_extension xbm
            globalThis.onImportFromJson = function(jsonText) {
                return { jsonText: jsonText + "/*HOOKED*/" };
            };
            """);

        File.WriteAllText(uiPath, """
            // @type ui
            ui.AddMenuItem("TestMenu", "Hello Action", (tag) => {
                logger.Info(tag);
            }, "UI_ACTION_EXECUTED");
            """);

        using var host = GenericHost.CreateHostBuilder([]).Build();
        var appScript = host.Services.GetRequiredService<AppScriptService>();
        var hookService = host.Services.GetRequiredService<IHookService>();
        var logSink = host.Services.GetRequiredService<AppLogSink>();
        var uiActionDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLog(AppLogEntry entry)
        {
            if (entry.Message.Contains("UI_ACTION_EXECUTED", StringComparison.Ordinal))
            {
                uiActionDone.TrySetResult(true);
            }
        }
        logSink.EntryReceived += OnLog;

        var control = new MockScriptableControl();
        try
        {
            // 1. Hook script via AppHookService
            var json = "{\"test\":1}";
            hookService.OnImportFromJson(ref json, "xbm");
            Assert.EndsWith("/*HOOKED*/", json, StringComparison.Ordinal);

            // 2. UI script via IScriptableControl + RefreshUIScripts
            appScript.RegisterControl(control);
            appScript.RefreshUIScripts();

            var menuItem = Assert.Single(control.Added, x => x.Name == "Hello Action");
            menuItem.Execute();
            var completed = await Task.WhenAny(uiActionDone.Task, Task.Delay(3000));
            Assert.Same(uiActionDone.Task, completed);
        }
        finally
        {
            appScript.UnRegisterControl(control);
            logSink.EntryReceived -= OnLog;
            if (File.Exists(hookPath)) File.Delete(hookPath);
            if (File.Exists(uiPath)) File.Delete(uiPath);
            appScript.RemoveFromCache(hookPath);
            appScript.RemoveFromCache(uiPath);
        }
    }

    [Fact]
    public async Task ScriptManager_And_WScriptDocumentViewModel_CreateSaveReloadAndRun()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var appScript = host.Services.GetRequiredService<AppScriptService>();
        var manager = host.Services.GetRequiredService<ScriptManagerViewModel>();
        var logSink = host.Services.GetRequiredService<AppLogSink>();
        var logged = new List<string>();
        void OnLog(AppLogEntry entry) => logged.Add(entry.Message);
        logSink.EntryReceived += OnLog;

        var scriptName = $"doc_test_{Guid.NewGuid():N}.wscript";
        var scriptPath = Path.Combine(ISettingsManager.GetWScriptDir(), scriptName);

        try
        {
            manager.AddScript(scriptName, ScriptType.General);
            Assert.True(File.Exists(scriptPath));

            var listed = manager.Scripts
                .OfType<ScriptDirectoryViewModel>()
                .SelectMany(d => d.Files)
                .OfType<ScriptFileViewModel>()
                .FirstOrDefault(f => f.Path == scriptPath);
            Assert.NotNull(listed);

            var doc = new WScriptDocumentViewModel(scriptPath, appScript);
            Assert.True(doc.IsNormalScript);
            Assert.True(doc.CompletionData.TryGetValue("wkit", out var wkitMethods));
            Assert.Contains(wkitMethods!, m => m.name == "HashString");

            doc.Text = "logger.Info('DOC_RUN_OK');";
            await doc.Save(new object());
            Assert.False(doc.IsDirty);

            await doc.RunCommand.ExecuteAsync(null);
            Assert.Contains(logged, m => m.Contains("DOC_RUN_OK", StringComparison.Ordinal));
        }
        finally
        {
            logSink.EntryReceived -= OnLog;
            if (File.Exists(scriptPath)) File.Delete(scriptPath);
            appScript.RemoveFromCache(scriptPath);
        }
    }
}
