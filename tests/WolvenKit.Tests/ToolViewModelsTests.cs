using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class ToolViewModelsTests
{
    [Fact]
    public void LogViewModel_CapturesSerilogEvents_AndFiltersByLevelAndText()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var logger = host.Services.GetRequiredService<ILoggerService>();
        var logVm = host.Services.GetRequiredService<LogViewModel>();
        logVm.Clear();

        logger.Debug("hidden debug message");
        logger.Info("archive loaded");
        logger.Success("packed mod successfully");
        logger.Warning("missing hash");
        logger.Error("disk full");

        // Debug is off by default
        Assert.Equal(4, logVm.Entries.Count);
        Assert.Contains(logVm.Entries, e => e.Level == AppLogLevel.Info && e.Message == "archive loaded");
        Assert.Contains(logVm.Entries, e => e.Level == AppLogLevel.Success && e.Message == "packed mod successfully");
        Assert.Contains(logVm.Entries, e => e.Level == AppLogLevel.Warning && e.Message == "missing hash");
        Assert.Contains(logVm.Entries, e => e.Level == AppLogLevel.Error && e.Message == "disk full");

        // Enable Debug level
        logVm.ToggleFilterLevel("0");
        Assert.Equal(5, logVm.Entries.Count);

        // Search filter
        logVm.SearchText = "packed";
        var single = Assert.Single(logVm.Entries);
        Assert.Equal(AppLogLevel.Success, single.Level);

        logVm.Clear();
        Assert.Empty(logVm.Entries);
    }

    [Fact]
    public void LocKeyBrowserViewModel_ResolvesFromDiAndHandlesEmptyAndLanguageChanges()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var locVm = host.Services.GetRequiredService<LocKeyBrowserViewModel>();
        var locService = host.Services.GetRequiredService<ILocKeyService>();

        Assert.Equal(LocKeyBrowserViewModel.ToolTitle, locVm.Name);
        Assert.Equal(LocKeyBrowserViewModel.ToolContentId, locVm.ContentId);

        locService.Language = EGameLanguage.en_us;
        locVm.SetupLocKeys();
        Assert.NotNull(locVm.LocKeys);
        Assert.Equal("", locVm.SelectedPrimaryKey);
        Assert.Equal("", locVm.SelectedSecondaryKey);
        Assert.Equal("", locVm.SelectedContent);
    }

    [Fact]
    public async Task TweakBrowserViewModel_ResolvesFromDi_AndHandlesMissingAndRealTweakDb()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var tweakVm = host.Services.GetRequiredService<TweakBrowserViewModel>();

        Assert.Equal(TweakBrowserViewModel.ToolTitle, tweakVm.Name);
        Assert.Equal(TweakBrowserViewModel.ToolContentId, tweakVm.ContentId);

        // Non-existent directory returns false cleanly
        var missingDir = Path.Combine(Path.GetTempPath(), "wk-no-game-" + Guid.NewGuid().ToString("N"));
        Assert.False(await tweakVm.LoadTweakDBAsync(missingDir));

        // Verify TweakEntry formatting for resolved and unresolved IDs
        var resolved = new TweakBrowserViewModel.TweakEntry((TweakDBID)"Items.FirstAidWhiffV0");
        Assert.True(resolved.IsResolved);
        Assert.Equal("Items.FirstAidWhiffV0", resolved.DisplayName);

        var unresolved = new TweakBrowserViewModel.TweakEntry((TweakDBID)0x0102030405060708UL);
        Assert.False(unresolved.IsResolved);
        Assert.StartsWith("<TDBID:", unresolved.DisplayName, StringComparison.Ordinal);

        // If local Steam Cyberpunk 2077 installation exists on this machine, verify real TweakDB loading & YAML export
        var steamRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "Steam", "steamapps", "common", "Cyberpunk 2077");
        if (File.Exists(Path.Combine(steamRoot, "r6", "cache", "tweakdb_ep1.bin")) ||
            File.Exists(Path.Combine(steamRoot, "r6", "cache", "tweakdb.bin")))
        {
            WolvenKit.Codec.NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
            var hashes = host.Services.GetRequiredService<IHashService>();
            if (hashes is HashServiceExt ext)
                ext.Load();
            Assert.True(await tweakVm.LoadTweakDBAsync(steamRoot));
            Assert.True(tweakVm.Records.Count > 1000, $"Expected 1000+ TweakDB records, got {tweakVm.Records.Count}");

            tweakVm.SearchText = "BaseStats.Health";
            var match = tweakVm.Records.FirstOrDefault(r => r.DisplayName == "BaseStats.Health")
                ?? tweakVm.Records.FirstOrDefault(r => r.RecordTypeName == "ConstantStatModifier");
            if (match is not null)
            {
                tweakVm.SelectedRecordEntry = match;
                Assert.Single(tweakVm.SelectedRecord);
                var yaml = tweakVm.GenerateSelectedRecordYaml();
                Assert.False(string.IsNullOrWhiteSpace(yaml));
                Assert.Contains(match.DisplayName, yaml!, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void SettingsManager_RoundTripsDtoProperties()
    {
        var manager = new SettingsManager
        {
            ModderName = "TestModder",
            ModderEmail = "modder@example.com",
            UseAuthorNameAsSubfolder = true,
            GameLanguage = EGameLanguage.ru_ru,
            ShowCNameAsHex = true,
            ShowVerboseLogOutput = true
        };

        var dto = new SettingsDto(manager);
        var restored = dto.ToSettingsManager();

        Assert.Equal("TestModder", restored.ModderName);
        Assert.Equal("modder@example.com", restored.ModderEmail);
        Assert.True(restored.UseAuthorNameAsSubfolder);
        Assert.Equal(EGameLanguage.ru_ru, restored.GameLanguage);
        Assert.True(restored.ShowCNameAsHex);
        Assert.True(restored.ShowVerboseLogOutput);
    }
}
