using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.HomePage.Pages;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.Desktop;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class CrossPlatformAppServicesTests
{
    private sealed class TestImportExportItem(string baseFile, ImportExportArgs args)
        : ImportExportItemViewModel(baseFile, args);

    [Fact]
    public void PluginService_Init_DoesNotThrow_WhenGamePathIsUnset()
    {
        var logger = new SerilogWrapper();
        var progress = new ProgressService<double>();
        var settings = new SettingsManager { CP77ExecutablePath = null };

        var service = new PluginService(logger, progress, settings);
        var ex = Record.Exception(() => service.Init());
        Assert.Null(ex);
        Assert.Empty(service.Plugins);
    }

    [Fact]
    public void Cp77Project_GetAbsolutePath_NormalizesBackslashesOnPosix()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"wk-path-norm-{Guid.NewGuid():N}");
        var projFile = Path.Combine(tempRoot, "demo.cpmodproj");
        Directory.CreateDirectory(Path.Combine(tempRoot, "source", "archive"));
        try
        {
            var project = new Cp77Project(projFile, "demo", "demo");

            var abs1 = project.GetAbsolutePath(@"base\gameplay\items\sword.mesh");
            var expected1 = Path.Combine(project.ModDirectory, "base", "gameplay", "items", "sword.mesh");
            Assert.Equal(expected1, abs1);

            var abs2 = project.GetAbsolutePath(@"weapons\katana.mesh", @"base\items");
            var expected2 = Path.Combine(project.ModDirectory, "base", "items", "weapons", "katana.mesh");
            Assert.Equal(expected2, abs2);

            if (!OperatingSystem.IsWindows())
            {
                Assert.DoesNotContain('\\', abs1);
                Assert.DoesNotContain('\\', abs2);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Fact]
    public void ImportExportItemViewModel_StripsBothPosixAndWindowsProjectSubfolders()
    {
        var posixArchive = new TestImportExportItem("/tmp/mod/source/archive/base/test.mesh", new MeshExportArgs());
        var winArchive = new TestImportExportItem(@"C:\mods\demo\source\archive\base\test.mesh", new MeshExportArgs());
        var posixRaw = new TestImportExportItem("/tmp/mod/source/raw/base/test.glb", new MeshExportArgs());
        var winRaw = new TestImportExportItem(@"C:\mods\demo\source\raw\base\test.glb", new MeshExportArgs());

        Assert.Equal("base/test.mesh", posixArchive.FullPath);
        Assert.Equal(@"base\test.mesh", winArchive.FullPath);
        Assert.Equal("base/test.glb", posixRaw.FullPath);
        Assert.Equal(@"base\test.glb", winRaw.FullPath);
    }

    [Fact]
    public async Task ProcessHelper_RunCommandLine_WorksCrossPlatform()
    {
        var exitCode = ProcessHelper.RunCommandLine(Path.GetTempPath(), "echo wk-ok");
        Assert.Equal(0, exitCode);

        var logger = new SerilogWrapper();
        var asyncExitCode = await ProcessHelper.RunCommandLineAsync(logger, Path.GetTempPath(), "echo wk-async-ok");
        Assert.Equal(0, asyncExitCode);
    }

    [Fact]
    public async Task GenericHost_SingletonNotification_SettingsPageViewModel_And_SafeMenuBarStatusBar()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var sp = host.Services;

        var n1 = sp.GetRequiredService<INotificationService>();
        var n2 = sp.GetRequiredService<INotificationService>();
        Assert.Same(n1, n2);

        var settingsPage = sp.GetRequiredService<SettingsPageViewModel>();
        Assert.NotNull(settingsPage);
        Assert.NotNull(settingsPage.MainViewModel);
        Assert.NotNull(settingsPage.Settings);

        // AppScriptService system scripts dir must live under writable AppData, not relative CWD
        var sysScriptsDir = AppScriptService.GetSystemScriptsDir();
        Assert.True(Path.IsPathRooted(sysScriptsDir));
        Assert.StartsWith(ISettingsManager.GetAppData(), sysScriptsDir, StringComparison.Ordinal);

        // MenuBarViewModel.OpenGameFolderCommand must not throw when game executable is unset
        var unhealthySettings = new SettingsManager { CP77ExecutablePath = null };
        var appVm = sp.GetRequiredService<AppViewModel>();
        var menuBar = new MenuBarViewModel(unhealthySettings, appVm);
        var ex = Record.Exception(() => menuBar.OpenGameFolderCommand.Execute(null));
        Assert.Null(ex);

        // StatusBarViewModel updates Progress safely when ProgressService reports from a background thread
        var progressSvc = new ProgressService<double>();
        var statusBar = new StatusBarViewModel(unhealthySettings, sp.GetRequiredService<IProjectManager>(), sp.GetRequiredService<ILoggerService>(), progressSvc);
        var tcs = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        statusBar.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(StatusBarViewModel.Progress))
            {
                tcs.TrySetResult(statusBar.Progress);
            }
        };

        ((IProgress<double>)progressSvc).Report(0.42);
        var reported = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(42.0, reported, precision: 3);
    }
}
