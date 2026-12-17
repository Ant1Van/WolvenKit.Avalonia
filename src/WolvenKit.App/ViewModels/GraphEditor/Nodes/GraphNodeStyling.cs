using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using WolvenKit.Interfaces.Extensions;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.GraphEditor.Nodes;

/// <summary>
/// Unified styling helper for all graph node types (scene and quest nodes)
/// Provides colors, icons, and other visual elements
/// </summary>
public static class GraphNodeStyling
{
    private static ConcurrentDictionary<string, IBrush> BrushCache = [];
    private static ConcurrentDictionary<string, string> TitleCache = [];

    public static IBrush GetBackgroundForSceneNodeType(scnSceneGraphNode node)
    {
        var resourceKey = node switch
        {
            scnStartNode => "SceneStartNodeHeader",
            scnEndNode => "SceneEndNodeHeader", 
            scnChoiceNode => "SceneChoiceNodeHeader",
            scnQuestNode => "SceneQuestNodeHeader", // Uses same color scheme as quest nodes
            scnSectionNode => "SceneSectionNodeHeader",
            scnRandomizerNode => "SceneRandomizerNodeHeader",
            scnHubNode => "SceneHubNodeHeader",
            scnAndNode => "SceneAndNodeHeader",
            scnXorNode => "SceneXorNodeHeader",
            _ => "SceneDefaultNodeHeader"
        };

        return GetResourceWithFallback(resourceKey, "SceneDefaultNodeHeader", "#33444444");
    }

    public static IBrush GetContentBackgroundForSceneNodeType(scnSceneGraphNode node)
    {
        var resourceKey = node switch
        {
            scnStartNode => "SceneStartNodeContent",
            scnEndNode => "SceneEndNodeContent",
            scnChoiceNode => "SceneChoiceNodeContent", 
            scnQuestNode => "SceneQuestNodeContent", // Uses same color scheme as quest nodes
            scnSectionNode => "SceneSectionNodeContent",
            scnRandomizerNode => "SceneRandomizerNodeContent",
            scnHubNode => "SceneHubNodeContent",
            scnAndNode => "SceneAndNodeContent",
            scnXorNode => "SceneXorNodeContent",
            _ => "SceneDefaultNodeContent"
        };

        return GetResourceWithFallback(resourceKey, "SceneDefaultNodeContent", "#11444444");
    }

    public static IBrush GetBackgroundForQuestNodeType(questNodeDefinition node)
    {
        var nodeTypeName = node.GetType().Name;
        var resourceKey = $"{nodeTypeName.Replace("Definition", "Header").FirstCharToUpper()}";
        
        return GetResourceWithFallback(resourceKey, "QuestDefaultNodeHeader", "#33666666");
    }

    public static IBrush GetContentBackgroundForQuestNodeType(questNodeDefinition node)
    {
        var nodeTypeName = node.GetType().Name;
        var resourceKey = $"{nodeTypeName.Replace("Definition", "Content").FirstCharToUpper()}";
        
        return GetResourceWithFallback(resourceKey, "QuestDefaultNodeContent", "#11666666");
    }

