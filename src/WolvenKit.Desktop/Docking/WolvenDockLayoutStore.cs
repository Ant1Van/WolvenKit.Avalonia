using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using WolvenKit.App.Services;

namespace WolvenKit.Desktop.Docking;

public sealed class WolvenDockLayoutSnapshot
{
    public int Version { get; set; } = 1;
    public double LeftProportion { get; set; } = 0.22;
    public double CenterProportion { get; set; } = 0.56;
    public double RightProportion { get; set; } = 0.22;
    public double LeftTopProportion { get; set; } = 0.67;
    public double LeftBottomProportion { get; set; } = 0.33;
    public double CenterTopProportion { get; set; } = 0.33;
    public double CenterMidProportion { get; set; } = 0.45;
    public double CenterBottomProportion { get; set; } = 0.22;
    public double RightTopProportion { get; set; } = 0.50;
    public double RightBottomProportion { get; set; } = 0.50;
    public Dictionary<string, bool> ToolVisibility { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Persists Avalonia dock proportions and pane visibility to <c>DockStates.avalonia.json</c>
/// and <c>&lt;ProjectRoot&gt;/layout.avalonia.json</c> without overwriting Windows Syncfusion <c>layout.xml</c>.
/// </summary>
public static class WolvenDockLayoutStore
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true,
    };

    public static string GetDefaultLayoutPath() =>
        Path.Combine(ISettingsManager.GetAppData(), "DockStates.avalonia.json");

    public static string GetProjectLayoutPath(string projectDirectory) =>
        Path.Combine(projectDirectory, "layout.avalonia.json");

    public static void Save(string path, WolvenDockLayoutSnapshot snapshot)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(snapshot, s_jsonOptions);
        File.WriteAllText(path, json);
    }

    public static WolvenDockLayoutSnapshot? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<WolvenDockLayoutSnapshot>(json, s_jsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
