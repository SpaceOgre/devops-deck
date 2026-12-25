using System.Text.Json;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One field someone else changed while the form was open.</summary>
/// <param name="Field">The field's reference name.</param>
/// <param name="Name">What people call it.</param>
/// <param name="Before">Its value when the form read it, in words; for a long text empty.</param>
/// <param name="After">Its value now, in words; for a long text what changed in it.</param>
/// <param name="Lines">For a long text: the lines added and removed.</param>
public sealed record OtherChange(string Field, string Name, string Before, string After, IReadOnlyList<ChangedLine> Lines)
{
    public bool IsText => Lines.Count > 0;

    /// <summary>For a long text: all of it before and after, to tell who is named in it.</summary>
    public (string Before, string After) Texts { get; init; } = (string.Empty, string.Empty);

    /// <summary>Who changed the item to <paramref name="theirs"/>, and what the form does about it.</summary>
    /// <param name="theirs">The item as it is now.</param>
    /// <param name="me">The signed-in person's unique name, or null.</param>
    /// <param name="isOtherType">Its type changed too.</param>
    /// <param name="count">How many fields differ.</param>
    public static string InWords(EditedItem theirs, string? me, bool isOtherType, int count)
    {
        ArgumentNullException.ThrowIfNull(theirs);
        var by = theirs.Read.GetIdentity(WorkItem.ChangedByField);
        var mine = by?.UniqueName is { } name && string.Equals(name, me, StringComparison.OrdinalIgnoreCase);
        var who = by is null ? string.Empty : mine ? "The last change is your own, made elsewhere. " : $"The last change is by {by.DisplayName ?? by.UniqueName}. ";
        return who + (isOtherType ? $"Its type is now {theirs.Type}: cancel and choose Edit again, your text is kept."
            : count == 0 ? "No field differs, so it may be a comment."
            : "Nothing is saved before you have seen it.");
    }

    // What Azure DevOps writes itself with every change, or works out from another field listed beside it.
    private static readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Id", "System.Rev", "System.ChangedDate", "System.ChangedBy", "System.AuthorizedDate", "System.AuthorizedAs", "System.RevisedDate",
        "System.Watermark", "System.PersonId", "System.CommentCount", "System.History", "System.AreaId", "System.IterationId", "System.NodeName",
        "Microsoft.VSTS.Common.StateChangeDate",
    };

    private static readonly string[] _ownPrefixes = ["System.AreaLevel", "System.IterationLevel", "WEF_"];

    /// <summary>
    /// Every field that differs between two reads of one item, also those the form does not show, then its links. Empty
    /// when the new revision only added a comment.
    /// </summary>
    /// <param name="before">What the form read.</param>
    /// <param name="now">What Azure DevOps has now.</param>
    /// <param name="names">What the type calls its fields, by reference name.</param>
    public static IReadOnlyList<OtherChange> Between(EditedItem before, EditedItem now, IReadOnlyDictionary<string, string> names)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(names);
        var fields = (before.Read.Fields?.Keys ?? []).Concat(now.Read.Fields?.Keys ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => !_own.Contains(f) && !_ownPrefixes.Any(p => f.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        List<OtherChange> changes = [];
        foreach (var field in fields)
        {
            var (old, value) = (ValueOf(before.Read, field), ValueOf(now.Read, field));
            var reformatted = !string.Equals(before.FormatOf(field), now.FormatOf(field), StringComparison.OrdinalIgnoreCase);
            if (string.Equals(old, value, StringComparison.Ordinal) && !reformatted)
            {
                continue;
            }

            var name = names.GetValueOrDefault(field) ?? NameOf(field);
            if (IsLong(before, field, old) || IsLong(now, field, value))
            {
                var text = TextChanges.Between(PlainOf(before, field, old), PlainOf(now, field, value));
                var after = reformatted ? $"{(text.Lines.Count == 0 ? "The words are the same" : text.Summary)}; its formatting changed"
                    : text.Lines.Count == 0 && !LineBreaks.AreSame(old, value) ? "The words are the same; its formatting, a link or an image changed"
                    : text.Summary;
                changes.Add(new OtherChange(field, name, string.Empty, after, text.Lines) { Texts = (old, value) });
            }
            else
            {
                changes.Add(new OtherChange(field, name, InWords(before.Read, field, old), InWords(now.Read, field, value), []));
            }
        }

        // The parent is a field already, unless only the links say it; every other link is said by its count.
        if (before.ParentId != now.ParentId && changes.All(c => !string.Equals(c.Field, WorkItem.ParentField, StringComparison.OrdinalIgnoreCase)))
        {
            changes.Add(new OtherChange(WorkItem.ParentField, names.GetValueOrDefault(WorkItem.ParentField) ?? "Parent", IdOf(before), IdOf(now), []));
        }

        var (links, linksNow) = (LinksOf(before), LinksOf(now));
        var (added, removed) = (linksNow.Except(links).Count(), links.Except(linksNow).Count());
        if (added + removed > 0)
        {
            changes.Add(new OtherChange("relations", "Links", string.Empty,
                $"{added.ToString(System.Globalization.CultureInfo.InvariantCulture)} added, {removed.ToString(System.Globalization.CultureInfo.InvariantCulture)} removed", []));
        }

        return [.. changes.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static string IdOf(EditedItem item) => item.ParentId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(empty)";

    private static HashSet<string> LinksOf(EditedItem item) =>
        [.. (item.Read.Relations ?? [])
            .Where(r => !string.Equals(r.Rel, WorkItem.ParentRelation, StringComparison.OrdinalIgnoreCase))
            .Select(r => $"{r.Rel} {r.Url}")];

    // An identity by who it is: its picture's address and the like may change by themselves.
    private static string ValueOf(WorkItem item, string field) =>
        item.Fields?.TryGetValue(field, out var value) == true && value.ValueKind == JsonValueKind.Object && item.GetIdentity(field) is { } person
            ? person.UniqueName ?? person.Id ?? person.DisplayName ?? string.Empty
            : item.GetString(field) ?? string.Empty;

    private static string InWords(WorkItem item, string field, string value) =>
        value.Length == 0 ? "(empty)"
        : item.Fields?.TryGetValue(field, out var raw) == true && raw.ValueKind == JsonValueKind.Object ? item.GetIdentity(field)?.DisplayName ?? value
        : value;

    private static bool IsLong(EditedItem item, string field, string value) =>
        item.FormatOf(field) is not null || EditedItem.TextFields.Any(t => string.Equals(t.Field, field, StringComparison.OrdinalIgnoreCase))
        || value.Contains('\n', StringComparison.Ordinal) || Shared.Design.Markdown.HtmlMarkdown.LooksLikeHtml(value);

    // HTML shows as its words, never as itself.
    private static string PlainOf(EditedItem item, string field, string value) =>
        WorkItemText.Of(value, item.FormatOf(field)) is { Format: WorkItemTextFormat.Html } html ? html.PlainText : value;

    private static string NameOf(string field) => field[(field.LastIndexOf('.') + 1)..];
}
