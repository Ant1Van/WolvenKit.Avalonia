using System.Collections;
using WolvenKit.Contracts;
using WolvenKit.RED4.Types;
namespace WolvenKit.Adapters;

public sealed class PropertyProjection
{
    private int remaining = 4096;
    private readonly HashSet<object> visited = new(ReferenceEqualityComparer.Instance);
    public PropertyNode Project(string name, object? value, int depth = 0) => Node(name, value, depth, "root", "root", "0", null);

    private PropertyNode Node(string name, object? value, int depth, string path, string readerPath, string id, ExtendedPropertyInfo? info)
    {
        PropertyNode Limit(string message) => new(name, "limit", message, [], path, PropertyKind.Limit, NodeId: id);
        if (--remaining < 0) return Limit("Display limit reached");
        if (value is null) return new(name, "null", "null", [], path, PropertyKind.Null, NodeId: id);
        var type = Friendly(value.GetType()); var text = Format(value);
        var kind = value switch
        {
            IRedBaseHandle => PropertyKind.Handle,
            IRedRef => PropertyKind.Reference,
            IRedEnum => PropertyKind.Enum,
            IList => PropertyKind.Array,
            RedBaseClass => PropertyKind.Object,
            _ => PropertyKind.Scalar
        };
        var reference = value as IRedRef;
        string redType;
        try { redType = info?.RedType ?? (value is IRedType ? RedReflection.GetRedTypeFromCSType(value.GetType()) : type); }
        catch (Exception) { redType = type; }
        var declaringType = info is null ? value.GetType().Name : info.ContainingTypeInfo.Type.GetProperty(info.Name)?.DeclaringType?.Name ?? info.ContainingTypeInfo.Type.Name;
        var metadata = new PropertyMetadata(redType, declaringType, info?.Ordinal ?? -1,
            info?.IsDynamic ?? false, readerPath, reference?.DepotPath.GetRedHash(), reference?.DepotPath.GetResolvedText());
        if (depth >= 24) return new(name, type, text + " (depth limit reached)", [], path, kind, metadata, id);
        if (!value.GetType().IsValueType && value is not string && !visited.Add(value)) return new(name, type, "↪ Repeated reference", [], path, kind, metadata, id);
        var children = new List<PropertyNode>();
        if (value is IRedBaseHandle handle) children.Add(Node("Object", handle.GetValue(), depth + 1, path, readerPath, id + "/handle", null));
        else if (value is RedBaseClass cls)
        {
            foreach (var prop in cls.GetWritableProperties())
            {
                if (remaining <= 0) { children.Add(new("…", "limit", "Additional properties are hidden", [], path, PropertyKind.Limit, NodeId: id + "/limit")); break; }
                var propertyName = prop.RedName ?? prop.Name; var childPath = PropertyPath.Append(path, propertyName, false); var childId = id + "/" + children.Count;
                try { children.Add(Node(propertyName, cls.GetProperty(propertyName), depth + 1, childPath, readerPath + "." + propertyName, childId, prop)); }
                catch (Exception ex) { children.Add(new(propertyName, "error", ex.Message, [], childPath, PropertyKind.Error, NodeId: childId)); }
            }
        }
        else if (value is IList array)
        {
            for (var i = 0; i < array.Count && remaining > 0; i++) children.Add(Node($"[{i}]", array[i], depth + 1, PropertyPath.Append(path, i.ToString(), true), readerPath + ":" + i, id + "/" + i, null));
            if (children.Count < array.Count) children.Add(new("…", "limit", $"Showing {children.Count} of {array.Count}", [], path, PropertyKind.Limit, NodeId: id + "/limit"));
        }
        return new(name, type, text, children, path, kind, metadata, id);
    }
    private static string Friendly(Type type) => type.IsGenericType ? type.Name.Split('`')[0] + "<" + string.Join(", ", type.GetGenericArguments().Select(Friendly)) + ">" : type.Name;
    private static string Format(object value)
    {
        if (value is IRedRef reference) return reference.IsSet ? reference.DepotPath.ToString() ?? "" : "Unset";
        if (value is IRedBaseHandle) return "Handle reference";
        if (value is IList array) return $"Items: {array.Count}";
        if (value is RedBaseClass) return "";
        var text = value.ToString() ?? ""; return text.Length > 512 ? text[..512] + "…" : text;
    }
}