    /// <summary>
    /// Get the emoji icon for a node based on its title/name
    /// </summary>
    public static string GetIconForNodeTitle(string nodeTitle)
    {
        return nodeTitle switch
        {
            // Scene Nodes
            "Start" => "▶️",
            "End" => "⏹️",
            "Section" => "🎬",
            "RewindableSection" => "⏪",
            "Choice" => "🔀",
            "And" => "🔗",
            "Xor" => "🚪",
            "Hub" => "🌐",
            "Randomizer" => "🎲",
            "Scene CutControl" => "✂️",
            "Quest CutControl" => "↪️",
            "InterruptManager" => "⚠️",
            "DeletionMarker" => "👻",
            "FlowControl" => "🚦",
            
            // Quest Nodes
            "Scene" => "🎭",
            "Phase" => "📁",
            "Condition" => "❓",
            "FactsDBManager" => "💾",
            "EntityManager" => "👥",
            "EventManager" => "🛎️",
            "EnvironmentManager" => "🌦️",
            "CrowdManager" => "👫",
            "AchievementManager" => "🏆",
            "DynamicSpawnSystem" => "🪄",
            "Journal" => "📜",
            "MappinManager" => "📍",
            "Minigame" => "🎮",
            "PauseCondition" => "⏸️",
            "RewardManager" => "💰",
            "SceneManager" => "🎬",
            "TriggerManager" => "🔘",
            "Vehicle" => "🚗",
            "Vehicle (Immovable)" => "🗿",
            "UseWorkspot" => "🧍",
            "ItemManager" => "🎒",
            "CharacterManager" => "👤",
            "TimeManager" => "⏰",
            "Audio" => "🔊",
            "Checkpoint" => "🚩",
            "Input" => "⬇️",
            "Output" => "⬆️",
            "InteractiveObjectManager" => "🎯",
            "FXManager" => "✨",
            "InstancedCrowdControl" => "👥",
            "PuppetAIManager" => "🤖",
            "RenderFxManager" => "🎨",
            "Switch" => "🔀",
            "VisionModesManager" => "👁️",
            "VoicesetManager" => "🗣️",
            "MapPinManager" => "📍",
            "ClearForcedBehaviours" => "🧽",
            "ForcedBehaviour" => "🎭",
            "PhoneManager" => "📱",
            "SpawnManager" => "🐣",
            "TransformAnimator" => "🔄",
            "UIManager" => "💻",
            "UIManager (Debug Warning)" => "🐛",
            "WorldDataManager" => "🌍",
            "EquipItem" => "👕",
            "SendAICommand" => "🤖",
            "TeleportPuppet" => "🚀",
            "VehicleNodeCommand" => "🚗",
            "Combat" => "⚔️",
            "MiscAICommand" => "🧩",
            "MovePuppet" => "🚶",
            "LogicalAnd" => "🔗",
            "LogicalHub" => "🌐",
            "LogicalXor" => "🚪",
            "GameManager" => "🎮",

            // Behavior tree nodes
            "Selector" => "🔀",
            "Sequence" => "➡️",
            "Parallel" => "⋕",
            "Repeat" => "🔁",
            "InstantTask" => "⚡",
            "MonitorTask" => "👁️",
            "InstantCondition" => "❓",
            "MonitorCondition" => "🔎",
            "IfElse" => "❔",
            "Subtree" => "🌲",
            "Included Tree" => "🔗",
            "FSM" => "🔄",
            "FSM State" => "◇",
            "Idle" => "⏸️",
            "Succeeder" => "✔️",
            "Failer" => "❌",
            
            // Default fallback
            _ => "⚪"
        };
    }

