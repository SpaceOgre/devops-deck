using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>One dialog's message and its suggestions.</summary>
public sealed class MentionSession
{
    public MentionSession(MentionLookup lookup)
    {
        Draft = new MentionDraft(lookup.Clip);
        Suggestions = new MentionSuggestions(Draft, lookup);
        SignInName = lookup.SignInName;
    }

    /// <summary>A person's sign-in name by id, to tell people of the same name apart, or null when not known.</summary>
    public Func<Guid, string?>? SignInName { get; }

    public MentionDraft Draft { get; }

    public MentionSuggestions Suggestions { get; }

    /// <summary>
    /// The text with <paramref name="choice"/> in it and a space after it when none follows, and where the caret is then: past
    /// that space, never over a line break. For a box that is given its whole text.
    /// </summary>
    public (string Text, int Caret) Put(MentionChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var end = Math.Min(choice.At + choice.Length, Draft.Text.Length);
        var (before, after) = (Draft.Text[..choice.At], Draft.Text[end..]);
        var space = after.Length > 0 && char.IsWhiteSpace(after[0]) ? string.Empty : " ";
        Draft.Expect(choice.At, end, TextEditKind.Insert);
        Draft.Update($"{before}{choice.Shown}{space}{after}");
        if (choice.Person is { } person)
        {
            Draft.Mark(choice.At, person.Id, person.Name);
        }

        var caret = choice.At + choice.Shown.Length;
        return (Draft.Text, caret < Draft.Text.Length && Draft.Text[caret] is ' ' or '\t' ? caret + 1 : caret);
    }

    /// <summary>
    /// Who the message mentions as it would be sent (<c>Mentions Ada Sample, Ivo Sample</c>), or null when nobody: each
    /// person once (by id), with the sign-in name where two share a name.
    /// </summary>
    public string? InWords
    {
        get
        {
            if (Draft.Active is not { Count: > 0 } active)
            {
                return null;
            }

            var people = active.DistinctBy(r => r.Id).ToList();
            var names = people.Select(p => people.Count(o => string.Equals(o.Name, p.Name, StringComparison.OrdinalIgnoreCase)) > 1
                && SignInName?.Invoke(p.Id) is { } signIn
                    ? $"{p.Name} ({signIn})"
                    : p.Name);
            return $"Mentions {string.Join(", ", names)}";
        }
    }
}

/// <summary>What a message preview names: what the page already knows, then the people chosen in the message and the items it could suggest.</summary>
public sealed class ChosenMentions(MentionDraft draft, IMarkdownMentions? page, IMentionItems? items = null) : IMarkdownMentions
{
    public event EventHandler? Changed
    {
        add => page?.Changed += value;
        remove => page?.Changed -= value;
    }

    public MarkdownMention? Find(MentionKind kind, int id) =>
        page?.Find(kind, id) ?? items?.Held(kind).FirstOrDefault(i => i.Shown.Id == id)?.Shown;

    public MarkdownPerson? FindPerson(Guid id)
    {
        if (page?.FindPerson(id) is { } known)
        {
            return known;
        }

        foreach (var range in draft.Ranges)
        {
            if (range.Id == id)
            {
                return new MarkdownPerson(id, new PersonKey(id.ToString("D"), range.Name));
            }
        }

        return null;
    }
}
