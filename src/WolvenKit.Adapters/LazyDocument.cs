using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using WolvenKit.Contracts;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.Adapters;

public sealed class LazyDocument(CR2WFile file, ResourceDocument summary,
    Func<ulong, string?>? guessExtension = null) : IDisposable
{
    private const int MaxPathParts = 32;
    private const int MaxNodeIdLength = 192;
    private const int ResponseBudget = 1024 * 1024;
    private const int MaxSearchHits = 256;
    private const int MaxSearchNodes = 50_000;
    private static readonly TimeSpan SearchTimeBudget = TimeSpan.FromSeconds(2);

    private sealed record Node(object? Value, string Name, string Path, string? ReaderPath, ExtendedPropertyInfo? Info = null)
    {
        private ExtendedPropertyInfo[]? properties;
        public ExtendedPropertyInfo[] Properties =>
            properties ??= ((RedBaseClass)Value!).GetWritableProperties().ToArray();

        private PropertyInfo[]? bufferProperties;
        public PropertyInfo[] BufferProperties => bufferProperties ??=
            ((IRedBufferWrapper)Value!).Data!.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.Name != nameof(IParseableBuffer.Data) &&
                    property.GetMethod is not null && property.GetIndexParameters().Length == 0 &&
                    typeof(IRedType).IsAssignableFrom(property.PropertyType))
                .ToArray();
    }
    internal ResourceDocument Summary { get; } = summary;

    public DocumentPage Page(string nodeId, int offset, int limit)
    {
        if (offset < 0 || limit is < 1 or > 200 || nodeId.Length > MaxNodeIdLength)
            throw new InvalidDataException("Invalid document page.");
        var parts = nodeId.Split('/');
        if (parts[0] != "root" || parts.Length > MaxPathParts) throw new InvalidDataException("Unknown document node.");
        Node node = new(file.RootChunk, "Root", "root", "root");
        var ancestors = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var depth = 0;
        foreach (var part in parts.Skip(1))
        {
            if (node.Value is not null && !ancestors.Add(node.Value))
                throw new InvalidDataException("A cyclic node cannot be expanded.");
            if (!int.TryParse(part, out var index) || index < 0 || index >= Count(node, depth == 0))
                throw new InvalidDataException("Unknown document node.");
            node = Child(node, index, depth == 0);
            depth++;
        }
        if (node.Value is not null && !ancestors.Add(node.Value))
            throw new InvalidDataException("A cyclic node cannot be expanded.");
        var total = Count(node, nodeId == "root");
        var children = new List<PropertyNode>();
        var serializedBytes = 4096;
        for (var i = offset; i < total && children.Count < limit; i++)
        {
            var child = Child(node, i, nodeId == "root");
            var id = $"{nodeId}/{i}";
            var projected = Describe(child, id, ancestors, parts.Length + 1);
            var nodeBytes = JsonSerializer.SerializeToUtf8Bytes(projected).Length + 1;
            if (nodeBytes + serializedBytes > ResponseBudget)
            {
                if (children.Count == 0) throw new InvalidDataException("The property exceeds the document page budget.");
                break;
            }
            serializedBytes += nodeBytes;
            children.Add(projected);
        }
        return new(children, total, offset, offset + children.Count < total ? offset + children.Count : null);
    }

    public PropertySearchResult Search(string query)
    {
        query = query.Trim();
        if (query.Length is 0 or > 512)
            return new(PropertySearchState.Error, [], "Enter a search term of 1–512 characters.");

        var stopwatch = Stopwatch.StartNew();
        var hits = new List<PropertyNode>();
        var ancestors = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var visited = 0;
        var bytes = 4096;
        var depthLimited = false;
        var reason = VisitChildren(new(file.RootChunk, "Root", "root", "root"), "root", 1);
        if (reason is null && depthLimited)
            reason = "The document depth or node ID limit was reached.";
        return new(reason is null ? PropertySearchState.Completed : PropertySearchState.Partial, hits, reason);

        string? VisitChildren(Node parent, string parentId, int parentParts)
        {
            if (stopwatch.Elapsed >= SearchTimeBudget) return "The search time limit was reached.";
            if (parent.Value is not null) ancestors.Add(parent.Value);
            try
            {
                var total = Count(parent, parentParts == 1);
                for (var index = 0; index < total; index++)
                {
                    if (stopwatch.Elapsed >= SearchTimeBudget) return "The search time limit was reached.";
                    if (visited++ >= MaxSearchNodes) return "The visited property limit was reached.";

                    var id = $"{parentId}/{index}";
                    if (id.Length > MaxNodeIdLength)
                    {
                        depthLimited = true;
                        break;
                    }
                    var child = Child(parent, index, parentParts == 1);
                    var parts = parentParts + 1;
                    var projected = Describe(child, id, ancestors, parts);
                    if (Matches(projected))
                    {
                        if (hits.Count == MaxSearchHits) return "The match limit was reached. Refine the search.";
                        bytes += JsonSerializer.SerializeToUtf8Bytes(projected).Length + 1;
                        if (bytes > ResponseBudget) return "The search response size limit was reached.";
                        hits.Add(projected);
                    }

                    if (projected.ChildCount > 0)
                    {
                        var stop = VisitChildren(child, id, parts);
                        if (stop is not null) return stop;
                    }
                    else if ((parts >= MaxPathParts || id.Length + 2 > MaxNodeIdLength) && child.Value is not null &&
                        !ancestors.Contains(child.Value) && Count(child, false) > 0)
                        depthLimited = true;
                }
                return null;
            }
            finally
            {
                if (parent.Value is not null) ancestors.Remove(parent.Value);
            }
        }

        bool Matches(PropertyNode node) =>
            node.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            node.Metadata?.RedType.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
            node.Value.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private PropertyNode Describe(Node node, string id, HashSet<object> ancestors, int parts)
    {
        var cyclic = node.Value is not null && ancestors.Contains(node.Value);
        var projected = PropertyProjection.Describe(node.Name, node.Value, node.Path, node.ReaderPath, id,
            node.Info, guessExtension);
        return projected with
        {
            ChildCount = cyclic || parts >= MaxPathParts || id.Length + 2 > MaxNodeIdLength ? 0 : Count(node, false),
            Value = cyclic ? "↪ Cycle" : projected.Value
        };
    }

    private int Count(Node node, bool root) => node.Value switch
    {
        IRedBaseHandle handle => handle.GetValue() is null ? 0 : 1,
        CVariant variant => variant.Value is null ? 0 : 1,
        IRedBufferWrapper { Data: RedPackage package } => package.Chunks.Count,
        IRedBufferWrapper { Data: CR2WList list } => list.Files.Count,
        IRedBufferWrapper { Data: IList list } => list.Count,
        IRedBufferWrapper { Data: not null } => node.BufferProperties.Length,
        RedBaseClass => node.Properties.Length + (root ? file.EmbeddedFiles.Count : 0),
        IList list => list.Count,
        _ => 0,
    };

    private Node Child(Node node, int index, bool root)
    {
        switch (node.Value)
        {
            case IRedBaseHandle handle:
                return new(handle.GetValue(), "Object", node.Path, node.ReaderPath);
            case CVariant variant:
                return new(variant.Value, "Value", PropertyPath.Append(node.Path, "Value", false), null);
            case IRedBufferWrapper { Data: RedPackage package }:
                return IndexedChild(node, index, package.Chunks[index]);
            case IRedBufferWrapper { Data: CR2WList list }:
                return IndexedChild(node, index, list.Files[index].RootChunk, hasReaderPath: false);
            case IRedBufferWrapper { Data: IList list }:
                return IndexedChild(node, index, list[index], hasReaderPath: false);
            case IRedBufferWrapper { Data: { } buffer }:
                var field = node.BufferProperties[index];
                return new(field.GetValue(buffer), field.Name, PropertyPath.Append(node.Path, field.Name, false), null);
            case IList list:
                return IndexedChild(node, index, list[index]);
            case RedBaseClass value:
                var properties = node.Properties;
                if (root && index >= properties.Length)
                {
                    var embedded = index - properties.Length;
                    return new(file.EmbeddedFiles[embedded].Content, $"Embedded [{embedded}] {file.EmbeddedFiles[embedded].FileName}",
                        $"root.embedded[{embedded}]", $"emb{embedded}");
                }
                var property = properties[index];
                var name = property.RedName ?? property.Name;
                return new(value.GetProperty(name), name, PropertyPath.Append(node.Path, name, false),
                    node.ReaderPath is { } readerPath ? $"{readerPath}.{name}" : null, property);
            default:
                throw new InvalidDataException("Unknown document node.");
        }
    }

    private static Node IndexedChild(Node parent, int index, object? value, bool hasReaderPath = true) =>
        new(value, $"[{index}]", PropertyPath.Append(parent.Path, index.ToString(), true),
            hasReaderPath && parent.ReaderPath is { } readerPath ? $"{readerPath}:{index}" : null);

    public void Dispose() => file.Dispose();
}
