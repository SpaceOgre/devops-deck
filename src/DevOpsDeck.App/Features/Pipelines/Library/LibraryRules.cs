using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>The Library's words, its filter and what is copied. Pure; tests call it.</summary>
public static class LibraryRules
{
    /// <summary>What stands in a secret's place.</summary>
    public const string SecretText = "not shown by Azure DevOps";

    /// <summary>The filter's words; none for an empty box.</summary>
    public static IReadOnlyList<string> Words(string? filter) =>
        (filter ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Whether every word is in the group's name, or in the name or the value of one of its variables. What is not known
    /// (a secret's value) finds nothing.
    /// </summary>
    public static bool Matches(LibraryGroup group, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(words);
        return words.All(word => Has(group.Name, word)
            || group.Variables.Any(v => Has(v.Name, word) || (v.Value is LibraryValue.Shown shown && Has(shown.Text, word))));
    }

    /// <summary>The places of <paramref name="words"/> in <paramref name="text"/>, from the left, joined where they overlap.</summary>
    public static IReadOnlyList<CharRange> Marks(string text, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var found = new List<CharRange>();
        foreach (var word in words)
        {
            TextSearch.FindIn(text, word, matchCase: false, found);
        }

        var marks = new List<CharRange>();
        foreach (var place in found.OrderBy(p => p.Start))
        {
            if (marks is [.., var last] && place.Start <= last.Start + last.Length)
            {
                marks[^1] = last with { Length = Math.Max(last.Length, place.Start + place.Length - last.Start) };
            }
            else
            {
                marks.Add(place);
            }
        }

        return marks;
    }

    /// <summary>
    /// A row's right side: <c>6 · 2 h</c>, or for a group that differs from the others what it is and how many it has
    /// (<c>Key Vault · 6</c>, <c>other projects too · 4</c>); its age is then in the tooltip and the pane.
    /// </summary>
    public static string RowText(LibraryGroup group, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(group);
        var count = group.Variables.Count.ToString(CultureInfo.InvariantCulture);
        List<string> parts = [];
        if (group.IsKeyVault)
        {
            parts.Add("Key Vault");
        }

        if (group.IsInOtherProjects)
        {
            parts.Add("other projects too");
        }

        parts.Add(count);
        if (parts.Count == 1 && group.ChangedAt is { } at)
        {
            parts.Add(TimeText.Age(at, now));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>A row's tooltip: everything known of the group but its variables.</summary>
    public static string ToolTip(LibraryGroup group, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(group);
        return string.Join('\n', new[]
        {
            group.Name,
            group.Description,
            WordText.Count(group.Variables.Count, "variable"),
            ChangedText(group, now),
            NoteText(group),
        }.OfType<string>().Where(l => l.Length > 0));
    }

    /// <summary><c>Changed by Alex Example, 14 Dec 08:12</c>, with the year when it is not this one; null when neither is known.</summary>
    public static string? ChangedText(LibraryGroup group, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(group);
        var when = group.ChangedAt?.ToLocalTime() is { } at
            ? at.ToString(at.Year == now.ToLocalTime().Year ? "d MMM HH:mm" : "d MMM yyyy HH:mm", CultureInfo.InvariantCulture)
            : null;
        return (group.ChangedBy, when) switch
        {
            ("", null) => null,
            ("", _) => $"Changed {when}",
            (var by, null) => $"Changed by {by}",
            var (by, _) => $"Changed by {by}, {when}",
        };
    }

    /// <summary>What to know of a group linked to a vault, or used by other projects; null for any other.</summary>
    public static string? NoteText(LibraryGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        List<string> notes = [];
        if (group.IsKeyVault)
        {
            notes.Add("Linked to an Azure Key Vault: Azure DevOps knows the names only.");
        }

        if (group.IsInOtherProjects)
        {
            notes.Add(group.OtherProjects.Count > 0 ? $"Also used by {WordText.Join(group.OtherProjects)}." : "Other projects use it too.");
        }

        return notes.Count > 0 ? string.Join(' ', notes) : null;
    }

    /// <summary>
    /// Whether <paramref name="variable"/> can be a <c>name=value</c> line: its value is known and on one line. The rest of a value
    /// with line breaks would look like other variables.
    /// </summary>
    public static bool IsLine(LibraryVariable variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return variable.Value is LibraryValue.Shown shown && shown.Text.AsSpan().IndexOfAny('\r', '\n') < 0;
    }

    /// <summary>The group as <c>name=value</c> lines, of the variables that can be one (<see cref="IsLine"/>).</summary>
    public static string Lines(LibraryGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return string.Join(Environment.NewLine, group.Variables.Where(IsLine).Select(v => $"{v.Name}={((LibraryValue.Shown)v.Value).Text}"));
    }

    /// <summary>The toast after <see cref="Lines"/>, which says what was left out and names no variable.</summary>
    public static string LinesCopied(LibraryGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var copied = group.Variables.Count(IsLine);
        var unknown = group.Variables.Count(v => v.Value is not LibraryValue.Shown);
        var broken = group.Variables.Count - copied - unknown;
        List<string> left = [];
        if (unknown > 0)
        {
            left.Add($"{unknown.ToString(CultureInfo.InvariantCulture)} whose value Azure DevOps does not show");
        }

        if (broken > 0)
        {
            left.Add($"{broken.ToString(CultureInfo.InvariantCulture)} whose value has line breaks");
        }

        return $"Copied {WordText.Count(copied, "variable")} as name=value" + (left.Count == 0 ? string.Empty : $", without {WordText.Join(left)}");
    }

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
}
