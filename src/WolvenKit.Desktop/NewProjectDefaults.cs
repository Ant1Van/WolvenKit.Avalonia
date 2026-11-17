using System.Diagnostics;
using System.Text.Json;
using WolvenKit.Presentation;
using WolvenKit.Projects;

namespace WolvenKit.Desktop;

// Wizard defaults only. Project recents and workspace state have their own lifecycle.
internal sealed record NewProjectDefaults(string? LastParent = null, string? DefaultParent = null,
    string? Author = null, string? Email = null)
{
    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WolvenKit.Avalonia", "new-project-defaults.json");

    internal static NewProjectDefaults Load()
    {
        try
        {
            ProjectPaths.RejectLinks(SettingsPath);
            var file = new FileInfo(SettingsPath);
            if (file.Exists && file.Length <= 64 * 1024)
                return JsonSerializer.Deserialize<NewProjectDefaults>(File.ReadAllBytes(file.FullName)) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Cannot read New Project defaults: {0}", error.Message);
        }
        return new();
    }

    internal void Remember(NewProjectWizardViewModel wizard)
    {
        try
        {
            var file = SettingsPath;
            ProjectPaths.RejectLinks(file);
            var directory = Path.GetDirectoryName(file)!;
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, $".new-project-{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, this with
                {
                    LastParent = Path.GetFullPath(wizard.Parent),
                    Author = string.IsNullOrEmpty(Author) ? wizard.Metadata.Author : Author
                });
                stream.Flush(true);
            }
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Cannot save New Project defaults: {0}", error.Message);
        }
    }
}
