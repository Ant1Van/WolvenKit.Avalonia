using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Controllers;
using WolvenKit.App.Factories;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.HomePage;
using WolvenKit.App.ViewModels.HomePage.Pages;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Timeline;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class ShellViewModelsAndControllersTests
{
    [Fact]
    public void GenericHost_ResolvesAllControllersFactoriesAndViewModels()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var sp = host.Services;

        Assert.NotNull(sp.GetRequiredService<AppIdleStateService>());
        Assert.NotNull(sp.GetRequiredService<MockGameController>());
        Assert.NotNull(sp.GetRequiredService<RED4Controller>());
        Assert.NotNull(sp.GetRequiredService<IGameControllerFactory>());
        Assert.NotNull(sp.GetRequiredService<IPluginService>());

        Assert.NotNull(sp.GetRequiredService<IPageViewModelFactory>());
        Assert.NotNull(sp.GetRequiredService<IDialogViewModelFactory>());
        Assert.NotNull(sp.GetRequiredService<IPaneViewModelFactory>());
        Assert.NotNull(sp.GetRequiredService<IDocumentViewmodelFactory>());

        var appVm = sp.GetRequiredService<AppViewModel>();
        Assert.NotNull(appVm);
        Assert.NotNull(sp.GetRequiredService<RibbonViewModel>());
        Assert.NotNull(sp.GetRequiredService<MenuBarViewModel>());
        Assert.NotNull(sp.GetRequiredService<StatusBarViewModel>());

        var homeVm = sp.GetRequiredService<HomePageViewModel>();
        Assert.NotNull(homeVm);
        Assert.NotNull(sp.GetRequiredService<WelcomePageViewModel>());
        Assert.NotNull(sp.GetRequiredService<PluginsToolViewModel>());

        Assert.NotNull(sp.GetRequiredService<AssetBrowserViewModel>());
        Assert.NotNull(sp.GetRequiredService<ProjectExplorerViewModel>());

        var propsVm = sp.GetRequiredService<PropertiesViewModel>();
        Assert.NotNull(propsVm);
        Assert.False(propsVm.Is3DPreviewAvailable);

        Assert.NotNull(sp.GetRequiredService<RedDocumentViewToolbarModel>());
        Assert.NotNull(sp.GetRequiredService<InputDialogViewModel>());
        Assert.NotNull(sp.GetRequiredService<CreateMaterialsDialogViewModel>());
        Assert.NotNull(sp.GetRequiredService<RenameDialogViewModel>());
        Assert.NotNull(sp.GetRequiredService<SaveGameSelectionDialogModel>());
        Assert.NotNull(sp.GetRequiredService<LaunchProfilesViewModel>());
        Assert.NotNull(sp.GetRequiredService<MaterialsRepositoryViewModel>());
        Assert.NotNull(sp.GetRequiredService<NewFileViewModel>());
        Assert.NotNull(sp.GetRequiredService<SoundModdingViewModel>());
        Assert.NotNull(sp.GetRequiredService<FirstSetupViewModel>());
        Assert.NotNull(sp.GetRequiredService<ProjectWizardViewModel>());
        Assert.NotNull(sp.GetRequiredService<ChooseCollectionViewModel>());
        Assert.NotNull(sp.GetRequiredService<RedTypeTemplateManagerViewModel>());
    }

    [Fact]
    public async Task RedDocumentViewModel_OpensInkWidgetAndMultilayerMask2DTabs_AndExportsWidgetXml()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var sp = host.Services;
        var appVm = sp.GetRequiredService<AppViewModel>();

        var tempDir = Path.Combine(Path.GetTempPath(), $"wk-stageb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. inkWidgetLibraryResource -> RDTWidgetViewModel + XML export
            var widgetPath = Path.Combine(tempDir, "hud.inkwidget");
            var widgetFile = new CR2WFile
            {
                RootChunk = new inkWidgetLibraryResource
                {
                    RootDefinitionIndex = 0
                }
            };
            using (var fs = File.Create(widgetPath))
            using (var writer = new CR2WWriter(fs))
            {
                writer.WriteFile(widgetFile);
            }

            var widgetDoc = await appVm.OpenLocalFileAsync(widgetPath);
            Assert.NotNull(widgetDoc);
            var widgetTab = widgetDoc!.TabItemViewModels.OfType<RDTWidgetViewModel>().FirstOrDefault();
            Assert.NotNull(widgetTab);

            var xmlOutPath = Path.Combine(tempDir, "exported_widget.xml");
            var sampleWidget = new inkTextWidget { Name = "titleText", Text = "Night City" };
            widgetTab!.ExportWidgetToFile(sampleWidget, xmlOutPath);
            Assert.True(File.Exists(xmlOutPath));
            var xml = await File.ReadAllTextAsync(xmlOutPath);
            Assert.Contains("titleText", xml, StringComparison.Ordinal);

            // 2. Multilayer_Mask -> RDTLayeredPreviewViewModel
            var maskPath = Path.Combine(tempDir, "surface.mlmask");
            var maskFile = new CR2WFile { RootChunk = new Multilayer_Mask() };
            using (var fs = File.Create(maskPath))
            using (var writer = new CR2WWriter(fs))
            {
                writer.WriteFile(maskFile);
            }

            var maskDoc = await appVm.OpenLocalFileAsync(maskPath);
            Assert.NotNull(maskDoc);
            var layeredTab = maskDoc!.TabItemViewModels.OfType<RDTLayeredPreviewViewModel>().FirstOrDefault();
            Assert.NotNull(layeredTab);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task RedDocumentViewToolbarModel_SwitchesContextMenusByDocumentType()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var sp = host.Services;
        var appVm = sp.GetRequiredService<AppViewModel>();
        var toolbar = sp.GetRequiredService<RedDocumentViewToolbarModel>();

        var tempDir = Path.Combine(Path.GetTempPath(), $"wk-stageb-toolbar-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var meshPath = Path.Combine(tempDir, "prop.mesh");
            using (var fs = File.Create(meshPath))
            using (var writer = new CR2WWriter(fs))
            {
                writer.WriteFile(new CR2WFile { RootChunk = new CMesh() });
            }

            var meshDoc = await appVm.OpenLocalFileAsync(meshPath);
            Assert.NotNull(meshDoc);
            var meshDataTab = meshDoc!.TabItemViewModels.OfType<RDTDataViewModel>().First();

            toolbar.SetCurrentTab(meshDataTab);
            Assert.True(toolbar.ShowToolbar);
            Assert.Equal(RedDocumentItemType.Mesh, toolbar.ContentType);

            var scenePath = Path.Combine(tempDir, "talk.scene");
            using (var fs = File.Create(scenePath))
            using (var writer = new CR2WWriter(fs))
            {
                writer.WriteFile(new CR2WFile { RootChunk = new scnSceneResource() });
            }

            var sceneDoc = await appVm.OpenLocalFileAsync(scenePath);
            Assert.NotNull(sceneDoc);
            var sceneDataTab = sceneDoc!.TabItemViewModels.OfType<RDTDataViewModel>().First();

            toolbar.SetCurrentTab(sceneDataTab);
            Assert.True(toolbar.ShowToolbar);
            Assert.Equal(RedDocumentItemType.Scene, toolbar.ContentType);

            // Verify SectionTimelineViewModel instantiates cleanly
            using var timelineVm = new SectionTimelineViewModel();
            Assert.NotNull(timelineVm);
            Assert.False(timelineVm.HasSectionNode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task CrossPlatformHelpers_FolderPicker_DirectoryCopy_And_AppModalLifecycle_Work()
    {
        var previousFolderHandler = Interactions.ShowOpenFolderDialog;
        var tempDir = Path.Combine(Path.GetTempPath(), $"wk-stageb-helpers-{Guid.NewGuid():N}");
        var srcDir = Path.Combine(tempDir, "src");
        var dstDir = Path.Combine(tempDir, "dst");
        Directory.CreateDirectory(Path.Combine(srcDir, "sub"));
        File.WriteAllText(Path.Combine(srcDir, "sub", "hello.txt"), "choom");

        try
        {
            Interactions.ShowOpenFolderDialog = _ => srcDir;
            var picker = new FolderPicker { Title = "Select folder" };
            Assert.True(picker.ShowDialog());
            Assert.Equal(srcDir, picker.ResultPath);

            Commonfunctions.DirectoryCopy(srcDir, dstDir, copySubDirs: true);
            Assert.True(File.Exists(Path.Combine(dstDir, "sub", "hello.txt")));
            Assert.Equal("choom", File.ReadAllText(Path.Combine(dstDir, "sub", "hello.txt")));

            using var host = GenericHost.CreateHostBuilder([]).Build();
            var appVm = host.Services.GetRequiredService<AppViewModel>();
            var statusVm = host.Services.GetRequiredService<StatusBarViewModel>();
            Assert.NotNull(statusVm.VersionNumber);

            var dialog = new InputDialogViewModel("Test");
            await appVm.SetActiveDialog(dialog);
            Assert.True(appVm.HasActiveDialog);
            Assert.True(appVm.IsDialogShown);

            appVm.CloseModalCommand.Execute(null);
            Assert.False(appVm.HasActiveDialog);
            Assert.False(appVm.IsDialogShown);
        }
        finally
        {
            Interactions.ShowOpenFolderDialog = previousFolderHandler;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
