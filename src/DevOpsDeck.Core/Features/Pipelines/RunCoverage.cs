namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One kind of coverage the build published: covered of total, and its percent.</summary>
/// <param name="Label">The kind in words, as sent (<c>Lines</c>, <c>Branches</c>, <c>Blocks</c>), with the flavour when the build has several.</param>
/// <param name="Covered">Covered.</param>
/// <param name="Total">Total (above 0).</param>
public sealed record CoverageNumber(string Label, long Covered, long Total)
{
    /// <summary>The kind alone (<c>Lines</c>), without the flavour; the label when not set.</summary>
    public string Kind { get; init; } = Label;

    /// <summary>The flavour and platform (<c>Release, x64</c>) when the build published several, else null.</summary>
    public string? Flavour { get; init; }

    /// <summary>A module's measure: <c>lines</c> (the default) or <c>blocks</c> when it gave no lines.</summary>
    public string Measure { get; init; } = "lines";

    /// <summary>Covered of total in tenths of a percent, rounded down, in whole numbers: <c>824</c> for 82.4 %.</summary>
    public long Tenths => Covered * 1000 / Total;

    /// <summary><c>82.4 %</c>.</summary>
    public string PercentText => RunTestRules.PercentText(Tenths);

    /// <summary><c>8,214 / 9,968</c>.</summary>
    public string CountText => $"{RunTestRules.Count(Covered)} / {RunTestRules.Count(Total)}";
}

/// <summary>A build's coverage: the totals the summary gives, and the least covered modules when the build gives them.</summary>
/// <param name="Totals">The kinds the summary gives, in its order, per flavour; empty when it gives none.</param>
/// <param name="Modules">
/// Every module with numbers, in the answer's order (a report's answer has one per source file, named by its path; the
/// Coverage tab shows them as <see cref="CoverageTreeRules.Build"/> lays them out).
/// </param>
public sealed record RunCoverage(IReadOnlyList<CoverageNumber> Totals, IReadOnlyList<CoverageNumber> Modules)
{
    /// <summary>The summary could not be read (an error other than 404): the modules may still be shown.</summary>
    public bool SummaryFailed { get; init; }

    /// <summary>The modules could not be read: the summary may still be shown.</summary>
    public bool ModulesFailed { get; init; }

    /// <summary>Nothing published (and nothing failed to read).</summary>
    public bool IsEmpty => Totals.Count == 0 && Modules.Count == 0 && !SummaryFailed && !ModulesFailed;

    /// <summary>How many flavours the totals cover.</summary>
    public int Flavours => Totals.Select(t => t.Flavour).Distinct(StringComparer.Ordinal).Count();

    /// <summary>
    /// The kind a short summary shows (a pull request's check): <c>Lines</c> when given, else the first kind; with
    /// several flavours, the lowest of that kind's flavours.
    /// </summary>
    public CoverageNumber? Headline
    {
        get
        {
            var kind = Totals.FirstOrDefault(t => t.Kind.StartsWith("Line", StringComparison.OrdinalIgnoreCase))?.Kind
                ?? (Totals.Count > 0 ? Totals[0].Kind : null);
            return kind is null ? null : Totals.Where(t => t.Kind == kind).MinBy(t => t.Tenths);
        }
    }
}
