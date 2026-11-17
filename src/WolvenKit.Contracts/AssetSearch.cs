using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WolvenKit.Contracts;

internal sealed class AssetSearch
{
    private static readonly TimeSpan RegexLimit = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan QueryLimit = TimeSpan.FromSeconds(5);
    private readonly long started = Stopwatch.GetTimestamp();
    private readonly Func<ResourceEntry, bool>[] predicates;

    internal AssetSearch(string text, string archive)
    {
        predicates = string.IsNullOrWhiteSpace(text) ? [] :
            text.Split('>').Select(part => Parse(part.Trim(), archive)).ToArray();
    }

    internal bool Matches(ResourceEntry entry)
    {
        try
        {
            foreach (var predicate in predicates)
            {
                CheckDeadline();
                if (!predicate(entry)) return false;
            }
            return true;
        }
        catch (RegexMatchTimeoutException)
        {
            throw new TimeoutException("A regex match exceeded 100 ms.");
        }
    }

    internal void CheckDeadline()
    {
        if (Stopwatch.GetElapsedTime(started) >= QueryLimit)
            throw new TimeoutException("The catalog search exceeded its time limit.");
    }

    private static Func<ResourceEntry, bool> Parse(string expression, string archive)
    {
        if (expression.Length == 0) throw new InvalidDataException("An empty search refinement is invalid.");
        var colon = expression.IndexOf(':');
        var prefix = colon < 0 ? "" : expression[..colon].ToLowerInvariant();
        var operand = colon < 0 ? "" : expression[(colon + 1)..].Trim();
        if (expression.StartsWith('@'))
        {
            prefix = "path";
            operand = expression[1..].TrimStart(':').Trim();
        }
        if (prefix.Length > 0 && operand.Length == 0) throw new InvalidDataException("A search operand is required.");
        switch (prefix)
        {
            case "h": case "hash":
                if (!ulong.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out var hash))
                    throw new InvalidDataException("The resource hash is invalid.");
                return entry => entry.Hash == hash;
            case "a": case "archive":
                var archivePath = Normalize(operand);
                return _ => Normalize(archive).Contains(archivePath, StringComparison.OrdinalIgnoreCase);
            case "path":
                var depotPath = Normalize(operand);
                return entry => entry.Name.Contains(depotPath, StringComparison.Ordinal);
            case "r": case "regex": case "regexp":
                try
                {
                    var regex = new Regex(operand, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimit);
                    return entry => regex.IsMatch(entry.Name);
                }
                catch (ArgumentException error)
                {
                    throw new InvalidDataException("The search regex is invalid.", error);
                }
            case "using": case "used_by":
                throw new InvalidDataException("Dependency search is not available in this package.");
            case "":
                return ParseTerms(expression);
            default:
                throw new InvalidDataException($"Unknown search prefix: {prefix}.");
        }
    }

    private static Func<ResourceEntry, bool> ParseTerms(string expression)
    {
        var terms = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var included = new List<string[]>();
        var excluded = new List<string[]>();
        foreach (var term in terms)
        {
            var exclude = term.StartsWith('!');
            var alternatives = (exclude ? term[1..] : term).Split('|').Select(Normalize).ToArray();
            if (alternatives.Any(string.IsNullOrEmpty))
                throw new InvalidDataException("An empty search term is invalid.");
            (exclude ? excluded : included).Add(alternatives);
        }
        return entry => MatchTerms(entry.Name, included, excluded) ||
            (terms.Length == 1 && excluded.Count == 0 && ulong.TryParse(expression, out _) &&
             entry.Hash.ToString(CultureInfo.InvariantCulture).Contains(expression, StringComparison.Ordinal));
    }

    private static bool MatchTerms(string name, List<string[]> included, List<string[]> excluded)
    {
        foreach (var alternatives in excluded)
            if (alternatives.Any(value => name.Contains(value, StringComparison.OrdinalIgnoreCase))) return false;
        var offset = 0;
        foreach (var alternatives in included)
        {
            var firstEnd = int.MaxValue;
            foreach (var value in alternatives)
            {
                var index = name.IndexOf(value, offset, StringComparison.OrdinalIgnoreCase);
                if (index >= 0) firstEnd = Math.Min(firstEnd, index + value.Length);
            }
            if (firstEnd == int.MaxValue) return false;
            offset = firstEnd;
        }
        return true;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
}