    /// <summary>
    /// Exact upstream WolvenKit Quest (40 pairs) & Scene (10 pairs) node color table from App.Colors.axaml.
    /// Allows background worker threads to resolve immutable brushes with zero UI-thread blocking or deadlock.
    /// </summary>
    private static readonly Dictionary<string, string> s_upstreamColors = new(StringComparer.Ordinal)
    {
        // Quest headers
        ["QuestStartNodeHeader"] = "#33228B22",
        ["QuestEndNodeHeader"] = "#33B22222",
        ["QuestInputNodeHeader"] = "#332288B2",
        ["QuestOutputNodeHeader"] = "#33B28822",
        ["QuestConditionNodeHeader"] = "#33B2B222",
        ["QuestPhaseNodeHeader"] = "#33B222B2",
        ["QuestSceneNodeHeader"] = "#3322B2B2",
        ["QuestRandomizerNodeHeader"] = "#33B2AA22",
        ["QuestFlowControlNodeHeader"] = "#3355AA22",
        ["QuestSwitchNodeHeader"] = "#33AA2255",
        ["QuestLogicalAndNodeHeader"] = "#332255AA",
        ["QuestLogicalXorNodeHeader"] = "#33AA5522",
        ["QuestLogicalHubNodeHeader"] = "#3355AA55",
        ["QuestFactsDBManagerNodeHeader"] = "#33D2443A",
        ["QuestItemManagerNodeHeader"] = "#3377AA22",
        ["QuestCharacterManagerNodeHeader"] = "#33AA7722",
        ["QuestUIManagerNodeHeader"] = "#332277AA",
        ["QuestAudioNodeHeader"] = "#33AA2277",
        ["QuestJournalNodeHeader"] = "#3377AA77",
        ["QuestPauseConditionNodeHeader"] = "#55FF6600",
        ["QuestSceneManagerNodeHeader"] = "#3322B2B2",
        ["QuestRenderFxManagerNodeHeader"] = "#33B2AA22",
        ["QuestSpawnManagerNodeHeader"] = "#33AA22B2",
        ["QuestTriggerManagerNodeHeader"] = "#33B222AA",
        ["QuestEntityManagerNodeHeader"] = "#3322AAB2",
        ["QuestEnvironmentManagerNodeHeader"] = "#33AAB222",
        ["QuestEventManagerNodeHeader"] = "#33B2B2AA",
        ["QuestMappinManagerNodeHeader"] = "#33AA77B2",
        ["QuestRewardManagerNodeHeader"] = "#33B277AA",
        ["QuestTimeManagerNodeHeader"] = "#3377B2AA",
        ["QuestVisionModesManagerNodeHeader"] = "#33AA77AA",
        ["QuestVoicesetManagerNodeHeader"] = "#3377AAAA",
        ["QuestFXManagerNodeHeader"] = "#33B2AA22",
        ["QuestPuppetAIManagerNodeHeader"] = "#33AA2255",
        ["QuestCrowdManagerNodeHeader"] = "#335522AA",
        ["QuestInteractiveObjectManagerNodeHeader"] = "#3355AAB2",
        ["QuestPhoneManagerNodeHeader"] = "#33B25522",
        ["QuestUseWorkspotNodeHeader"] = "#334CAF50",
        ["QuestWorldDataManagerNodeHeader"] = "#33A0522D",
        ["QuestDefaultNodeHeader"] = "#33666666",

        // Quest content backgrounds
        ["QuestStartNodeContent"] = "#11228B22",
        ["QuestEndNodeContent"] = "#11B22222",
        ["QuestInputNodeContent"] = "#112288B2",
        ["QuestOutputNodeContent"] = "#11B28822",
        ["QuestConditionNodeContent"] = "#11B2B222",
        ["QuestPhaseNodeContent"] = "#11B222B2",
        ["QuestSceneNodeContent"] = "#1122B2B2",
        ["QuestRandomizerNodeContent"] = "#11B2AA22",
        ["QuestFlowControlNodeContent"] = "#1155AA22",
        ["QuestSwitchNodeContent"] = "#11AA2255",
        ["QuestLogicalAndNodeContent"] = "#112255AA",
        ["QuestLogicalXorNodeContent"] = "#11AA5522",
        ["QuestLogicalHubNodeContent"] = "#1155AA55",
        ["QuestFactsDBManagerNodeContent"] = "#11D2443A",
        ["QuestItemManagerNodeContent"] = "#1177AA22",
        ["QuestCharacterManagerNodeContent"] = "#11AA7722",
        ["QuestUIManagerNodeContent"] = "#112277AA",
        ["QuestAudioNodeContent"] = "#11AA2277",
        ["QuestJournalNodeContent"] = "#1177AA77",
        ["QuestPauseConditionNodeContent"] = "#22FF6600",
        ["QuestSceneManagerNodeContent"] = "#1122B2B2",
        ["QuestRenderFxManagerNodeContent"] = "#11B2AA22",
        ["QuestSpawnManagerNodeContent"] = "#11AA22B2",
        ["QuestTriggerManagerNodeContent"] = "#11B222AA",
        ["QuestEntityManagerNodeContent"] = "#1122AAB2",
        ["QuestEnvironmentManagerNodeContent"] = "#11AAB222",
        ["QuestEventManagerNodeContent"] = "#11B2B2AA",
        ["QuestMappinManagerNodeContent"] = "#11AA77B2",
        ["QuestRewardManagerNodeContent"] = "#11B277AA",
        ["QuestTimeManagerNodeContent"] = "#1177B2AA",
        ["QuestVisionModesManagerNodeContent"] = "#11AA77AA",
        ["QuestVoicesetManagerNodeContent"] = "#1177AAAA",
        ["QuestFXManagerNodeContent"] = "#11B2AA22",
        ["QuestPuppetAIManagerNodeContent"] = "#11AA2255",
        ["QuestCrowdManagerNodeContent"] = "#115522AA",
        ["QuestInteractiveObjectManagerNodeContent"] = "#1155AAB2",
        ["QuestPhoneManagerNodeContent"] = "#11B25522",
        ["QuestUseWorkspotNodeContent"] = "#114CAF50",
        ["QuestWorldDataManagerNodeContent"] = "#11A0522D",
        ["QuestDefaultNodeContent"] = "#11666666",

        // Scene headers & content backgrounds
        ["SceneStartNodeHeader"] = "#33228B22",
        ["SceneEndNodeHeader"] = "#33B22222",
        ["SceneChoiceNodeHeader"] = "#332288B2",
        ["SceneQuestNodeHeader"] = "#33B2B222",
        ["SceneSectionNodeHeader"] = "#33B222B2",
        ["SceneRandomizerNodeHeader"] = "#3322B2B2",
        ["SceneHubNodeHeader"] = "#33B2AA22",
        ["SceneAndNodeHeader"] = "#3355AA22",
        ["SceneXorNodeHeader"] = "#33AA2255",
        ["SceneDefaultNodeHeader"] = "#33444444",

        ["SceneStartNodeContent"] = "#11228B22",
        ["SceneEndNodeContent"] = "#11B22222",
        ["SceneChoiceNodeContent"] = "#112288B2",
        ["SceneQuestNodeContent"] = "#11B2B222",
        ["SceneSectionNodeContent"] = "#11B222B2",
        ["SceneRandomizerNodeContent"] = "#1122B2B2",
        ["SceneHubNodeContent"] = "#11B2AA22",
        ["SceneAndNodeContent"] = "#1155AA22",
        ["SceneXorNodeContent"] = "#11AA2255",
        ["SceneDefaultNodeContent"] = "#11444444",
    };

