using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Splat;
using Splat.Microsoft.Extensions.DependencyInjection;
using WolvenKit.App;
using WolvenKit.App.Controllers;
using WolvenKit.App.Factories;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.ProjectManagement;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.HomePage;
using WolvenKit.App.ViewModels.HomePage.Pages;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.App.Services;
using WolvenKit.Common;
using WolvenKit.Common.Interfaces;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using CP77Tools.Tasks;
using WolvenKit.Modkit.RED4;
using WolvenKit.Modkit.RED4.Tools;
using WolvenKit.Modkit.Scripting;
using WolvenKit.RED4.CR2W;
using WolvenKit.Projects;

namespace WolvenKit.Desktop;

public static class GenericHost
{
    public static IHostBuilder CreateHostBuilder(string[] args) => Host
        .CreateDefaultBuilder(args)
        .ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.SetBasePath(AppContext.BaseDirectory);
            configuration.AddJsonFile("appsettings.json", optional: true);
        })
        .ConfigureServices(services =>
        {
            services.UseMicrosoftDependencyResolver();
            Locator.CurrentMutable.InitializeSplat();
        })
        .ConfigureServices((context, services) =>
        {
            // Reader and project registrations from the pinned desktop GenericHost.
            var logSink = new AppLogSink();
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.Sink(logSink)
                .CreateLogger();
            services.AddSingleton(logSink);
            services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
            services.AddSingleton<ISettingsManager>(_ => SettingsManager.Load());
            services.AddSingleton<IHashService, HashServiceExt>();
            services.AddSingleton(_ => new CRUIDService(false));
            services.AddSingleton<ILoggerService, SerilogWrapper>();
            services.AddSingleton<IHookService, AppHookService>();
            services.AddSingleton<INotificationService, NotificationService>();
            services.AddSingleton<IProgressService<double>, ProgressService<double>>();
            services.AddSingleton<AppIdleStateService>();
            services.AddTransient<Red4ParserService>();
            services.AddSingleton<IAppArchiveManager, AppArchiveManager>();
            services.AddSingleton<IArchiveManager>(provider => provider.GetRequiredService<IAppArchiveManager>());
            services.AddSingleton<IRecentlyUsedItemsService, RecentlyUsedItemsService>();
            services.AddSingleton<IProjectManager, ProjectManager>();
            services.AddSingleton<IProjectEvents, ProjectEvents>();
            services.AddTransient<IArchiveManagerLoader, ArchiveManagerLoader>();
            services.AddOptions<Globals>().Bind(context.Configuration.GetSection("Globals"));
            services.AddSingleton<ITweakDBService, TweakDBService>();
            services.AddSingleton<ILocKeyService, LocKeyServiceExt>();
            services.AddSingleton<IModifierViewStateService, ModifierViewStateService>();
            services.AddSingleton<IModTools, ModTools>();
            services.AddTransient<MeshTools>();
            services.AddSingleton<GeometryCacheService>();
            services.AddTransient<MockGameController>();
            services.AddTransient<RED4Controller>();
            services.AddTransient<IGameControllerFactory, GameControllerFactory>();
            services.AddSingleton<IPluginService, PluginService>();
            services.AddSingleton<AppScriptService>();
            services.AddSingleton<ScriptService>(provider => provider.GetRequiredService<AppScriptService>());
            services.AddSingleton<IConsoleFunctions, ConsoleFunctions>();
            services.AddSingleton<ImportExportHelper>();
            services.AddSingleton<Cr2WTools>();
            services.AddSingleton<ICvmTools, CvmTools>();
            services.AddSingleton<ProjectResourceTools>();
            services.AddSingleton<DocumentTools>();
            services.AddSingleton<SceneLipsyncTools>();
            services.AddSingleton<TemplateFileTools>();
            services.AddSingleton<ArchiveXlItemService>();
            services.AddSingleton<INodeWrapperFactory, NodeWrapperFactory>();
            services.AddSingleton<INodeSelectionService, NodeSelectionService>();
            services.AddSingleton<NodePropertiesSelectionService>();
            services.AddSingleton<IConverterCacheService, ConverterCacheService>();
            services.AddSingleton<TimelineService>();
            services.AddSingleton(provider => new RedTypeTemplateService(
                provider.GetRequiredService<ILoggerService>(),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "Templates"),
                ISettingsManager.GetUserTemplateDir()));
            services.AddTransient<IPageViewModelFactory, PageViewModelFactory>();
            services.AddTransient<IDialogViewModelFactory, DialogViewModelFactory>();
            services.AddTransient<IDocumentTabViewmodelFactory, DocumentTabViewmodelFactory>();
            services.AddTransient<IChunkViewmodelFactory, ChunkViewmodelFactory>();
            services.AddTransient<IPaneViewModelFactory, PaneViewModelFactory>();
            services.AddTransient<IDocumentViewmodelFactory, DocumentViewmodelFactory>();
            services.AddTransient<SearchAndReplaceDialogViewModel>();
            services.AddTransient<HashToolViewModel>();
            services.AddTransient<InputDialogViewModel>();
            services.AddTransient<CreateMaterialsDialogViewModel>();
            services.AddTransient<RenameDialogViewModel>();
            services.AddTransient<SaveGameSelectionDialogModel>();
            services.AddTransient<LaunchProfilesViewModel>();
            services.AddTransient<MaterialsRepositoryViewModel>();
            services.AddTransient<NewFileViewModel>();
            services.AddTransient<SoundModdingViewModel>();
            services.AddTransient<FirstSetupViewModel>();
            services.AddTransient<ProjectWizardViewModel>();
            services.AddTransient<ChooseCollectionViewModel>();
            services.AddTransient<RedTypeTemplateManagerViewModel>();
            services.AddTransient<RedDocumentViewToolbarModel>();
            services.AddSingleton<AppViewModel>();
            services.AddTransient<RibbonViewModel>();
            services.AddTransient<MenuBarViewModel>();
            services.AddTransient<StatusBarViewModel>();
            services.AddTransient<HomePageViewModel>();
            services.AddTransient<WelcomePageViewModel>();
            services.AddTransient<PluginsToolViewModel>();
            services.AddTransient<SettingsPageViewModel>();
            services.AddTransient<AssetBrowserViewModel>();
            services.AddSingleton<ProjectExplorerViewModel>();
            services.AddSingleton<PropertiesViewModel>();
            services.AddSingleton<LogViewModel>();
            services.AddSingleton<LocKeyBrowserViewModel>();
            services.AddSingleton<TweakBrowserViewModel>();
            services.AddSingleton<ExportViewModel>();
            services.AddSingleton<ImportViewModel>();
            services.AddSingleton<ScriptManagerViewModel>();
            services.AddSingleton(provider => ProjectStore.CreateDefault(AppContext.BaseDirectory,
                provider.GetRequiredService<IProjectManager>(), provider.GetRequiredService<IArchiveManager>()));
            services.AddSingleton<Views.Shell.MainView>();
            services.AddSingleton(provider => new MainWindow(args.FirstOrDefault(
                argument => argument.EndsWith(".archive", StringComparison.OrdinalIgnoreCase)),
                provider.GetRequiredService<ProjectStore>(), provider.GetRequiredService<AppViewModel>(),
                provider.GetRequiredService<IArchiveManager>(), provider.GetRequiredService<IModifierViewStateService>(),
                provider.GetRequiredService<ISettingsManager>(), provider.GetRequiredService<IArchiveManagerLoader>()));
        });
}
