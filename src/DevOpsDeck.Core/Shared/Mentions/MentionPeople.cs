using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>One person a mention can name.</summary>
/// <param name="Id">The identity's storage id, which the mention sends.</param>
/// <param name="Person">Name and picture.</param>
/// <param name="Detail">Why they are offered: Author, Reviewer, In the threads, In your team.</param>
public sealed record MentionPerson(Guid Id, PersonKey Person, string Detail)
{
    public string Name => Person.Name;

    /// <summary>The detail as the row says it: a group is marked as one.</summary>
    public string Label => Person.IsGroup ? $"{Detail} · group" : Detail;
}

/// <summary>What one source of people gave.</summary>
public closed record MentionSourceResult(IReadOnlyList<MentionPerson> People);

/// <summary>All it has.</summary>
public sealed record MentionPeopleRead(IReadOnlyList<MentionPerson> People) : MentionSourceResult(People);

/// <summary>Something could not be read: those who are known all the same. It is asked again at the next <c>@</c>.</summary>
/// <param name="People">Who is known.</param>
/// <param name="Note">What to say of it; null when nothing is said.</param>
public sealed record MentionPeopleMissing(IReadOnlyList<MentionPerson> People, string? Note) : MentionSourceResult(People);

/// <summary>One group of people to suggest. Asked the first time <c>@</c> is typed, and at a later one when something was missing.</summary>
public interface IMentionSource
{
    Task<MentionSourceResult> LoadAsync();
}

/// <summary>
/// What a message field needs to suggest people: who is signed in (offered last) and the groups in the order they are
/// shown. A further group is one more source at the end.
/// </summary>
public sealed record MentionLookup(Guid? Me, IReadOnlyList<IMentionSource> Sources, Func<Guid, string?>? SignInName = null)
{
    /// <summary>The work items and pull requests to suggest for <c>#</c> and <c>!</c>; null: neither opens the list.</summary>
    public IMentionItems? Items { get; init; }

    /// <summary>The most rows shown of what matches, for a list that draws all of them; null: every one.</summary>
    public int? MostRows { get; init; }

    /// <summary>What was cut or copied with its mentions, shared by every text of the organisation; alone, a text's own.</summary>
    public MentionClip Clip { get; init; } = new();
}

/// <summary>A person that matches, and the part of their name that does.</summary>
public sealed record MentionMatch(MentionPerson Person, int MatchStart, int MatchLength);

/// <summary>Filtering and order of the suggested people.</summary>
public static class MentionFilter
{
    /// <summary>
    /// The people whose name has a part starting with <paramref name="query"/> (case and accents ignored; the query may
    /// run over the following parts). Each id once, in the first group that has it; then the group's order, a match at
    /// the start of the name before one further in, the name; the signed-in user last.
    /// </summary>
    public static IReadOnlyList<MentionMatch> Filter(IEnumerable<IReadOnlyList<MentionPerson>> groups, string query, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(query);
        var wanted = Fold(query).Text;
        var seen = new HashSet<Guid>();
        var found = new List<(MentionMatch Match, int Group)>();
        var group = 0;
        foreach (var people in groups)
        {
            foreach (var person in people)
            {
                if (person.Id != Guid.Empty && seen.Add(person.Id) && Match(person, wanted) is { } match)
                {
                    found.Add((match, group));
                }
            }

            group++;
        }

        return [.. found
            .OrderBy(f => me is { } id && f.Match.Person.Id == id)
            .ThenBy(f => f.Group)
            .ThenBy(f => f.Match.MatchStart > 0)
            .ThenBy(f => f.Match.Person.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Match)];
    }

    private static MentionMatch? Match(MentionPerson person, string wanted)
    {
        if (wanted.Length == 0)
        {
            return new MentionMatch(person, 0, 0);
        }

        var (name, map) = Fold(person.Name);
        for (var i = 0; i + wanted.Length <= name.Length; i++)
        {
            var startsPart = i == 0 || (char.IsLetterOrDigit(name[i]) && !char.IsLetterOrDigit(name[i - 1]));
            if (startsPart && name.AsSpan(i).StartsWith(wanted, StringComparison.Ordinal))
            {
                var start = map[i];
                return new MentionMatch(person, start, map[i + wanted.Length - 1] + 1 - start);
            }
        }

        return null;
    }

    // Lower case without accents, and where each character left came from.
    internal static (string Text, List<int> Map) Fold(string value)
    {
        var folded = new StringBuilder(value.Length);
        var map = new List<int>(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var one = value[i].ToString();
            foreach (var c in char.IsSurrogate(value[i]) ? one : one.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    folded.Append(char.ToLowerInvariant(c));
                    map.Add(i);
                }
            }
        }

        return (folded.ToString(), map);
    }
}
