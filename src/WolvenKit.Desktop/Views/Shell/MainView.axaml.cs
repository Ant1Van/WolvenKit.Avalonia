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

        RegisterHotkeys();
        WireMenuAndOverlayEvents();

        Opened += OnMainViewOpened;
        Closing += OnMainViewClosing;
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
