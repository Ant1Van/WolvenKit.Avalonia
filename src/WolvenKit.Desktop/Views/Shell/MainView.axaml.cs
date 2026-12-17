using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Services;

namespace WolvenKit.Desktop.Views.Shell;

public partial class MainView : Window
{
    private readonly IServiceProvider? _services;
    private readonly AppViewModel? _appViewModel;
    private readonly ILoggerService? _logger;
    private NativeMenu? _macNativeMenu;
    private bool _initialized;

    public MainView()
    {
        InitializeComponent();
    }

    public MainView(
        IServiceProvider services,
        AppViewModel appViewModel,
        MenuBarViewModel menuBarViewModel,
        RibbonViewModel ribbonViewModel,
        StatusBarViewModel statusBarViewModel,
        ILoggerService logger) : this()
    {
        _services = services;
        _appViewModel = appViewModel;
        _logger = logger;

        DataContext = appViewModel;
        PART_MenuBar.DataContext = menuBarViewModel;
        PART_Ribbon.DataContext = ribbonViewModel;
        PART_StatusBar.DataContext = statusBarViewModel;

        RegisterAdditionalDialogTemplates();
        RegisterHotkeys();
        WireMenuAndOverlayEvents();

        Opened += OnMainViewOpened;
        Closing += OnMainViewClosing;
    }

    private void RegisterAdditionalDialogTemplates()
    {
        if (_services is null || _appViewModel is null || _logger is null)
        {
            return;
        }

        // Fallback & specialized in-window dialog templates (e.g. ScriptManagerView, Sprint 5 wizards)
        PART_ActiveDialogContent.DataTemplates.Add(new FuncDataTemplate<ScriptManagerViewModel>((vm, _) =>
        {
            var view = new ScriptManagerView { Width = 780, Height = 520 };
            view.Connect(
                vm,
                _services.GetRequiredService<AppScriptService>(),
                s => _logger.Info(s),
                e => _logger.Error(e),
                () => _appViewModel.GetToolViewModel<ProjectExplorerViewModel>().RefreshCommand.Execute(null));
            var wrapper = new DockPanel();
            var closeBtn = new Button
            {
                Content = "Close",
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 8),
                Command = _appViewModel.CloseModalCommand,
            };
            closeBtn.Classes.Add("wk-surface");
            DockPanel.SetDock(closeBtn, Avalonia.Controls.Dock.Bottom);
            wrapper.Children.Add(closeBtn);
            wrapper.Children.Add(view);
            return wrapper;
        }));

        PART_ActiveDialogContent.DataTemplates.Add(new FuncDataTemplate<DialogViewModel>((vm, _) =>
        {
            var stack = new StackPanel { Spacing = 14, Margin = new Thickness(24), Width = 460 };
            stack.Children.Add(new TextBlock
            {
                Text = vm?.GetType().Name.Replace("ViewModel", string.Empty) ?? "Dialog",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White,
            });
            stack.Children.Add(new TextBlock
            {
                Text = "This specialized dialog view is scheduled for UI Sprint 5.",
                Foreground = Brush.Parse("#A8A8A8"),
                TextWrapping = TextWrapping.Wrap,
            });
            var closeBtn = new Button
            {
                Content = "Close",
                MinWidth = 88,
                HorizontalAlignment = HorizontalAlignment.Right,
                Command = _appViewModel.CloseModalCommand,
            };
            closeBtn.Classes.Add("wk-accent");
            stack.Children.Add(closeBtn);
            return stack;
        }));
    }

    private void RegisterHotkeys()
    {
        if (_appViewModel is null)
        {
            return;
        }

        KeyBindings.Add(new KeyBinding
        {
            Gesture = PlatformHotkeyHelper.CreateCommandGesture(Key.N),
            Command = _appViewModel.NewFileCommand,
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = PlatformHotkeyHelper.CreateCommandGesture(Key.S),
            Command = _appViewModel.SaveFileCommand,
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = PlatformHotkeyHelper.CreateCommandGesture(Key.S, shift: true),
            Command = _appViewModel.SaveAllCommand,
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = PlatformHotkeyHelper.CreateCommandGesture(Key.B),
            Command = _appViewModel.PackModCommand,
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = PlatformHotkeyHelper.CreateCommandGesture(Key.R),
            Command = _appViewModel.ReloadFileCommand,
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = PlatformHotkeyHelper.CreateCommandGesture(Key.W),
            Command = new RelayCommand(() => PART_DockingAdapter.CloseActiveDocument()),
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.Escape),
            Command = _appViewModel.CloseModalCommand,
        });
    }

    private void WireMenuAndOverlayEvents()
    {
        PART_MenuBar.SaveDefaultLayoutRequested += (_, _) => PART_DockingAdapter.SaveDefaultLayout();
        PART_MenuBar.ResetDefaultLayoutRequested += (_, _) => PART_DockingAdapter.ResetDefaultLayout();
        PART_MenuBar.SaveProjectLayoutRequested += (_, _) => PART_DockingAdapter.SaveProjectLayout();
        PART_MenuBar.ResetProjectLayoutRequested += (_, _) => PART_DockingAdapter.ResetProjectLayout();
        PART_MenuBar.NativeMenuRebuildRequested += (_, _) => SyncMacNativeMenu();

        PART_DialogBackdrop.PointerPressed += (_, _) =>
        {
            if (_appViewModel?.IsDialogShown == true)
            {
                _appViewModel.CloseDialogCommand.Execute(null);
            }
        };
    }

    private async void OnMainViewOpened(object? sender, EventArgs e)
    {
        if (_initialized || _services is null || _appViewModel is null || _logger is null)
        {
            return;
        }

        _initialized = true;

        DesktopInteractionsRegistrar.Register(this, _services);
        PART_DockingAdapter.Initialize(_appViewModel, _logger);
        SyncMacNativeMenu();

        await InitializeAppSafelyAsync();
    }

    private async Task InitializeAppSafelyAsync()
    {
        if (_appViewModel is null)
        {
            return;
        }

        try
        {
            await _appViewModel.InitializeAsync();
            PART_Ribbon.RefreshLaunchProfiles();
        }
        catch (Exception ex)
        {
            _logger?.Error(ex);
        }
    }

    private void OnMainViewClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!PART_DockingAdapter.CloseAll())
        {
            e.Cancel = true;
            return;
        }

        try
        {
            PART_DockingAdapter.SaveDefaultLayout();
            if (_appViewModel?.ActiveProject is not null)
            {
                PART_DockingAdapter.SaveProjectLayout();
            }
        }
        catch
        {
            // Never block window closing due to layout save errors.
        }

        PART_DockingAdapter.CloseAllFloatingWindows();
    }

    private void SyncMacNativeMenu()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        if (_macNativeMenu is null)
        {
            _macNativeMenu = new NativeMenu();
            PART_MenuBar.PopulateNativeMenu(_macNativeMenu);
            NativeMenu.SetMenu(this, _macNativeMenu);
        }
        else
        {
            PART_MenuBar.PopulateNativeMenu(_macNativeMenu);
        }
    }
}
