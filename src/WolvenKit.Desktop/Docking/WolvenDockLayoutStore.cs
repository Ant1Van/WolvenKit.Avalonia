using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using WolvenKit.App.Services;

namespace WolvenKit.Desktop.Docking;

public sealed class WolvenPaneLayoutEntry
{
    /// <summary>Dock, AutoHidden, Float, or Hidden.</summary>
    public string State { get; set; } = "Dock";

    /// <summary>Home/current dock slot ID (LeftTopToolDock, RightTopToolDock, etc.).</summary>
    public string SlotId { get; set; } = string.Empty;

    /// <summary>Pinned edge when State == AutoHidden (Left, Right, Top, Bottom).</summary>
    public string PinnedEdge { get; set; } = "Right";

    /// <summary>Tab order within its dock or pinned edge.</summary>
    public int Order { get; set; }

    /// <summary>Whether this tool was the active tab in its dock.</summary>
    public bool IsActiveTab { get; set; }

    /// <summary>Floating window bounds when State == Float.</summary>
    public double FloatX { get; set; } = 240;
    public double FloatY { get; set; } = 160;
    public double FloatWidth { get; set; } = 640;
    public double FloatHeight { get; set; } = 480;
}

public sealed class WolvenDockLayoutSnapshot
{
    public int Version { get; set; } = 2;
    public double LeftProportion { get; set; } = 0.22;
    public double CenterProportion { get; set; } = 0.56;
    public double RightProportion { get; set; } = 0.22;
    public double LeftTopProportion { get; set; } = 0.67;
    public double LeftBottomProportion { get; set; } = 0.33;
    public double CenterTopProportion { get; set; } = 0.30;
    public double CenterMidProportion { get; set; } = 0.48;
    public double CenterBottomProportion { get; set; } = 0.22;
    public double RightTopProportion { get; set; } = 0.50;
    public double RightBottomProportion { get; set; } = 0.50;

    /// <summary>Legacy v1 visibility dictionary (kept for backwards compatibility).</summary>
    public Dictionary<string, bool> ToolVisibility { get; set; } = new(StringComparer.Ordinal);

    /// <summary>v2 full per-pane state, slot, pinned edge, tab order, and floating bounds.</summary>
    public Dictionary<string, WolvenPaneLayoutEntry> Panes { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Persists Avalonia dock proportions, pane states (Dock/AutoHidden/Float/Hidden),
/// slot assignments, and floating bounds to <c>DockStates.avalonia.json</c>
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
