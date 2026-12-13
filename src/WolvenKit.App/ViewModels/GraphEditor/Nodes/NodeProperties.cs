using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.GraphEditor.Nodes;

public static class NodeProperties
{
    public static string GetNameFromClass(RedBaseClass? node)
    {
        string name = "";

        if (node != null)
        {
            name = node.GetType().Name;

            name = name.Replace("quest", "");
            name = name.Replace("_ConditionType", "");
            name = name.Replace("NodeDefinition", "");
            name = name.Replace("_NodeType", "");
            name = name.Replace("_NodeSubType", "");

            //name = AddSpacesToSentence(name);
        }

        return name;
    }
}
