namespace DevOpsDeck.App.Shared.Design;

/// <summary>The natural widths of a title-first row (pull request, work item)'s parts, as measured with no limit.</summary>
/// <param name="Fixed">The parts that always show at full width (status dot, id, age), without spacing.</param>
/// <param name="FixedCount">How many fixed parts there are (for the spacing).</param>
/// <param name="Title">The title.</param>
/// <param name="Metadata">The repository and author text; 0 when there is none.</param>
/// <param name="Badges">The badges in full; 0 when there are none.</param>
/// <param name="CompactBadges">The badges in their compact form; 0 when there are none.</param>
public readonly record struct RowParts(double Fixed, int FixedCount, double Title, double Metadata, double Badges, double CompactBadges);

/// <summary>How a row lays out in a given width: the width each part gets, 0 for a part that is left out.</summary>
public readonly record struct RowLayout(double Title, double Metadata, double Badges, double CompactBadges);

/// <summary>
/// A title-first row's priorities when it is too narrow: the title is the most important text. First the
/// repository and author text trims, then it goes (below <c>minimumMetadata</c>); then the badges switch to their
/// compact form; only then the title trims. The status dot, id and age always stay.
/// </summary>
public static class RowFit
{
    /// <summary>The narrowest title beside a row's id; where less would be left, the id goes and the title takes its room.</summary>
    public const double MinimumTitleBesideId = 48;

    public static RowLayout Compute(double width, double spacing, RowParts parts, double minimumMetadata)
    {
        var gaps = parts.FixedCount; // one gap between each of the fixed parts and the title
        double Used(double title, double metadata, double badges) =>
            parts.Fixed + title + Gap(metadata) + metadata + Gap(badges) + badges + (gaps * spacing);
        double Gap(double part) => part > 0 ? spacing : 0;

        // Everything at full width.
        if (Used(parts.Title, parts.Metadata, parts.Badges) <= width)
        {
            return new RowLayout(parts.Title, parts.Metadata, parts.Badges, 0);
        }

        // The repository and author trim; below the minimum they go.
        if (parts.Metadata > 0)
        {
            var room = width - Used(parts.Title, 0, parts.Badges) - spacing;
            if (room >= minimumMetadata)
            {
                return new RowLayout(parts.Title, Math.Min(room, parts.Metadata), parts.Badges, 0);
            }
        }

        if (Used(parts.Title, 0, parts.Badges) <= width)
        {
            return new RowLayout(parts.Title, 0, parts.Badges, 0);
        }

        // The badges switch to their compact form; at last the title trims.
        var title = Math.Max(0, width - Used(0, 0, parts.CompactBadges));
        return new RowLayout(Math.Min(parts.Title, title), 0, 0, parts.CompactBadges);
    }

    /// <summary>
    /// The order for a row whose title must stay readable, and whose status is one piece of text in two forms (the
    /// environment table's change): <see cref="RowParts.Badges"/> is the full status, <see cref="RowParts.CompactBadges"/>
    /// its one-word form. The full status shows while the title fits whole beside it; otherwise the short form shows and
    /// the title trims beside it, down to <paramref name="minimumTitle"/>. The short form goes only when the title is at
    /// that minimum and there is still no room for it; the title then takes the rest. Neither form is ever trimmed, so
    /// the status is never cut with an ellipsis. The status dot, id and age always stay.
    /// </summary>
    public static RowLayout ComputeTitleFirst(double width, double spacing, RowParts parts, double minimumTitle)
    {
        var gaps = parts.FixedCount;
        double Used(double title, double badges) =>
            parts.Fixed + title + Gap(badges) + badges + (gaps * spacing);
        double Gap(double part) => part > 0 ? spacing : 0;

        // The title whole, with the full status.
        if (Used(parts.Title, parts.Badges) <= width)
        {
            return new RowLayout(parts.Title, 0, parts.Badges, 0);
        }

        // The title whole, with the short form.
        if (parts.CompactBadges > 0 && Used(parts.Title, parts.CompactBadges) <= width)
        {
            return new RowLayout(parts.Title, 0, 0, parts.CompactBadges);
        }

        // The title trims beside the short form, to its minimum.
        var titleRoom = width - Used(0, parts.CompactBadges);
        if (parts.CompactBadges > 0 && titleRoom >= minimumTitle)
        {
            return new RowLayout(Math.Min(parts.Title, titleRoom), 0, 0, parts.CompactBadges);
        }

        // The title is at its minimum and there is no room for the short form: it goes, and the title takes the rest.
        return new RowLayout(Math.Min(parts.Title, Math.Max(0, width - Used(0, 0))), 0, 0, 0);
    }
}
