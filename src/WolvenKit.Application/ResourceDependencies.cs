namespace WolvenKit.Application;

using WolvenKit.Contracts;

public enum DependencyDirection { Using, UsedBy }

public sealed class ResourceDependencies
{
    private readonly Dictionary<ulong, List<ulong>> reverse = [];
    public int Scanned { get; }
    public int Total { get; }
    public string? Limitation { get; }
    public bool Complete => Scanned == Total && Limitation is null;

    public ResourceDependencies(DependencyIndex index)
    {
        if (index.Version != DependencyIndex.CurrentVersion || index.Total < index.Scanned ||
            index.Scanned is < 0 or > DependencyIndex.MaxScanned || index.Rows.Count > index.Scanned)
            throw new InvalidDataException("Unsupported or invalid dependency index.");
        (Scanned, Total, Limitation) = (index.Scanned, index.Total, index.Limitation);
        var sources = new HashSet<ulong>();
        var edgeCount = 0L;
        foreach (var row in index.Rows)
        {
            edgeCount += row.Targets.Count;
            if (row.Source == 0 || !sources.Add(row.Source) || edgeCount > DependencyIndex.MaxEdges)
                throw new InvalidDataException("Invalid dependency index row.");
            var targets = new HashSet<ulong>();
            foreach (var target in row.Targets)
            {
                if (target == 0 || !targets.Add(target))
                    throw new InvalidDataException("Invalid dependency target.");
                if (!reverse.TryGetValue(target, out var matches))
                    reverse.Add(target, matches = []);
                matches.Add(row.Source);
            }
        }
    }

    public IReadOnlyList<ulong> FindUsing(ulong hash) =>
        reverse.TryGetValue(hash, out var matches) ? matches : [];

    public static (string Text, IReadOnlyList<(DependencyDirection Direction, string Operand)> Refinements) Parse(string text)
    {
        if (text.Length > 1024) throw new InvalidDataException("The query is too long.");
        var refinements = new List<(DependencyDirection, string)>();
        var other = new List<string>();
        foreach (var part in text.Split('>'))
        {
            var expression = part.Trim();
            var colon = expression.IndexOf(':');
            var direction = colon < 0 ? null : expression[..colon].ToLowerInvariant() switch
            {
                "using" => (DependencyDirection?)DependencyDirection.Using,
                "used_by" => DependencyDirection.UsedBy,
                _ => null
            };
            if (direction is not { } value)
            {
                other.Add(expression);
                continue;
            }
            var operand = expression[(colon + 1)..].Trim();
            if (operand.Length == 0) throw new InvalidDataException("A dependency operand is required.");
            refinements.Add((value, operand));
            if (refinements.Count > 4)
                throw new InvalidDataException("Use at most four dependency refinements.");
        }
        if (refinements.Count != 0 && other.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("An empty search refinement is invalid.");
        return (string.Join('>', other), refinements);
    }
}
