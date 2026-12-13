using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.App.ViewModels.Tools;

public partial class AssetBrowserViewModel
{
    public static IEnumerable<IGameFile> SearchFiles(IEnumerable<IGameFile> files, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return files;

        var searchAsSequentialRefinements =
            s_refinementSeparator
                .Split(query)
                .Select(s_intoTypedRefinements)
                .Select(s_refinementsIntoMatchFunctions)
                .ToArray();

        return files.Where(file => searchAsSequentialRefinements.All(refinement => refinement.Match(file)));
    }

    // Asset search impl

    // Safer regexps
    private const RegexOptions s_regexpOpts = RegexOptions.Compiled | RegexOptions.IgnoreCase;
    private static readonly TimeSpan s_regexpSafetyTimeout = TimeSpan.FromSeconds(60);

    private enum TermType
    {
        Unknown,
        Include,
        Exclude,
    }

    private readonly record struct Term(TermType Type, string Pattern, string? NegationPattern);

    // Refinement types
    private interface ISearchRefinement
    {
    }

    private readonly record struct PatternRefinement(Term[] Terms) : ISearchRefinement;

    private readonly record struct HashRefinement(ulong Hash) : ISearchRefinement;

    private readonly record struct RegexRefinement(Regex Regex) : ISearchRefinement;

    private readonly record struct ArchivePathRefinement(string? ArchivePath) : ISearchRefinement;

    private readonly record struct VerbatimRefinement(string Verbatim) : ISearchRefinement;

    private readonly record struct UsingRefinement(string FilePath) : ISearchRefinement;

    private readonly record struct UsedByRefinement(string FilePath) : ISearchRefinement;

