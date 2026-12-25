using System.Globalization;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>What the long texts of a form suggest while they are typed, and who is named in them already.</summary>
/// <param name="Suggest">What <c>@</c>, <c>#</c> and <c>!</c> offer; null: nothing.</param>
/// <param name="People">Names the people the item's texts mention; null: only those chosen here have a name.</param>
/// <param name="Chosen">The people chosen in these texts before the form was last closed, by id.</param>
public sealed record TextWriting(MentionLookup? Suggest = null, IMarkdownMentions? People = null, IReadOnlyDictionary<Guid, string>? Chosen = null);

/// <summary>The people a change newly mentions, in words; none is no news.</summary>
public sealed record NewNames(IReadOnlyList<string> Names);

/// <summary>The parser gave up on one of the texts: whom it names is not known.</summary>
public sealed record NamesNotRead;

/// <summary>Whom a change of a text newly mentions.</summary>
public union NamedPeople(NewNames, NamesNotRead);

/// <summary>
/// The people named in one long text of a form. Its box shows <c>@Name</c>; <see cref="Sent"/>, with <c>@&lt;GUID&gt;</c>, is the
/// text everything else goes by: what is compared, kept, laid on another person's change and sent. So a person who was
/// chosen is never lost on the way, and a text nobody touched is the same to the character. No Avalonia types.
/// </summary>
public sealed class TextMentions
{
    private const string Unread = "Whom and what it names could not be read.";

    private readonly IMarkdownMentions? _people;
    private readonly Dictionary<Guid, string> _names;
    private string? _sent;

    public TextMentions(TextWriting writing)
    {
        ArgumentNullException.ThrowIfNull(writing);
        _people = writing.People;
        _names = new(writing.Chosen ?? new Dictionary<Guid, string>());
        Session = new MentionSession(writing.Suggest ?? new MentionLookup(null, []));
        Preview = new ChosenMentions(Session.Draft, _people);
        // A paste too can bring somebody who was chosen in another text.
        Session.Draft.Edited += (_, _, _) => Learn();
        Session.Draft.Marked += () =>
        {
            Learn();
            Marked?.Invoke();
        };
    }

    /// <summary>A person was chosen: what is sent changed, and the text in the box did not.</summary>
    public event Action? Marked;

    public MentionSession Session { get; }

    /// <summary>Names the people in the text's preview.</summary>
    public IMarkdownMentions Preview { get; }

    /// <summary>The text as it is sent and kept.</summary>
    public string Sent => _sent ??= Session.Draft.Encode();

    /// <summary>Where the names stand that are sent as mentions, to tint them.</summary>
    public IReadOnlyList<(int Start, int Length)> Ranges => [.. Session.Draft.Active.Select(r => (r.Start, r.Length))];

    /// <summary>Who was chosen, by id: to keep beside <see cref="Sent"/>. Null for nobody.</summary>
    public IReadOnlyDictionary<Guid, string>? Chosen => _names.Count == 0 ? null : new Dictionary<Guid, string>(_names);

    /// <summary>The box's text changed.</summary>
    public void Update(string? text) => Session.Draft.Update(text);

    /// <summary>
    /// Begins with <paramref name="sent"/> and gives what the box shows: <c>@Name</c> for each person whose name is known. A
    /// mention that would not be sent back just as it was (in code, in lower case) stays as it is written.
    /// </summary>
    public string Show(string sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        Session.Suggestions.Close();
        Fill(Session.Draft, sent);
        _sent = null;
        return Session.Draft.Text;
    }

    /// <summary>Begins with a text as the box showed it, and the people who stood in it.</summary>
    public void Restore(string shown, IEnumerable<MentionRange> people)
    {
        Session.Suggestions.Close();
        Session.Draft.Restore(shown, people);
        Learn();
    }

