using System.Diagnostics.CodeAnalysis;
using WolvenKit.Contracts;
namespace WolvenKit.Application;

public static class DocumentNavigation
{
    public static IReadOnlyList<PropertyNode> Search(IEnumerable<PropertyNode> roots, string query, int limit = 100)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        return Flatten(roots).Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || p.Type.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            p.Value.Contains(query, StringComparison.OrdinalIgnoreCase) || (p.Metadata?.RedType.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)).Take(limit).ToArray();
    }
    public static PropertyNode? Find(IEnumerable<PropertyNode> roots, string nodeId) => Flatten(roots).FirstOrDefault(p => p.NodeId == nodeId);
    public static bool TryGetChild(IReadOnlyList<PropertyNode> siblings, string nodeId, int index,
        [NotNullWhen(true)] out PropertyNode? node)
    {
        node = index >= 0 && index < siblings.Count ? siblings[index] : null;
        return node?.NodeId == nodeId;
    }

    public static IEnumerable<PropertyNode> Flatten(IEnumerable<PropertyNode> roots)
    {
        var stack = new Stack<PropertyNode>(roots.Reverse()); var visited = 0;
        while (stack.TryPop(out var node) && visited++ < 8192)
        {
            yield return node;
            foreach (var child in node.Children.Reverse()) stack.Push(child);
        }
    }
}
