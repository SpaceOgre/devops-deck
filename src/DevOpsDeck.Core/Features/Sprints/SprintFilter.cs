using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>One of the Sprints page's filters.</summary>
public enum SprintFilterField
{
    Sprint,
    Assignee,
    Type,
    State,
    Text,
}

/// <summary>
/// The Sprints page's filters, applied in memory to the team's work items (combined: an item must match each one set).
/// Kept for the page's life only; the scope (Everyone or Mine) is apart and saved.
/// </summary>
/// <param name="Sprint">One relevant sprint by name, or null for all of them.</param>
/// <param name="Assignee">The assignee's name, <see cref="SprintFilterRules.Unassigned"/> for none, or null for anyone.</param>
/// <param name="Type">The type (<c>Task</c>), or null for any.</param>
/// <param name="State">The state's name (<c>Active</c>), or null for any.</param>
/// <param name="Text">Words that must each appear in the title or the id, or null.</param>
public sealed record SprintFilter(
    string? Sprint = null,
    string? Assignee = null,
    string? Type = null,
    string? State = null,
    string? Text = null)
{
    public static SprintFilter None { get; } = new();

    /// <summary>Whether no filter is set.</summary>
    public bool IsEmpty => Sprint is null && Assignee is null && Type is null && State is null && string.IsNullOrWhiteSpace(Text);
}

/// <summary>An active filter as the chips show it.</summary>
/// <param name="Field">Which filter.</param>
/// <param name="Label">What the chip says: <c>Assignee: Noor Sample</c>.</param>
public sealed record SprintFilterChip(SprintFilterField Field, string Label);

/// <summary>The values the pickers offer: those the loaded items carry, sorted.</summary>
/// <param name="Sprints">The relevant sprints' names, in the page's order.</param>
/// <param name="Assignees">"Unassigned" (when an item has none), then the names.</param>
/// <param name="Types">The types.</param>
/// <param name="States">The states.</param>
public sealed record SprintFilterChoices(
    IReadOnlyList<string> Sprints,
    IReadOnlyList<string> Assignees,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> States);

/// <summary>
/// What the Sprints page's scope and filters mean, applied in memory to the team's work items: nothing here reads Azure
/// DevOps, so a filter never costs a request. Names compare ignoring case; the text box's words must each appear in the
/// title or the id (<c>4102</c> and <c>#4102</c> both find it).
/// </summary>
public static class SprintFilterRules
{
    /// <summary>The assignee filter's value for items assigned to no one.</summary>
    public const string Unassigned = "Unassigned";

    /// <summary>Whether <paramref name="item"/> is in <paramref name="scope"/> and matches <paramref name="filter"/> (the sprint aside: it picks groups).</summary>
    public static bool Matches(SprintFilter filter, SprintsScope scope, WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(item);
        return (scope != SprintsScope.Mine || item.IsMine)
            && (filter.Assignee is null || (string.Equals(filter.Assignee, Unassigned, StringComparison.OrdinalIgnoreCase)
                ? item.AssignedTo is null
                : string.Equals(filter.Assignee, item.AssignedTo, StringComparison.OrdinalIgnoreCase)))
            && Same(filter.Type, item.Type)
            && Same(filter.State, item.State)
            && TextMatches(filter.Text, item);
    }

    /// <summary>Whether the page shows the group of <paramref name="sprint"/> (its name) under <paramref name="filter"/>.</summary>
    public static bool ShowsSprint(SprintFilter filter, string sprint)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return Same(filter.Sprint, sprint);
    }

    /// <summary>Whether every word of <paramref name="text"/> is in the title (ignoring case) or the id; empty matches all.</summary>
    public static bool TextMatches(string? text, WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return TextMatches(text, item.Id, item.Title);
    }

    /// <summary>The same for anything with a number and a title.</summary>
    public static bool TextMatches(string? text, int number, string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var id = number.ToString(CultureInfo.InvariantCulture);
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bare = word.TrimStart('#');
            var inId = bare.Length > 0 && id.Contains(bare, StringComparison.Ordinal);
            if (!inId && !title.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The pickers' values from the loaded items of the relevant sprints (story headers from other sprints included).</summary>
    public static SprintFilterChoices Choices(WorkItemList? list, IReadOnlyList<SprintInPhase> sprints)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        var items = list?.Items ?? [];
        var names = items.Select(i => i.AssignedTo).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase);
        return new SprintFilterChoices(
            [.. sprints.Select(s => s.Sprint.Name)],
            [.. items.Any(i => i.AssignedTo is null) ? new[] { Unassigned } : [], .. names],
            [.. items.Select(i => i.Type).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)],
            [.. items.Select(i => i.State).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)]);
    }

    /// <summary>The filters set, as chips, in the order of the pickers (the text first).</summary>
    public static IReadOnlyList<SprintFilterChip> Chips(SprintFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var chips = new List<SprintFilterChip>();
        if (!string.IsNullOrWhiteSpace(filter.Text))
        {
            chips.Add(new(SprintFilterField.Text, $"Text: {filter.Text.Trim()}"));
        }

        Add(chips, SprintFilterField.Sprint, "Sprint", filter.Sprint);
        Add(chips, SprintFilterField.Assignee, "Assignee", filter.Assignee);
        Add(chips, SprintFilterField.Type, "Type", filter.Type);
        Add(chips, SprintFilterField.State, "State", filter.State);
        return chips;
    }

    /// <summary><paramref name="filter"/> without <paramref name="field"/>.</summary>
    public static SprintFilter Without(SprintFilter filter, SprintFilterField field)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return field switch
        {
            SprintFilterField.Sprint => filter with { Sprint = null },
            SprintFilterField.Assignee => filter with { Assignee = null },
            SprintFilterField.Type => filter with { Type = null },
            SprintFilterField.State => filter with { State = null },
            SprintFilterField.Text => filter with { Text = null },
        };
    }

    /// <summary>
    /// Applies <c>field=value</c> (<c>--action filter:assignee=Unassigned</c>): <c>sprint</c>, <c>assignee</c>, <c>type</c>,
    /// <c>state</c> or <c>text</c>; an empty value removes that filter. False for an unknown field.
    /// </summary>
    public static bool TryApply(string text, SprintFilter filter, out SprintFilter result)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(filter);
        result = filter;
        var equals = text.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0)
        {
            return false;
        }

        var value = text[(equals + 1)..].Trim();
        var set = value.Length == 0 ? null : value;
        switch (text[..equals].Trim().ToLowerInvariant())
        {
            case "sprint":
                result = filter with { Sprint = set };
                return true;
            case "assignee":
                result = filter with { Assignee = set };
                return true;
            case "type":
                result = filter with { Type = set };
                return true;
            case "state":
                result = filter with { State = set };
                return true;
            case "text":
                result = filter with { Text = set };
                return true;
            default:
                return false;
        }
    }

    private static bool Same(string? wanted, string? value) => wanted is null || string.Equals(wanted, value, StringComparison.OrdinalIgnoreCase);

    private static void Add(List<SprintFilterChip> chips, SprintFilterField field, string name, string? value)
    {
        if (value is not null)
        {
            chips.Add(new(field, $"{name}: {value}"));
        }
    }
}
