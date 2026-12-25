using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Whether a long text of a work item can be edited here.</summary>
public enum EditTextKind
{
    /// <summary>It holds nothing: what is typed is saved as Markdown.</summary>
    Empty,

    /// <summary>Azure DevOps marks it as Markdown.</summary>
    Markdown,

    /// <summary>Azure DevOps marks it as HTML: saving Markdown over it is for good, so it is only shown.</summary>
    Html,

    /// <summary>It holds text and Azure DevOps marks no format: a guess is not enough to change it for good, so it is only shown.</summary>
    Unmarked,
}

/// <summary>A work item as it was read for an edit of one of its long texts.</summary>
/// <param name="Text">What the read says of the text.</param>
/// <param name="Rev">The revision read, which the save tests; 0 without one.</param>
/// <param name="ChangedBy">Who made that revision; null when Azure DevOps did not say it, and for the signed-in person.</param>
public sealed record LongTextRead(TextRead Text, int Rev = 0, string? ChangedBy = null);

/// <summary>The long texts of a work item: which there are, what form one has, and one of them read whole for an edit.</summary>
public static partial class WorkItemLongText
{
    /// <summary>Why a text that Azure DevOps does not mark as Markdown is not edited where nothing turns it into Markdown.</summary>
    public const string NotMarkdown = "This text has an older format: edit it on the computer or in the browser.";

    /// <summary>The long texts that are shown, with their titles, in order.</summary>
    public static IReadOnlyList<(string Field, string Title)> Fields { get; } = [(WorkItem.DescriptionField, "Description"), .. LoadWorkItemDetails.SectionFields];

    /// <summary>The title of one of <see cref="Fields"/>; null for another field.</summary>
    public static string? TitleOf(string field) => Fields.Where(f => f.Field == field).Select(f => f.Title).FirstOrDefault();

    /// <summary>The long texts that a work item's page shows: the description, also an empty one, and the others that have words.</summary>
    public static IReadOnlyList<WorkItemTextField> Of(WorkItemDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        return [new(Fields[0].Field, Fields[0].Title, details.Description), .. details.Sections];
    }

    /// <summary>The form of a text.</summary>
    /// <param name="text">The text as stored.</param>
    /// <param name="format">The format Azure DevOps marks it with, or null.</param>
    public static EditTextKind KindOf(string text, string? format)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Equals(format, "markdown", StringComparison.OrdinalIgnoreCase) ? EditTextKind.Markdown
            : IsBlank(text) ? EditTextKind.Empty
            : string.Equals(format, "html", StringComparison.OrdinalIgnoreCase) ? EditTextKind.Html
            : EditTextKind.Unmarked;
    }

    /// <summary>The format Azure DevOps marks <paramref name="field"/> with, or null.</summary>
    public static string? FormatOf(WorkItem item, string field)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.MultilineFieldsFormat?.FirstOrDefault(f => string.Equals(f.Key, field, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>
    /// Reads one text for an edit that keeps its form: whole, now, and only when it is marked as Markdown and its item is in the
    /// connected project. One request.
    /// </summary>
    public static async Task<LongTextRead> ReadAsync(ActiveConnection connection, int id, string field, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var (rev, changedBy) = (0, (string?)null);
        var text = await EditRules.ReadAsync("The work item", async () =>
        {
            if (await connection.WorkItems.GetDetailsAsync(id, cancellationToken) is not { } read)
            {
                return new TextGone("The work item");
            }

            if (!await connection.WorkItems.IsOwnProjectAsync(read.TeamProject, cancellationToken))
            {
                return new TextLocked("It is in another project, so it can only be changed in the browser.");
            }

            if (read.Rev < 1)
            {
                return new TextNotRead("Azure DevOps answered without the work item's revision.");
            }

            rev = read.Rev;
            changedBy = Shared.People.PersonKey.IsSame(read.ChangedBy?.Id, connection.UserId ?? Guid.Empty) ? null : read.ChangedBy?.DisplayName;
            var there = read.GetString(field) ?? string.Empty;
            return KindOf(there, FormatOf(read, field)) switch
            {
                EditTextKind.Markdown => new TextFound(there),
                EditTextKind.Empty => new TextLocked("The text was removed, and a new one is written on the computer or in the browser."),
                EditTextKind.Html or EditTextKind.Unmarked => new TextLocked(NotMarkdown),
            };
        });
        return new LongTextRead(text, rev, changedBy);
    }

    // Azure DevOps leaves "<div><br></div>" in a field someone emptied.
    private static bool IsBlank(string text) => string.IsNullOrWhiteSpace(BlankTag().Replace(text, " "));

    [GeneratedRegex(@"</?(?:div|p|br|span)\s*/?>|&nbsp;", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlankTag();
}
