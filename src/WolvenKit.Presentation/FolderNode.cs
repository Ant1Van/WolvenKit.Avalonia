using System.Collections.ObjectModel;
namespace WolvenKit.Presentation;

public enum FolderScope { Archive, Project }
public sealed class FolderNode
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
    public ObservableCollection<FolderNode> Children { get; } = [];
    public FolderNode(string name, string path, FolderScope scope, string archiveId = "", bool isDirectory = true,
        FolderNode? parent = null, bool isMore = false, int offset = 0, bool isPlaceholder = false)
    {
        Name = name; Path = path; Scope = scope; ArchiveId = archiveId; IsDirectory = isDirectory; Parent = parent; IsMore = isMore; Offset = offset; IsPlaceholder = isPlaceholder;
        if (isDirectory && !isPlaceholder) Children.Add(new("Loading…", "", scope, isDirectory: false, isPlaceholder: true));
    }
}
