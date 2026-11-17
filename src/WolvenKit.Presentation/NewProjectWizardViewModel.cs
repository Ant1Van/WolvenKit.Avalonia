using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Projects;

namespace WolvenKit.Presentation;

public sealed partial class NewProjectWizardViewModel(
    string initialParent, string? defaultParent, string? defaultAuthor, string? defaultEmail) : ObservableObject
{
    private bool trackProjectName = true;
    private bool updatingModName;

    [ObservableProperty] private string parent = defaultParent ?? initialParent;
    [ObservableProperty] private string projectName = "";
    [ObservableProperty] private string modName = "";
    [ObservableProperty] private string author = defaultAuthor ?? "";
    [ObservableProperty] private string email = defaultEmail ?? "";
    [ObservableProperty] private string version = "1.0.0";
    [ObservableProperty] private string previewPath = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCreate))] private string validationError = "";
    public bool CanCreate => string.IsNullOrEmpty(ValidationError);

    public ProjectMetadata Metadata => new((ProjectName ?? "").Trim(), (ModName ?? "").Trim(),
        EmptyAsNull(Author), EmptyAsNull(Email), Version: EmptyAsNull(Version));

    partial void OnParentChanged(string value) => Validate();
    partial void OnProjectNameChanged(string value)
    {
        if (trackProjectName)
        {
            updatingModName = true;
            ModName = value;
            updatingModName = false;
        }
        Validate();
    }

    partial void OnModNameChanged(string value)
    {
        if (!updatingModName)
            trackProjectName = false;
        Validate();
    }

    public bool Validate()
    {
        try
        {
            PreviewPath = "";
            PreviewPath = ProjectStore.PreviewNewProjectPath(Parent ?? "", ProjectName ?? "");
            var target = Path.GetDirectoryName(PreviewPath)!;
            if (File.Exists(target) || Directory.Exists(target) || new FileInfo(target).LinkTarget is not null)
                throw new IOException("A file, directory or link already occupies the project folder.");
            if (string.IsNullOrWhiteSpace(ModName))
                throw new InvalidDataException("Enter a mod name.");
            ValidationError = "";
            return true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or
            UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            ValidationError = error.Message;
            return false;
        }
    }

    private static string? EmptyAsNull(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
