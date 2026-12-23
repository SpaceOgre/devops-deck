using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One environment and the work item field a deploy step writes for it (<c>environments[].workItemField</c>).</summary>
/// <param name="Environment">The environment's name, as the profile writes it.</param>
/// <param name="Field">The field's reference name (<c>Custom.OnTest</c>).</param>
/// <param name="Colour">The profile's colour of the environment, as written, or null.</param>
public sealed record EnvironmentField(string Environment, string Field, string? Colour = null);

/// <summary>
/// The environments a work item has reached, as its fields say (no request of its own).
/// A deploy step writes, after each deploy, "the run or version that first brought it" into one field per
/// environment, and empties it when a deploy took the change off. So a field with
/// text means "on that environment since that run or version", an empty or missing one "not there". The fields are as
/// true as that step; the pane's live check (<see cref="WorkItemEnvironmentsRule"/>) says when they disagree.
/// </summary>
public static class WorkItemEnvironmentFields
{
    /// <summary>The longest value a badge shows; a longer one is cut with "…" (the tooltip has it whole).</summary>
    public const int MaxValueLength = 16;

    /// <summary>The profile's environments that name a field, in promotion order; none without any.</summary>
    public static IReadOnlyList<EnvironmentField> Of(ConnectionProfile? profile) =>
        [.. (profile?.EnvironmentList ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e.WorkItemField))
            .Select(e => new EnvironmentField(e.Name, e.WorkItemField!.Trim(), e.Colour))];

    /// <summary>
    /// The fields a work item batch asks for on this connection: <see cref="LoadWorkItems.Fields"/>, and the environments'
    /// fields when the profile names any (each once, ignoring case). The same request, one more name in its body each.
    /// </summary>
    public static IReadOnlyList<string> BatchFields(ConnectionProfile? profile)
    {
        var fields = Of(profile);
        return fields.Count == 0
            ? LoadWorkItems.Fields
            : [.. LoadWorkItems.Fields.Concat(fields.Select(f => f.Field)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// What <paramref name="item"/>'s environment fields hold, in the order of <paramref name="fields"/> (promotion order),
    /// for the fields with text only (a number is read as its text); null when none has text.
    /// </summary>
    public static IReadOnlyList<DeployedField>? Read(WorkItem item, IReadOnlyList<EnvironmentField> fields)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fields);
        List<DeployedField>? values = null;
        foreach (var field in fields)
        {
            if (item.GetString(field.Field) is { } text && text.Trim() is { Length: > 0 } value)
            {
                values ??= [];
                values.Add(new DeployedField(field.Environment, field.Field, value, field.Colour));
            }
        }

        return values;
    }

    /// <summary>The value the item's field holds for <paramref name="environment"/> (ignoring case), or null.</summary>
    public static DeployedField? ValueOf(WorkItemSnapshot item, string environment) =>
        (item ?? throw new ArgumentNullException(nameof(item))).Deployed?
            .FirstOrDefault(d => string.Equals(d.Environment, environment, StringComparison.OrdinalIgnoreCase));

    /// <summary>The row's badges: one per environment whose field has text, in promotion order.</summary>
    public static EnvironmentBadges Badges(WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return EnvironmentBadges.Of([.. (item.Deployed ?? []).Select(EnvironmentBadge.Create)]);
    }
}

/// <summary>An environment a work item has reached, as its row shows it.</summary>
/// <param name="Environment">The environment.</param>
/// <param name="Value">What the field says brought it (a version or a run), as written.</param>
/// <param name="Tone">The badge's tone (<see cref="EnvironmentTone"/>: from the profile's colour).</param>
/// <param name="Colour">The profile's colour when no badge has it, shown as a dot beside the badge; else null.</param>
/// <param name="Text">The badge's text: <c>Test v2.8.0</c> in full, <c>Test</c> compact.</param>
/// <param name="ToolTip">What it means, in words.</param>
public sealed record EnvironmentBadge(string Environment, string Value, BadgeTone Tone, HexColour? Colour, string Text, string ToolTip)
{
    public bool HasColour => Colour is not null;

    public static EnvironmentBadge Create(DeployedField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var value = field.Value;
        var shown = value.Length > WorkItemEnvironmentFields.MaxValueLength
            ? string.Concat(value.AsSpan(0, WorkItemEnvironmentFields.MaxValueLength - 1), "…")
            : value;
        return new EnvironmentBadge(
            field.Environment,
            value,
            EnvironmentTone.Of(field.Colour),
            EnvironmentTone.ColourOf(field.Colour),
            $"{field.Environment} {shown}",
            $"On {field.Environment} since {value}, as the deploy step wrote it in {field.Field}.");
    }
}

/// <summary>A row's environment badges and their compact form.</summary>
/// <param name="Badges">The badges in full, in promotion order.</param>
/// <param name="Compact">
/// The compact form: the last environment reached in promotion order, by name only (a narrow row has room for one badge
/// beside a story's progress and state, swept down to 300 px).
/// </param>
/// <param name="ToolTip">Every badge's meaning, one per line: the compact badge's tooltip.</param>
public sealed record EnvironmentBadges(IReadOnlyList<EnvironmentBadge> Badges, EnvironmentBadge? Compact, string ToolTip)
{
    public static EnvironmentBadges None { get; } = new([], null, string.Empty);

    public bool Any => Badges.Count > 0;

    public static EnvironmentBadges Of(IReadOnlyList<EnvironmentBadge> badges)
    {
        ArgumentNullException.ThrowIfNull(badges);
        if (badges.Count == 0)
        {
            return None;
        }

        var last = badges[^1];
        return new EnvironmentBadges(
            badges,
            last with { Text = last.Environment },
            string.Join(System.Environment.NewLine, badges.Select(b => b.ToolTip)));
    }
}
