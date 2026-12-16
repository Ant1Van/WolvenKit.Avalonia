using WolvenKit.App.Interaction;

namespace WolvenKit.App.Helpers;

/// <summary>
/// Cross-platform folder picker shim replacing the Win32 COM FolderPicker.
/// Delegates to <see cref="Interactions.ShowOpenFolderDialog"/>.
/// </summary>
public class FolderPicker
{
    public string? Title { get; set; }
    public string? InputPath { get; set; }
    public string? ResultPath { get; private set; }
    public string? ResultName { get; private set; }
    public bool ForceFileSystem { get; set; }
    public bool Multiselect { get; set; }

    public bool? ShowDialog()
    {
        var selected = Interactions.ShowOpenFolderDialog((Title ?? "Select Folder", InputPath));
        if (string.IsNullOrWhiteSpace(selected))
        {
            return false;
        }

        ResultPath = selected;
        ResultName = System.IO.Path.GetFileName(selected.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        return true;
    }
}
