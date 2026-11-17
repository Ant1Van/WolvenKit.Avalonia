using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
namespace WolvenKit.Presentation;

public enum FolderScope { Archive, Project }
public sealed partial class FolderNode : ObservableObject
{
    public string Name { get; }
    public string Path { get; }
    public string ArchiveId { get; }
    public FolderScope Scope { get; }
    public bool IsDirectory { get; }
    public bool IsMore { get; }
    public bool IsPlaceholder { get; }
    public int Offset { get; }
    public FolderNode? Parent { get; }
    public bool IsLoaded { get; set; }
    [ObservableProperty] private bool isExpanded;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveRowStatus))]
    private string archiveState = "";
    public string ArchiveRowStatus => ArchiveState.StartsWith("Partial", StringComparison.Ordinal) ? "Partial" :
        ArchiveState.StartsWith("Loading", StringComparison.Ordinal) ? "Loading…" :
        ArchiveState.StartsWith("Unsupported", StringComparison.Ordinal) ? "Unsupported" :
        ArchiveState.StartsWith("Error", StringComparison.Ordinal) ? "Error" : ArchiveState;
    public ObservableCollection<FolderNode> Children { get; } = [];
    public FolderNode(string name, string path, FolderScope scope, string archiveId = "", bool isDirectory = true,
        FolderNode? parent = null, bool isMore = false, int offset = 0, bool isPlaceholder = false)
    {
        Name = name; Path = path; Scope = scope; ArchiveId = archiveId; IsDirectory = isDirectory; Parent = parent; IsMore = isMore; Offset = offset; IsPlaceholder = isPlaceholder;
        if (isDirectory && !isPlaceholder) Children.Add(new("Loading…", "", scope, isDirectory: false, isPlaceholder: true));
    }
}