    // Refinement type matchers
    private static readonly Regex s_refinementSeparator = new(@"\s*>\s*", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly Regex s_isHashRefinement = new("^h(?:ash)?:(?<numbers>\\d+)$", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly Regex s_isRegexRefinement = new("^r(?:egexp?)?:(?<pattern>.*)$", s_regexpOpts, s_regexpSafetyTimeout);

    private static readonly Regex s_isArchivePathRefinement = new("^a(?:rchive)?:(?<archivepath>.*)$", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly Regex s_isUsingRefinement = new("^u(?:sing)?:(?<filepath>.*)$", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly Regex s_isUsedByRefinement = new("^u(?:sed_by)?:(?<filepath>.*)$", s_regexpOpts, s_regexpSafetyTimeout);

    private static readonly Regex s_isVerbatimRefinement = new("^(?:@:?|path:)(?<verbatim>.*)$", s_regexpOpts, s_regexpSafetyTimeout);

    private readonly record struct CyberSearch(Func<IGameFile, bool> Match, ISearchRefinement SourceRefinement);

    // Term to refinement pattern conversion regexps

    private static readonly Regex s_whitespace = new("\\s+", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly Regex s_pathSeparator = new("(^|\\G|\\w)(?:\\\\|/)(\\w+|$)", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly string s_pathNormalized = "$1\\\\$2";
    private static readonly Regex s_extensionDot = new("(^|\\G|\\||\\w)\\.(?<term>\\w+?)", s_regexpOpts, s_regexpSafetyTimeout);
    private static readonly string s_extensionDotEscaped = "$1\\.${term}";
    private static readonly Regex s_or = new("\\|", s_regexpOpts, s_regexpSafetyTimeout);

    private static readonly Regex s_negation = new("^(?'Open'\\(\\?:)*\\!(?<term>.+?)(?'Close-Open'\\))*$", s_regexpOpts,
        s_regexpSafetyTimeout);

    private static readonly Regex s_squashExtraWilds = new("((\\(\\?:)?\\.\\*\\??\\)?){2,}", s_regexpOpts, s_regexpSafetyTimeout);

    private static readonly Func<Term, Term> s_normalizePathSeparators =
        term =>
            term with
            {
                Pattern = s_pathSeparator.Replace(term.Pattern, s_pathNormalized)
            };

    private static readonly Func<Term, Term> s_preserveExtensionDotMatch =
        term =>
            term with
            {
                Pattern = s_extensionDot.Replace(term.Pattern, s_extensionDotEscaped)
            };

    private static readonly Func<Term, Term> s_limitOrToOneTermOnly =
        term =>
            s_or.IsMatch(term.Pattern)
                ? term with
                {
                    Pattern = $"(?:{term.Pattern})"
                }
                : term;

    // Negative regexps are extremely fraught even when not synthesized,
    // so instead we simply fail on a negative match (with the corresponding
    // positive match so that we know the refinement is otherwise satisfied).
    private static readonly Func<Term, Term> s_allowExcludingTerm = term =>
        !s_negation.IsMatch(term.Pattern)
            ? term with { Type = TermType.Include }
            : term with
            {
                Type = TermType.Exclude,
                Pattern = s_negation.Replace(term.Pattern, "(?:${term})"),
                NegationPattern = s_negation.Replace(term.Pattern, "")
            };


    // Pipeline

    private static readonly Func<string, ISearchRefinement> s_intoTypedRefinements = refinementString =>
    {
        var hashMatch = s_isHashRefinement.Match(refinementString).Groups["numbers"].Value;

        if (!string.IsNullOrEmpty(hashMatch))
        {
            return new HashRefinement { Hash = ulong.Parse(hashMatch) };
        }

        var regexMatch = s_isRegexRefinement.Match(refinementString).Groups["pattern"].Value;

        if (!string.IsNullOrEmpty(regexMatch))
        {
            return new RegexRefinement { Regex = new Regex(regexMatch, s_regexpOpts, s_regexpSafetyTimeout) };
        }

        var archivePathMatch = s_isArchivePathRefinement.Match(refinementString).Groups["archivepath"].Value;

        if (!string.IsNullOrEmpty(archivePathMatch))
        {
            return new ArchivePathRefinement { ArchivePath = archivePathMatch };
        }

        var usingPathMatch = s_isUsingRefinement.Match(refinementString).Groups["filepath"].Value;

        if (!string.IsNullOrEmpty(usingPathMatch))
        {
            return new UsingRefinement() { FilePath = usingPathMatch };
        }

        var usedByPathMatch = s_isUsedByRefinement.Match(refinementString).Groups["filepath"].Value;

        if (!string.IsNullOrEmpty(usedByPathMatch))
        {
            return new UsedByRefinement() { FilePath = usedByPathMatch };
        }

        var verbatimMatch = s_isVerbatimRefinement.Match(refinementString).Groups["verbatim"].Value;

        return !string.IsNullOrEmpty(verbatimMatch)
            ? new VerbatimRefinement
            {
                Verbatim = verbatimMatch.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
            }
            : new PatternRefinement
            {
                Terms = s_whitespace
                .Split(refinementString)
                .Select(term => new Term
                {
                    Type = TermType.Unknown,
                    Pattern = term
                })
                .Select(s_normalizePathSeparators)
                .Select(s_preserveExtensionDotMatch)
                .Select(s_limitOrToOneTermOnly)
                .Select(s_allowExcludingTerm)
                .ToArray()
            };
    };


    private static readonly Func<ISearchRefinement, CyberSearch> s_refinementsIntoMatchFunctions =
        searchRefinement =>
        {
            switch (searchRefinement)
            {
                case HashRefinement hashRefinement:
                    return new CyberSearch
                    {
                        Match = candidate => candidate.Key == hashRefinement.Hash,
                        SourceRefinement = hashRefinement,
                    };

                case RegexRefinement regexRefinement:
                    return new CyberSearch
                    {
                        Match = candidate => regexRefinement.Regex.IsMatch(candidate.Name.Replace('/', '\\'))
                    };

                case ArchivePathRefinement archivePathRefinement:
                    return new CyberSearch
                    {
                        Match = candidate =>
                            candidate.GetArchive().ArchiveRelativePath is string s && !string.IsNullOrEmpty(s) &&
                            s.Contains(archivePathRefinement.ArchivePath ?? "", StringComparison.CurrentCultureIgnoreCase)
                    };

                case VerbatimRefinement verbatimRefinement:
                    return new CyberSearch
                    {
                        Match = candidate => candidate.Name.Replace('/', '\\').Contains(verbatimRefinement.Verbatim)
                    };

                case PatternRefinement patternRefinement:
                    var searchContainsExclusion =
                        patternRefinement.Terms.Any(term => term.Type == TermType.Exclude);

                    var patternWithMaybeExtraWilds =
                        $"^.*?{string.Join(".*?", patternRefinement.Terms.Select(term => term.Pattern))}.*$";

                    var pattern =
                        s_squashExtraWilds.Replace(patternWithMaybeExtraWilds, ".*?");

                    var exclusionPatternWithMaybeExtraWilds =
                        $"^.*?{string.Join(".*?", patternRefinement.Terms.Select(term => term.NegationPattern ?? term.Pattern))}.*$";

                    var patternWithoutExcludedTerms =
                        s_squashExtraWilds.Replace(exclusionPatternWithMaybeExtraWilds, ".*?");

                    return new CyberSearch
                    {
                        Match =
                            searchContainsExclusion
                                ? candidate =>
                                    !Regex.IsMatch(candidate.Name.Replace('/', '\\'), pattern, s_regexpOpts, s_regexpSafetyTimeout) &&
                                    Regex.IsMatch(candidate.Name.Replace('/', '\\'), patternWithoutExcludedTerms, s_regexpOpts, s_regexpSafetyTimeout)
                                : candidate =>
                                    Regex.IsMatch(candidate.Name.Replace('/', '\\'), pattern, s_regexpOpts, s_regexpSafetyTimeout),

                        SourceRefinement = patternRefinement
                    };

                default:
                    throw new ArgumentException($"Unknown refinement, shouldn't ever happen. Refinement: {searchRefinement}");
            }
        };
}
