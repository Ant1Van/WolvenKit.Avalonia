using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Projects;

namespace WolvenKit.Presentation;

public sealed partial class ProjectSettingsDraft(ProjectSession session) : ObservableObject
{
    internal ProjectSession Session { get; } = session;
    public string Name => Session.Metadata.Name;
    [ObservableProperty] private string modName = session.Metadata.ModName;
    [ObservableProperty] private string? description = session.Metadata.Description;
    [ObservableProperty] private string? author = session.Metadata.Author;
    [ObservableProperty] private string? email = session.Metadata.Email;
    [ObservableProperty] private string? version = session.Metadata.Version;
    [ObservableProperty] private string modIoId = session.Metadata.ModIoId.ToString(CultureInfo.InvariantCulture);
    [ObservableProperty] private string? modIoLogo = session.Metadata.ModIoLogo;

    internal ProjectMetadata GetMetadata()
    {
        if (!int.TryParse(ModIoId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            throw new InvalidDataException("Enter a whole mod.io ID between −2147483648 and 2147483647.");
        return Session.Metadata with
        {
            ModName = ModName, Description = Description, Author = Author, Email = Email,
            Version = Version, ModIoId = id, ModIoLogo = ModIoLogo
        };
    }
}