    /// <summary>
    /// <paramref name="sent"/> takes the place of the text as typing would, so Undo brings back the text before and its people:
    /// <paramref name="type"/> gets what the box is to show and puts it there.
    /// </summary>
    public void Replace(string sent, Action<string> type)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(type);
        Session.Suggestions.Close();
        var shown = new MentionDraft();
        Fill(shown, sent);
        type(shown.Text);
        foreach (var range in shown.Ranges)
        {
            Session.Draft.Mark(range.Start, range.Id, range.Name);
        }
    }

    private void Fill(MentionDraft draft, string sent)
    {
        var places = Places(sent);
        Restore(draft, sent, places);
        if (places.Count > 0 && draft.Encode() != sent)
        {
            var active = draft.Active.ToHashSet();
            Restore(draft, sent, [.. places.Where((_, i) => i < draft.Ranges.Count && active.Contains(draft.Ranges[i]))]);
            if (draft.Encode() != sent)
            {
                draft.Restore(sent, []);
            }
        }
    }

    /// <summary>
    /// How to read a line of either text: the names of those who are known in place of their ids, with the sign-in name where
    /// the two texts together name others called the same.
    /// </summary>
    public Func<string, string> InNames(string before, string after)
    {
        List<Guid> among = [.. PeopleIn(before) ?? [], .. PeopleIn(after) ?? []];
        return line => MarkdownMentions.WithPeople(line, id => NameAmong(id, among));
    }

    /// <summary>
    /// What a change from <paramref name="before"/> to <paramref name="after"/> newly names, both as sent: the people it mentions and
    /// the work items, or that it could not be read; null for nothing. What was named before is not said again.
    /// </summary>
    /// <param name="before">The text before.</param>
    /// <param name="after">The text after.</param>
    /// <param name="own">The work item the text belongs to, which is no link to another; 0 for a new one.</param>
    public string? NewlyNamed(string before, string after, int own)
    {
        if (NewPeople(before, after) is not NewNames { Names: var added })
        {
            return Unread;
        }

        List<string> said = [];
        List<int> items;
        try
        {
            items = [.. MarkdownMentions.Find(after).Except(MarkdownMentions.Find(before)).Where(m => m.Kind == MentionKind.WorkItem && m.Id != own).Select(m => m.Id)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Unread;
        }

        if (added.Count > 0)
        {
            said.Add($"Mentions {WordText.Join(added)}.");
        }

        if (items.Count > 0)
        {
            said.Add($"Names {(items.Count == 1 ? "work item" : "work items")} {WordText.Join([.. items.Select(i => MarkdownMentions.Written(MentionKind.WorkItem, i))])}, "
                + $"which Azure DevOps may link to this one.");
        }

        return said.Count == 0 ? null : string.Join(' ', said);
    }

    /// <summary>
    /// The people <paramref name="after"/> mentions and <paramref name="before"/> does not, both as sent, in words.
    /// </summary>
    public NamedPeople NewPeople(string before, string after)
    {
        if (PeopleIn(before) is not { } named || PeopleIn(after) is not { } names)
        {
            return new NamesNotRead();
        }

        List<Guid> people = [.. names.Except(named)];
        var known = people.Where(id => NameOf(id) is not null).ToList();
        List<string> added = [.. known.Select(id => NameAmong(id, [.. named, .. names])!)];
        if (people.Count - known.Count is > 0 and var others)
        {
            added.Add($"{(others == 1 ? "a person" : $"{others.ToString(CultureInfo.InvariantCulture)} people")} known only by id");
        }

        return new NewNames(added);
    }

    /// <summary>The people <paramref name="sent"/> mentions whose names are not known here.</summary>
    public IReadOnlyList<Guid> Unnamed(string sent) => [.. (PeopleIn(sent) ?? []).Where(id => NameOf(id) is null)];

    // Several of one name, whichever of the texts names them, are told apart by how they sign in.
    private string? NameAmong(Guid id, IReadOnlyCollection<Guid> among) =>
        NameOf(id) is not { } name ? null
        : among.Any(o => o != id && string.Equals(NameOf(o), name, StringComparison.OrdinalIgnoreCase)) && Session.SignInName?.Invoke(id) is { } signIn ? $"{name} ({signIn})"
        : name;

    // Null for a text the parser gives up on (nested too deep).
    private static IReadOnlyList<Guid>? PeopleIn(string text)
    {
        try
        {
            return MarkdownMentions.FindPeople(text);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void Learn()
    {
        _sent = null;
        foreach (var range in Session.Draft.Ranges)
        {
            _names[range.Id] = range.Name;
        }
    }

    private string? NameOf(Guid id) => _names.TryGetValue(id, out var name) ? name : _people?.FindPerson(id)?.Person.Name;

    // Each mention of a known person: where it stands in the text as sent, who, and their name.
    private List<(int At, Guid Id, string Name)> Places(string sent)
    {
        List<(int At, Guid Id, string Name)> places = [];
        foreach (var id in PeopleIn(sent) ?? [])
        {
            if (NameOf(id) is not { Length: > 0 } name)
            {
                continue;
            }

            var written = MarkdownMentions.Written(id);
            for (var at = sent.IndexOf(written, StringComparison.Ordinal); at >= 0; at = sent.IndexOf(written, at + written.Length, StringComparison.Ordinal))
            {
                places.Add((at, id, name));
            }
        }

        places.Sort((a, b) => a.At.CompareTo(b.At));
        return places;
    }

    private static void Restore(MentionDraft draft, string sent, List<(int At, Guid Id, string Name)> places)
    {
        var shown = new System.Text.StringBuilder(sent.Length);
        List<MentionRange> ranges = [];
        var from = 0;
        foreach (var (at, id, name) in places)
        {
            shown.Append(sent, from, at - from);
            ranges.Add(new MentionRange(shown.Length, name.Length + 1, id, name));
            shown.Append('@').Append(name);
            from = at + MarkdownMentions.PersonLength;
        }

        draft.Restore(shown.Append(sent, from, sent.Length - from).ToString(), ranges);
    }
}
