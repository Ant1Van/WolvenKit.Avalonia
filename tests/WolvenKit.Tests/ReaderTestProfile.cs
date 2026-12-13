using Xunit;

namespace WolvenKit.Tests;

[CollectionDefinition(ReaderTestProfile.CollectionName, DisableParallelization = true)]
public sealed class ReaderTestsCollection;

internal sealed class ReaderTestProfile : IDisposable
{
    public const string CollectionName = "Reader desktop profile";
    private const string ProfileFlag = "WK_ASSET_BROWSER_PROFILE";
    private const string ProfileSettings = "WK_ASSET_BROWSER_PROFILE_SETTINGS";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("wk-reader-profile-");
    private readonly string? previousFlag = Environment.GetEnvironmentVariable(ProfileFlag);
    private readonly string? previousSettings = Environment.GetEnvironmentVariable(ProfileSettings);

    public ReaderTestProfile()
    {
        Environment.SetEnvironmentVariable(ProfileFlag, "1");
        Environment.SetEnvironmentVariable(ProfileSettings, directory.FullName);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(ProfileFlag, previousFlag);
        Environment.SetEnvironmentVariable(ProfileSettings, previousSettings);
        directory.Delete(recursive: true);
    }
}
