using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Views.Dialogs.Windows;

namespace WolvenKit.Desktop.Services;

/// <summary>
/// Wires <see cref="Interactions"/> delegates to cross-platform Avalonia windows, clipboard,
/// storage pickers, and safe trash deletion.
/// </summary>
public static class DesktopInteractionsRegistrar
{
    public static void Register(Window ownerWindow, IServiceProvider services)
    {
        var notifications = services.GetService<INotificationService>();
        var logger = services.GetService<ILoggerService>();

        // Clipboard
        Interactions.SetClipboardText = text =>
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            AvaloniaModalBridge.RunSync(async owner =>
            {
                var topLevel = TopLevel.GetTopLevel(owner ?? ownerWindow);
                if (topLevel?.Clipboard is not null)
                {
                    await topLevel.Clipboard.SetTextAsync(text);
                }
            }, ownerWindow);
        };

        Interactions.GetClipboardText = () =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var topLevel = TopLevel.GetTopLevel(owner ?? ownerWindow);
                return topLevel?.Clipboard is not null
                    ? await topLevel.Clipboard.TryGetTextAsync()
                    : null;
            }, fallback: null, preferredOwner: ownerWindow);

        // Native Storage Pickers
        Interactions.ShowOpenFileDialog = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var topLevel = TopLevel.GetTopLevel(owner ?? ownerWindow);
                if (topLevel?.StorageProvider is null)
                {
                    return [];
                }

                var options = new FilePickerOpenOptions
                {
                    Title = string.IsNullOrWhiteSpace(args.title) ? "Open File" : args.title,
                    AllowMultiple = args.multiSelect,
                    FileTypeFilter = ParseFilterString(args.filter),
                    SuggestedStartLocation = await TryGetFolderAsync(topLevel.StorageProvider, args.initialDirectory),
                };

                var picked = await topLevel.StorageProvider.OpenFilePickerAsync(options);
                return picked
                    .Select(static f => f.TryGetLocalPath())
                    .Where(static p => !string.IsNullOrEmpty(p))
                    .Cast<string>()
                    .ToArray();
            }, fallback: [], preferredOwner: ownerWindow);

        Interactions.ShowSaveFileDialog = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var topLevel = TopLevel.GetTopLevel(owner ?? ownerWindow);
                if (topLevel?.StorageProvider is null)
                {
                    return null;
                }

                var options = new FilePickerSaveOptions
                {
                    Title = string.IsNullOrWhiteSpace(args.title) ? "Save File" : args.title,
                    SuggestedFileName = args.defaultFileName,
                    FileTypeChoices = ParseFilterString(args.filter),
                    SuggestedStartLocation = await TryGetFolderAsync(topLevel.StorageProvider, args.initialDirectory),
                };

                var picked = await topLevel.StorageProvider.SaveFilePickerAsync(options);
                return picked?.TryGetLocalPath();
            }, fallback: null, preferredOwner: ownerWindow);

        Interactions.ShowOpenFolderDialog = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var topLevel = TopLevel.GetTopLevel(owner ?? ownerWindow);
                if (topLevel?.StorageProvider is null)
                {
                    return null;
                }

                var options = new FolderPickerOpenOptions
                {
                    Title = string.IsNullOrWhiteSpace(args.title) ? "Select Folder" : args.title,
                    AllowMultiple = false,
                    SuggestedStartLocation = await TryGetFolderAsync(topLevel.StorageProvider, args.initialDirectory),
                };

                var picked = await topLevel.StorageProvider.OpenFolderPickerAsync(options);
                return picked.FirstOrDefault()?.TryGetLocalPath();
            }, fallback: null, preferredOwner: ownerWindow);

        // Safe Cross-Platform Move-To-Trash (macOS ~/.Trash, XDG Trash on Linux, delete fallback)
        Interactions.MoveToTrash = MovePathToTrashSafely;

        // Core Modal Dialogs
        Interactions.ShowConfirmation = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = new WolvenMessageBox(args.text, args.caption, args.image, args.buttons);
                return owner is not null
                    ? await dlg.ShowDialog<WMessageBoxResult>(owner)
                    : WMessageBoxResult.Cancel;
            }, fallback: WMessageBoxResult.Cancel, preferredOwner: ownerWindow);

        Interactions.ShowSaveUnsavedChangesDialog = fileName =>
            Interactions.ShowConfirmation((
                $"Do you want to save changes to '{fileName}' before closing?",
                "Unsaved Changes",
                WMessageBoxImage.Warning,
                WMessageBoxButtons.YesNoCancel));

        Interactions.ShowPopupWithWeblink = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = new WolvenMessageBox(
                    args.text,
                    args.title,
                    args.image,
                    WMessageBoxButtons.Ok,
                    args.link,
                    args.buttonText);
                return owner is not null
                    ? await dlg.ShowDialog<WMessageBoxResult>(owner)
                    : WMessageBoxResult.OK;
            }, fallback: WMessageBoxResult.OK, preferredOwner: ownerWindow);

        Interactions.AskForTextInput = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = new InputDialogWindow(args.dialogueTitle, args.dialogueTitle, args.defaultValue);
                if (owner is null)
                {
                    return string.Empty;
                }

                var res = await dlg.ShowDialog<Tuple<string, bool>?>(owner);
                return res?.Item1 ?? string.Empty;
            }, fallback: string.Empty, preferredOwner: ownerWindow);

        Interactions.Rename = originalName =>
            Interactions.AskForTextInput(("Rename", originalName));

        Interactions.RenameAndRefactor = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = new InputDialogWindow(
                    "Rename",
                    "Enter new name or relative path:",
                    args.currentPath,
                    showRefactorCheckbox: args.showCheckbox);
                if (owner is null)
                {
                    return Tuple.Create(string.Empty, false);
                }

                var res = await dlg.ShowDialog<Tuple<string, bool>?>(owner);
                return res ?? Tuple.Create(string.Empty, false);
            }, fallback: Tuple.Create(string.Empty, false), preferredOwner: ownerWindow);

        Interactions.AskForFolderPathInput = args =>
            Interactions.AskForTextInput((string.IsNullOrWhiteSpace(args.Item1) ? "Enter folder path" : args.Item1, string.Empty));

        Interactions.DeleteFiles = files =>
        {
            var list = files.ToList();
            if (list.Count == 0)
            {
                return false;
            }

            var preview = string.Join(Environment.NewLine, list.Take(10));
            if (list.Count > 10)
            {
                preview += $"{Environment.NewLine}... and {list.Count - 10} more";
            }

            var res = Interactions.ShowConfirmation((
                $"Delete {list.Count} item(s)?{Environment.NewLine}{Environment.NewLine}{preview}",
                "Confirm Delete",
                WMessageBoxImage.Warning,
                WMessageBoxButtons.YesNo));
            return res == WMessageBoxResult.Yes;
        };

        Interactions.ShowFirstTimeSetup = () =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var vm = services.GetRequiredService<FirstSetupViewModel>();
                var dlg = new FirstSetupWindow(vm);
                return owner is not null && await dlg.ShowDialog<bool>(owner);
            }, fallback: false, preferredOwner: ownerWindow);

        Interactions.AskForDropdownOption = args =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = UtilityModalDialogs.CreateDropdownDialog(
                    args.options ?? [],
                    args.title,
                    args.text,
                    args.showInputBar == true,
                    args.buttonText);
                return owner is not null
                    ? await dlg.ShowDialog<string?>(owner) ?? string.Empty
                    : string.Empty;
            }, fallback: string.Empty, preferredOwner: ownerWindow);

        Interactions.ShowDictionaryAsCopyableList = options =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = UtilityModalDialogs.CreateCopyableDictionaryDialog(options);
                return owner is not null && await dlg.ShowDialog<bool>(owner);
            }, fallback: false, preferredOwner: ownerWindow);

        Interactions.ShowChecklistDialogue = options =>
            AvaloniaModalBridge.RunSync(async owner =>
            {
                var dlg = UtilityModalDialogs.CreateChecklistDialog(options);
                return owner is not null
                    ? await dlg.ShowDialog<ShowChecklistDialogViewModel?>(owner)
                    : null;
            }, fallback: null, preferredOwner: ownerWindow);

        // Sprint 5 specialized wizards: log friendly notice instead of failing silently
        void NotifyNotYetPorted(string wizardName)
        {
            logger?.Info($"{wizardName} UI wizard is scheduled for UI Sprint 5.");
            notifications?.Info($"{wizardName} wizard will be available in UI Sprint 5.");
        }

        Interactions.ShowLaunchProfilesView = () => { NotifyNotYetPorted("Launch Profiles"); return false; };
        Interactions.ShowMaterialRepositoryView = () => { NotifyNotYetPorted("Depot Generator"); return false; };
        Interactions.ShowArchiveXlFilesView = _ => { NotifyNotYetPorted("ArchiveXL Clothing"); return null; };
        Interactions.ShowPhotoModeDialogue = _ => { NotifyNotYetPorted("Photo Mode"); return null; };
        Interactions.ShowCopyMeshAppearancesDialogue = _ => { NotifyNotYetPorted("Copy Mesh Appearances"); return null; };
    }

    public static IReadOnlyList<FilePickerFileType> ParseFilterString(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return [FilePickerFileTypes.All];
        }

        var parts = filter.Split('|', StringSplitOptions.TrimEntries);
        var result = new List<FilePickerFileType>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var label = parts[i];
            var patterns = parts[i + 1]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            if (patterns.Count > 0)
            {
                result.Add(new FilePickerFileType(label) { Patterns = patterns });
            }
        }

        return result.Count > 0 ? result : [FilePickerFileTypes.All];
    }

    private static async Task<IStorageFolder?> TryGetFolderAsync(IStorageProvider provider, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return null;
        }

        try
        {
            return await provider.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(path)));
        }
        catch
        {
            return null;
        }
    }

    public static void MovePathToTrashSafely(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var isDir = Directory.Exists(path);
        var isFile = !isDir && File.Exists(path);
        if (!isDir && !isFile)
        {
            return;
        }

        try
        {
            string? trashDir = null;
            if (OperatingSystem.IsMacOS())
            {
                trashDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash");
            }
            else if (OperatingSystem.IsLinux())
            {
                var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                if (string.IsNullOrWhiteSpace(xdgData))
                {
                    xdgData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
                }

                trashDir = Path.Combine(xdgData, "Trash", "files");
            }

            if (!string.IsNullOrEmpty(trashDir))
            {
                Directory.CreateDirectory(trashDir);
                var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var dest = Path.Combine(trashDir, name);
                if (File.Exists(dest) || Directory.Exists(dest))
                {
                    var stem = Path.GetFileNameWithoutExtension(name);
                    var ext = Path.GetExtension(name);
                    dest = Path.Combine(trashDir, $"{stem}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{ext}");
                }

                if (isDir)
                {
                    Directory.Move(path, dest);
                }
                else
                {
                    File.Move(path, dest);
                }

                return;
            }
        }
        catch
        {
            // Fall through to direct deletion if cross-volume move fails.
        }

        if (isDir)
        {
            Directory.Delete(path, recursive: true);
        }
        else
        {
            File.Delete(path);
        }
    }
}
