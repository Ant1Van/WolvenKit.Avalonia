using System.Text.Json;
using System.Text.Json.Serialization;

namespace WolvenKit.Application;

public enum ArchiveLayout { Pc, Mac }
public sealed record GameInstallation(string Root, ArchiveLayout Layout);

public sealed class GameInstallationStore(string path)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<ArchiveLayout>(allowIntegerValues: false) }
    };

    public GameInstallation? Load()
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length > 16_384) throw new InvalidDataException("The installation settings file is too large.");
            var selection = JsonSerializer.Deserialize<GameInstallation>(input, Options);
            if (selection is null || string.IsNullOrWhiteSpace(selection.Root) ||
                !Path.IsPathFullyQualified(selection.Root) || !Enum.IsDefined(selection.Layout))
                throw new InvalidDataException("The saved game installation is invalid. Choose the installation again.");
            return selection;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (JsonException error)
        {
            throw new InvalidDataException("The game installation settings could not be read. Choose the installation again.", error);
        }
    }

    public void Save(GameInstallation installation)
    {
        var destination = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, installation, Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
