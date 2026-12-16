using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Material.Icons;
using WolvenKit.Common;

namespace WolvenKit.Desktop.Views.Others;

public static class FileIconCatalog
{
    private const string AssetPrefix = "avares://WolvenKit.Desktop/Assets/Icons/Files/";
    private static readonly Uri s_defaultIconUri = new(AssetPrefix + "default.png");
    private static readonly ConcurrentDictionary<string, Bitmap?> s_bitmapCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> s_extensionAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["assbin"] = "mesh",
        ["assxml"] = "mesh",
        ["bin"] = "default",
        ["bmp"] = "xbm",
        ["closeddirimagekey"] = "folderdefault",
        ["dds"] = "xbm",
        ["dlccookedimagekey"] = "folderclosed",
        ["dlcimagekey"] = "folderclosed",
        ["dlcuncookedimagekey"] = "folderclosed",
        ["fbx"] = "mesh",
        ["glb"] = "mesh",
        ["gltf"] = "mesh",
        ["jpeg"] = "xbm",
        ["jpg"] = "xbm",
        ["masklist"] = "mlmask",
        ["modcookedimagekey"] = "folderclosed",
        ["modimagekey"] = "folderclosed",
        ["moduncookedimagekey"] = "folderclosed",
        ["mp3"] = "wem",
        ["obj"] = "mesh",
        ["opendirimagekey"] = "folderopened",
        ["ply"] = "mesh",
        ["png"] = "xbm",
        ["radishimagekey"] = "folderclosed",
        ["rawdlcimagekey"] = "folderclosed",
        ["rawimagekey"] = "folderclosed",
        ["rawmodimagekey"] = "folderclosed",
        ["script"] = "default",
        ["stl"] = "mesh",
        ["stp"] = "mesh",
        ["tga"] = "xbm",
        ["visible"] = "tweak",
        ["w2beh"] = "behavior_graph3",
        ["w2behtree"] = "behavior_graph3",
        ["w2cent"] = "entity",
        ["w2phase"] = "quest_phase",
        ["wav"] = "wem",
        ["ws"] = "default",
        ["wscript"] = "reds",
        ["x"] = "mesh",
        ["x3d"] = "mesh",
        ["xl"] = "tweak",
        ["yaml"] = "tweak",
        ["yml"] = "tweak",
    };

    public static bool TryResolveVectorIcon(string? icon, string? fullIcon, out MaterialIconKind kind, out string brushResourceKey)
    {
        var key = !string.IsNullOrEmpty(fullIcon) ? fullIcon : icon ?? string.Empty;

        if (string.Equals(icon, "archive", StringComparison.OrdinalIgnoreCase))
        {
            kind = MaterialIconKind.Archive;
            brushResourceKey = "WolvenKitRed";
            return true;
        }

        switch (key)
        {
            case "ModDirectoryTop":
                kind = MaterialIconKind.Folder;
                brushResourceKey = "WolvenKitRed";
                return true;
            case "ModDirectoryTopOpen":
                kind = MaterialIconKind.FolderOpen;
                brushResourceKey = "WolvenKitRed";
                return true;
            case "RawDirectoryTop":
                kind = MaterialIconKind.Folder;
                brushResourceKey = "WolvenKitTan";
                return true;
            case "RawDirectoryTopOpen":
                kind = MaterialIconKind.FolderOpen;
                brushResourceKey = "WolvenKitTan";
                return true;
            case "ResourceDirectoryTop":
                kind = MaterialIconKind.Folder;
                brushResourceKey = "WolvenKitCyan";
                return true;
            case "ResourceDirectoryTopOpen":
                kind = MaterialIconKind.FolderOpen;
                brushResourceKey = "WolvenKitCyan";
                return true;
            case nameof(ECustomImageKeys.ClosedDirImageKey):
            case "Folder":
                kind = MaterialIconKind.Folder;
                brushResourceKey = "WolvenKitTan";
                return true;
            case nameof(ECustomImageKeys.OpenDirImageKey):
            case "OpenDirImageKeyOpen":
            case "FolderOpen":
                kind = MaterialIconKind.FolderOpen;
                brushResourceKey = "WolvenKitTan";
                return true;
            default:
                kind = default;
                brushResourceKey = "ContentForeground";
                return false;
        }
    }

    public static string NormalizeExtensionKey(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return "default";
        }

        var normalized = extension.Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return "default";
        }

        return s_extensionAliases.TryGetValue(normalized, out var mapped)
            ? mapped
            : normalized;
    }

    public static Uri ResolveAssetUri(string? extension)
    {
        var key = NormalizeExtensionKey(extension);
        var candidate = new Uri(AssetPrefix + key + ".png");
        return AssetLoader.Exists(candidate) ? candidate : s_defaultIconUri;
    }

    public static Bitmap? GetBitmap(string? extension)
    {
        var key = NormalizeExtensionKey(extension);
        return s_bitmapCache.GetOrAdd(key, static normalizedKey =>
        {
            var uri = new Uri(AssetPrefix + normalizedKey + ".png");
            if (!AssetLoader.Exists(uri))
            {
                uri = s_defaultIconUri;
            }

            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        });
    }
}
