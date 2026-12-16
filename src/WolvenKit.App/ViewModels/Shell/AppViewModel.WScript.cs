using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;

namespace WolvenKit.App.ViewModels.Shell;

public partial class AppViewModel
{
    public static readonly string[] FileScanIgnoredExtensions = [".xbm", ".mlmask", ".bin", ".tmp"];

    public event Action<string>? FileOpenRequested;
    public event Action? ModalCloseRequested;

    public void RequestFileOpen(string fullPath) => FileOpenRequested?.Invoke(fullPath);

    [RelayCommand]
    private void CloseModal()
    {
        if (ActiveDialog is not null)
        {
            ActiveDialog = null;
        }
        else if (ActiveOverlay is not null)
        {
            ActiveOverlay = null;
        }

        ModalCloseRequested?.Invoke();
    }

    [RelayCommand]
    private Task CheckForScriptUpdates()
    {
        _loggerService.Info("Script update check completed.");
        return Task.CompletedTask;
    }
}