    /// <summary>
    /// Helper method to get XAML resource with cascading fallbacks.
    /// Always caches and returns a free-threaded <see cref="ImmutableSolidColorBrush"/> without ever
    /// blocking on the UI dispatcher thread (preventing deadlocks when graphs load in background tasks).
    /// </summary>
    private static IBrush GetResourceWithFallback(string resourceKey, string defaultResourceKey, string hardcodedFallback)
    {
        if (BrushCache.TryGetValue(resourceKey, out var cachedBrush))
        {
            return cachedBrush;
        }

        Color? resolvedColor = ResolveColorNonBlocking(resourceKey, defaultResourceKey);
        var brushToCache = new ImmutableSolidColorBrush(resolvedColor ?? Color.Parse(hardcodedFallback));

        _ = BrushCache.TryAdd(resourceKey, brushToCache);
        return brushToCache;
    }

    private static Color? ResolveColorNonBlocking(string resourceKey, string defaultResourceKey)
    {
        // Only query Application.Current resources if already on the UI thread (never Dispatcher.Invoke!).
        if (Application.Current is { } app && Dispatcher.UIThread.CheckAccess())
        {
            try
            {
                if (app.TryFindResource(resourceKey + "Color", out var c1) && c1 is Color color1)
                    return color1;
                if (app.TryFindResource(resourceKey, out var b1) && b1 is ISolidColorBrush sb1)
                    return sb1.Color;
                if (app.TryFindResource(defaultResourceKey + "Color", out var c2) && c2 is Color color2)
                    return color2;
                if (app.TryFindResource(defaultResourceKey, out var b2) && b2 is ISolidColorBrush sb2)
                    return sb2.Color;
            }
            catch
            {
                // Fall through to thread-safe built-in palette
            }
        }

        if (s_upstreamColors.TryGetValue(resourceKey, out var hex))
            return Color.Parse(hex);
        if (s_upstreamColors.TryGetValue(defaultResourceKey, out var defHex))
            return Color.Parse(defHex);
        return null;
    }

