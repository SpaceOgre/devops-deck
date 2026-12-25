using System.Globalization;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>What the long texts of a form suggest while they are typed, and who is named in them already.</summary>
/// <param name="Suggest">What <c>@</c>, <c>#</c> and <c>!</c> offer; null: nothing.</param>
/// <param name="People">Names the people the item's texts mention; null: only those chosen here have a name.</param>
/// <param name="Chosen">The people chosen in these texts before the form was last closed, by id.</param>
public sealed record TextWriting(MentionLookup? Suggest = null, IMarkdownMentions? People = null, IReadOnlyDictionary<Guid, string>? Chosen = null);

/// <summary>
/// The people named in one long text of a form. Its box shows <c>@Name</c>; <see cref="Sent"/>, with <c>@&lt;GUID&gt;</c>, is the
/// text everything else goes by: what is compared, kept, laid on another person's change and sent. So a person who was
/// chosen is never lost on the way, and a text nobody touched is the same to the character. No Avalonia types.
/// </summary>
public sealed class TextMentions
{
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
        Session.Draft.Edited += (_, _, _) => _sent = null;
        Session.Draft.Marked += () =>
        {
            _sent = null;
            foreach (var range in Session.Draft.Ranges)
            {
                _names[range.Id] = range.Name;
            }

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
        var places = Places(sent);
        Restore(sent, places);
        if (places.Count > 0 && Session.Draft.Encode() != sent)
        {
            var active = Session.Draft.Active.ToHashSet();
            Restore(sent, [.. places.Where((_, i) => i < Session.Draft.Ranges.Count && active.Contains(Session.Draft.Ranges[i]))]);
            if (Session.Draft.Encode() != sent)
            {
                Session.Draft.Restore(sent, []);
            }
        }

        _sent = null;
        return Session.Draft.Text;
    }

    /// <summary><paramref name="text"/> with the names of those who are known in place of their ids, to read.</summary>
    public string InNames(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return MarkdownMentions.WithPeople(text, NameOf);
    }

    /// <summary>
    /// What a change from <paramref name="before"/> to <paramref name="after"/> newly names, both as sent: the people it mentions and
    /// the work items; null for nothing. What was named before is not said again.
    /// </summary>
    /// <param name="before">The text before.</param>
    /// <param name="after">The text after.</param>
    /// <param name="own">The work item the text belongs to, which is no link to another; 0 for a new one.</param>
    public string? NewlyNamed(string before, string after, int own)
    {
        List<string> said = [];
        List<Guid> people;
        List<int> items;
        try
        {
            people = [.. MarkdownMentions.FindPeople(after).Except(MarkdownMentions.FindPeople(before))];
            items = [.. MarkdownMentions.Find(after).Except(MarkdownMentions.Find(before)).Where(m => m.Kind == MentionKind.WorkItem && m.Id != own).Select(m => m.Id)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A text the parser gives up on (nested too deep) shows no mention either.
            return null;
        }

        if (people.Count > 0)
        {
            var known = people.Where(id => NameOf(id) is not null).ToList();
            var names = known.Select(id => known.Count(o => string.Equals(NameOf(o), NameOf(id), StringComparison.OrdinalIgnoreCase)) > 1
                && Session.SignInName?.Invoke(id) is { } signIn ? $"{NameOf(id)} ({signIn})" : NameOf(id)!).ToList();
            if (people.Count - known.Count is > 0 and var others)
            {
                names.Add($"{(others == 1 ? "a person" : $"{others.ToString(CultureInfo.InvariantCulture)} people")} known only by id");
            }

            said.Add($"Mentions {WordText.Join(names)}.");
        }

        if (items.Count > 0)
        {
            said.Add($"Names {(items.Count == 1 ? "work item" : "work items")} {WordText.Join([.. items.Select(i => MarkdownMentions.Written(MentionKind.WorkItem, i))])}, "
                + $"which Azure DevOps may link to this one.");
        }

        return said.Count == 0 ? null : string.Join(' ', said);
    }

    private string? NameOf(Guid id) => _names.TryGetValue(id, out var name) ? name : _people?.FindPerson(id)?.Person.Name;

    // Each mention of a known person: where it stands in the text as sent, who, and their name.
    private List<(int At, Guid Id, string Name)> Places(string sent)
    {
        List<(int At, Guid Id, string Name)> places = [];
        IReadOnlyList<Guid> people;
        try
        {
            people = MarkdownMentions.FindPeople(sent);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return places;
        }

        foreach (var id in people)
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

    private void Restore(string sent, List<(int At, Guid Id, string Name)> places)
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

        Session.Draft.Restore(shown.Append(sent, from, sent.Length - from).ToString(), ranges);
    }
}
