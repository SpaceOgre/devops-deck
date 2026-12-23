using System.Globalization;

namespace DevOpsDeck.App.Shared.Tags;

/// <summary>
/// Tag names as Azure DevOps takes them (work items and pull requests share a project's tags), and the words the two
/// slices' tag actions share.
/// </summary>
public static class TagNames
{
    /// <summary>The longest tag Azure DevOps takes.</summary>
    public const int MaxLength = 400;

    /// <summary>The names of the actions: the two direct ones, the one that asks first, and the one that opens the picker.</summary>
    public const string AddAction = "add-tag";

    public const string RemoveAction = "remove-tag";

    public const string CreateAction = "create-tag";

    /// <summary>
    /// Whether two names are one tag. Ignoring case, so another spelling of a tag is never created without the user
    /// seeing the one there is.
    /// </summary>
    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool Contains(IEnumerable<string> tags, string tag) => tags.Any(t => Same(t, tag));

    /// <summary>A work item's <c>System.Tags</c> as its tags, each trimmed, in its order.</summary>
    public static IReadOnlyList<string> Parse(string? field) =>
        field?.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <summary>Why Azure DevOps would not take <paramref name="name"/> as a tag, or null.</summary>
    public static string? Problem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return "A tag needs a name.";
        }

        if (trimmed.Length > MaxLength)
        {
            return $"A tag has at most {MaxLength.ToString(CultureInfo.InvariantCulture)} characters.";
        }

        if (trimmed.AsSpan().ContainsAny(',', ';'))
        {
            return "A tag cannot contain a comma or a semicolon.";
        }

        return trimmed.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
            ? "A tag cannot contain control or formatting characters."
            : null;
    }

    /// <summary>The confirm dialog's title for a tag that does not exist yet.</summary>
    public static string CreateTitle(string name) => $"Create the tag “{name}”?";

    /// <summary>Everything the create does, in plain words (the dialog's text).</summary>
    /// <param name="name">The new tag.</param>
    /// <param name="words">What it is added to: <c>!4821</c>, <c>Task 4102</c>.</param>
    /// <param name="noun"><c>pull request</c> or <c>work item</c>.</param>
    public static string CreateConsequence(string name, string words, string noun)
    {
        var text = $"A new tag is created in the project and added to {words}, and everyone in the project will see it in their lists. "
            + $"Removing it from the {noun} does not delete the tag at once: Azure DevOps deletes a tag that has not been used for three days. "
            + "If you may not create tags in this project, Azure DevOps refuses and nothing changes.";
        return name.StartsWith('@') ? text + " A tag that starts with @ cannot be used in queries." : text;
    }

    /// <summary>What a refused create says after "Could not create the tag": Azure DevOps's words, and the permission.</summary>
    public static string Refused(string name, string reason) =>
        $"Could not create the tag “{name}”. Azure DevOps said: {reason} Creating a tag needs the permission “Create tag definition” in the project; "
            + "without it, pick a tag that exists.";

    /// <summary>A create whose check against the project's tags could not be made.</summary>
    public const string CannotCheck = "The project's tags could not be read, so nothing was sent. F5 reads them again.";

    /// <summary>A tag of another spelling is there since the picker listed them.</summary>
    public static string ExistsAlready(string existing) => $"The tag “{existing}” exists already: nothing was sent. Pick it from the list.";
}