    /// <summary>
    /// Get the formatted title for a node type (same logic as used by node wrappers)
    /// </summary>
    public static string GetTitleForNodeType(Type nodeType)
    {
        var typeName = nodeType.Name;

        if (TitleCache.TryGetValue(typeName, out var cachedTitle))
        {
            return cachedTitle;
        }

        string titleToCache;

        // Quest node types - handle specific wrapper title overrides first
        if (typeof(questNodeDefinition).IsAssignableFrom(nodeType))
        {
            // Special cases where wrappers override the default title
            titleToCache = typeName switch
            {
                "questCutControlNodeDefinition" => "Quest CutControl",
                _ => GetGenericQuestNodeTitle(typeName)
            };
        }
        else if (typeof(scnSceneGraphNode).IsAssignableFrom(nodeType))
        {
            // Scene node types - handle special cases to match wrapper titles
            // Special cases that have custom titles in their wrappers
            titleToCache = typeName switch
            {
                "scnCutControlNode" => "Scene CutControl",
                "questCutControlNodeDefinition" => "Quest CutControl",
                "DynamicSceneGraphNode" => "DynamicSceneGraph",
                _ => typeName[3..^4] // Default: Remove "scn" prefix and "Node" suffix
            };
        }
        else if (typeof(AIbehaviorTreeNodeDefinition).IsAssignableFrom(nodeType))
        {
            titleToCache = GetGenericBehaviorNodeTitle(typeName);
        }

        else
        {
            titleToCache = typeName;
        }

        _ = TitleCache.TryAdd(typeName, titleToCache);

        return titleToCache;
    }

    /// <summary>
    /// Get the generic quest node title using the same logic as BaseQuestViewModel
    /// </summary>
    private static string GetGenericQuestNodeTitle(string typeName)
    {
        // Use the same logic as NodeProperties.GetNameFromClass and BaseQuestViewModel
        if (typeName.StartsWith("quest"))
        {
            typeName = typeName[5..]; // Remove "quest" prefix
        }
        
        if (typeName.EndsWith("NodeDefinition"))
        {
            typeName = typeName[..^14]; // Remove "NodeDefinition" suffix
        }
        else if (typeName.EndsWith("Node"))
        {
            typeName = typeName[..^4]; // Remove "Node" suffix  
        }
        
        return typeName;
    }

    private static string GetGenericBehaviorNodeTitle(string typeName)
    {
        if (typeName.StartsWith("AIbehavior", StringComparison.Ordinal))
        {
            typeName = typeName["AIbehavior".Length..];
        }

        if (typeName.EndsWith("TreeNodeDefinition", StringComparison.Ordinal))
        {
            typeName = typeName[..^"TreeNodeDefinition".Length];
        }
        else if (typeName.EndsWith("NodeDefinition", StringComparison.Ordinal))
        {
            typeName = typeName[..^"NodeDefinition".Length];
        }
        else if (typeName.EndsWith("Definition", StringComparison.Ordinal))
        {
            typeName = typeName[..^"Definition".Length];
        }

        return typeName switch
        {
            "IncludedTree" => "Included Tree",
            _ => typeName
        };
    }
}
