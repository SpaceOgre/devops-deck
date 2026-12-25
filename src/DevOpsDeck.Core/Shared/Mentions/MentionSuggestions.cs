using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>One row of the list, with the name or title split round the part that matches.</summary>
public closed partial class MentionRow : ObservableObject
{
    private protected MentionRow(string text, int start, int length, string detail) =>
        (Before, Match, After, Detail) = (text[..start], text.Substring(start, length), text[(start + length)..], detail);

    public string Before { get; }

    public string Match { get; }

    public string After { get; }

    /// <summary>What the row says at its end.</summary>
    public string Detail { get; }

    /// <summary>What stands in the text when it is chosen: <c>@Robin Sample</c>, <c>#4101</c>.</summary>
    public abstract string Written { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Whether it is about the same one as <paramref name="other"/>, maybe with another name or title.</summary>
    internal abstract bool IsOf(MentionRow other);

    /// <summary>Whether it is about the same one and looks the same.</summary>
    internal virtual bool IsSame(MentionRow other) =>
        IsOf(other) && (Before, Match, After, Detail) == (other.Before, other.Match, other.After, other.Detail);
}

/// <summary>A person. <see cref="MentionRow.Detail"/> is why they are offered, or their sign-in name when another row has the same name.</summary>
public sealed class MentionPersonRow(MentionMatch match, string detail) : MentionRow(match.Person.Name, match.MatchStart, match.MatchLength, detail)
{
    public MentionPerson Person { get; } = match.Person;

    public override string Written => "@" + Person.Name;

    internal override bool IsOf(MentionRow other) => other is MentionPersonRow { Person.Id: var id } && id == Person.Id;
}

/// <summary>A work item or pull request. <see cref="MentionRow.Detail"/> is who opened a pull request.</summary>
public sealed class MentionItemRow(MentionItemMatch match) : MentionRow(match.Item.Shown.Title, match.MatchStart, match.MatchLength, match.Item.Label ?? string.Empty)
{
    public MarkdownMention Item { get; } = match.Item.Shown;

    public override string Written => Item.Written;

    internal override bool IsOf(MentionRow other) => other is MentionItemRow { Item: var item } && (item.Kind, item.Id) == (Item.Kind, Item.Id);

    internal override bool IsSame(MentionRow other) => base.IsSame(other) && other is MentionItemRow { Item: var item } && item == Item;
}

/// <summary>What was chosen for the mark at <see cref="At"/>, and how much of the text it replaces.</summary>
/// <param name="At">Where the mark is.</param>
/// <param name="Length">How much is replaced.</param>
/// <param name="Shown">What stands there then.</param>
/// <param name="Person">The person it names; null for a work item or pull request, which its number says.</param>
public sealed record MentionChoice(int At, int Length, string Shown, MentionPerson? Person);

/// <summary>
/// The list while a mark is typed: people for <c>@</c>, and work items for <c>#</c> and pull requests for <c>!</c> when the
/// lookup has them. When it opens, what it shows and which row is chosen. It opens as the text is typed, closes when
/// nothing matches, and stays closed for a mark it was closed on. The people are asked for the first time it would open, and
/// again at a later <c>@</c> when something was missing;
/// work items are searched for only by <see cref="SearchAsync"/>. No Avalonia types.
/// </summary>
public sealed partial class MentionSuggestions : ObservableObject
{
    /// <summary>The most work items or pull requests listed of those the app holds; more letters find the rest.</summary>
    public const int MostHeld = 50;

    private readonly MentionDraft _draft;
    private readonly MentionLookup _lookup;

    // What each source gave; null while it has not answered.
    private readonly MentionSourceResult?[] _groups;
    private readonly string _marks;
    private Task? _loading;
    private Task _asking = Task.CompletedTask;

    // The words that are being searched for, and what the last search found.
    private string? _searching;
    private (string Words, MentionSearch Answer)? _answer;
    private bool _saysOnly;
    private MentionTrigger? _trigger;

    // What the rows were last shown for.
    private MentionTrigger? _shown;
    private int? _dismissed;

    public MentionSuggestions(MentionDraft draft, MentionLookup lookup)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        _groups = new MentionSourceResult?[lookup.Sources.Count];
        _marks = lookup.Items is null ? "@" : MentionSyntax.AllMarks;
        _draft.Edited += OnEdited;
    }

    /// <summary>The rows, best first; empty while the list is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(SelectedIndex), nameof(TakesEnter))]
    public partial IReadOnlyList<MentionRow> Rows { get; private set; } = [];

    /// <summary>A line about a group that could not be read, or about a search; or null.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>The words that all work items can be searched for, or are being; null when that is not offered.</summary>
    [ObservableProperty]
    public partial string? SearchFor { get; private set; }

    /// <summary><see cref="SearchFor"/> is being searched for.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    /// <summary>The keys are on the row that searches. Only <see cref="Move"/> brings them there: a letter typed never does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakesEnter))]
    public partial bool IsSearchSelected { get; private set; }

    public bool IsOpen => Rows.Count > 0;

    /// <summary>There is something to show: rows, a search that is offered, or only what <see cref="Note"/> says.</summary>
    public bool IsShown => _trigger is not null && (IsOpen || SearchFor is not null || _saysOnly);

    /// <summary>Enter chooses: a row or the search is selected. Else it is a new line of the text, as after <c>#410</c> when only 4101 is held.</summary>
    public bool TakesEnter => SelectedIndex >= 0 || IsSearchSelected;

    public int SelectedIndex
    {
        get
        {
            for (var i = 0; i < Rows.Count; i++)
            {
                if (Rows[i].IsSelected)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    /// <summary>Where the mark the list is for stands, or -1.</summary>
    public int At => _trigger?.At ?? -1;

    /// <summary>Completes when the groups asked for have answered, and the search when one runs.</summary>
    public Task WhenLoadedAsync() => Task.WhenAll(_loading ?? Task.CompletedTask, _asking);

    /// <summary>
    /// The text or the caret moved. <paramref name="typed"/>: the text was changed by the user, which may open the list;
    /// moving the caret only updates or closes an open one.
    /// </summary>
    public void Update(int caret, bool typed)
    {
        var trigger = MentionSyntax.Find(_draft.Text, caret, _marks);
        if (trigger is { } found && _draft.Ranges.Any(r => r.Start <= found.At && found.At < r.End))
        {
            trigger = null;
        }

        // A list that is waiting for its people counts as open: the caret follows the text a moment later.
        if (trigger is not { } now || now.At == _dismissed || (!typed && _trigger is null))
        {
            Close();
            return;
        }

        var isNew = _trigger?.At != now.At;
        _trigger = now;
        if (now.Kind is null && (_loading is null || (isNew && now.Query.Length == 0 && _loading.IsCompleted && _groups.Any(g => g is not MentionPeopleRead))))
        {
            _loading = LoadAsync();
        }

        Show();
    }

    /// <summary>Moves the keys by <paramref name="delta"/> rows; the search is the last one. False when there is no row to be on, or none is selected and it goes up.</summary>
    public bool Move(int delta)
    {
        var last = SearchFor is null ? Rows.Count - 1 : Rows.Count;
        var to = (IsSearchSelected ? Rows.Count : SelectedIndex) + delta;
        if (last < 0 || (to < 0 && SelectedIndex < 0))
        {
            return false;
        }

        to = Math.Clamp(to, 0, last);
        Select(to);
        IsSearchSelected = to == Rows.Count;
        return true;
    }

    public void Select(int index)
    {
        IsSearchSelected = false;
        for (var i = 0; i < Rows.Count; i++)
        {
            Rows[i].IsSelected = i == index;
        }

        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(TakesEnter));
    }

    /// <summary>Selects the row of a person's name, <c>#4101</c> or <c>!4821</c>; false when there is none.</summary>
    public bool Select(string name)
    {
        var index = Rows.ToList().FindIndex(r => string.Equals(r.Written.TrimStart('@'), name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        Select(index);
        return true;
    }

    /// <summary>What the chosen row puts in the text, and in place of what; closes the list. Null while it is closed.</summary>
    public MentionChoice? Accept()
    {
        if (_trigger is not { } trigger || SelectedIndex is not (>= 0 and var index))
        {
            return null;
        }

        var row = Rows[index];
        var choice = new MentionChoice(trigger.At, WordEnd(trigger, row.Written) - trigger.At, row.Written, (row as MentionPersonRow)?.Person);
        Close();
        return choice;
    }

    /// <summary>The same for a row of the list that was tapped; null when the list has it no more.</summary>
    public MentionChoice? Accept(MentionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].IsOf(row))
            {
                Select(i);
                return Accept();
            }
        }

        return null;
    }

    /// <summary>
    /// Searches all work items for <see cref="SearchFor"/>, because the person chose to. What is found is listed with what is
    /// held, for as long as the list is about it.
    /// </summary>
    public Task SearchAsync() =>
        _lookup.Items is { } items && SearchFor is { } words && !IsSearching ? _asking = SearchAsync(items, words) : Task.CompletedTask;

    private async Task SearchAsync(IMentionItems items, string words)
    {
        _searching = words;
        Show();
        var answer = await items.SearchAsync(words);

        // Another was begun meanwhile: this one is not asked for any more.
        if (_searching == words)
        {
            _searching = null;
            _answer = (words, answer);
            Show(isLater: true);
        }
    }

    /// <summary>Closes the list and keeps it closed for this mark.</summary>
    public void Dismiss()
    {
        _dismissed = _trigger?.At ?? _dismissed;
        Close();
    }

    public void Close()
    {
        var wasShown = IsShown;
        (_trigger, _shown) = (null, null);
        _saysOnly = false;
        (SearchFor, IsSearching, IsSearchSelected) = (null, false, false);
        if (IsOpen)
        {
            Rows = [];
        }

        if (wasShown)
        {
            OnPropertyChanged(nameof(IsShown));
        }
    }

    // What comes later than the letter that was typed goes under the rows that are there: one that a finger is on its way to stays.
    private void Show(bool isLater = false)
    {
        if (_trigger is not { } trigger)
        {
            return;
        }

        if (trigger.Kind is { } kind)
        {
            ShowItems(kind, trigger.Query, isLater);
            return;
        }

        var found = MentionFilter.Filter(_groups.Select(g => g?.People ?? []), trigger.Query, _lookup.Me);
        var shared = found.GroupBy(m => m.Person.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Note = PeopleNote;
        (SearchFor, IsSearching, IsSearchSelected) = (null, false, false);

        // Alone it says why nobody is offered, and gives way as soon as a name is typed.
        _saysOnly = Note is not null && trigger.Query.Length == 0;
        ShowRows([.. found.Select(m => new MentionPersonRow(m, Detail(m.Person, shared)))], isLater);
    }

    private string? PeopleNote => _groups.OfType<MentionPeopleMissing>().Select(g => g.Note).LastOrDefault(n => n is not null);

    private void ShowItems(MentionKind kind, string query, bool isLater)
    {
        var answer = kind == MentionKind.WorkItem ? _answer : null;
        var found = answer?.Answer is MentionItemsFound given ? given.Items : [];
        var matches = MentionItemFilter.Filter(_lookup.Items!.Held(kind).Concat(found), query).Take(MostHeld).ToList();
        var words = SearchText.Searched(query);
        var hadMatches = matches.Count > 0;
        var isSearching = _searching is { } running && running == words;

        // A search that failed can be tried again: its row stays, over why it failed.
        var isAnswered = false;
        Note = null;
        if (answer is { } last && last.Words == words && words.Length > 0)
        {
            (isAnswered, Note) = last.Answer switch
            {
                MentionItemsFound { Items.Count: 0 } when hadMatches => (true, "No other work items found."),
                MentionItemsFound { Note: var note } => (true, note),
                MentionSearchFailed { Why: var why } => (false, isSearching ? null : why),
            };

            // It may have been found by more than its title.
            matches.AddRange(found.Where(i => !matches.Exists(m => m.Item.Shown.Id == i.Shown.Id)).Select(i => new MentionItemMatch(i)));
        }

        // A number is left as it is typed; and after a space that ends every match, the sentence goes on.
        var isOffered = kind == MentionKind.WorkItem && !isAnswered && words.Length > 0 && !words.All(char.IsAsciiDigit)
            && (matches.Count > 0 || !query.Any(char.IsWhiteSpace));
        _saysOnly = Note is not null;

        // The keys stay on the search while it is about the same words, and go on to what it found.
        var wasOnSearch = IsSearchSelected && SearchFor == words;
        (SearchFor, IsSearching, IsSearchSelected) = (isOffered ? words : null, isOffered && isSearching, isOffered && wasOnSearch);
        ShowRows([.. matches.Select(m => new MentionItemRow(m))], isLater, wasOnSearch && !isOffered);
    }

    private void ShowRows(List<MentionRow> all, bool isLater, bool toFound = false)
    {
        var rows = all.Take(_lookup.MostRows ?? int.MaxValue).ToList();
        if (isLater)
        {
            // As it stands there, also when another group has the person too; not when a second one of that name came.
            var stay = Rows.Where(r => all.Exists(n => n.IsOf(r))).Select(r => all.Find(n => n.IsOf(r) && all.Exists(o => !o.IsOf(n) && o.Written == n.Written)) ?? r).ToList();
            rows = [.. stay, .. rows.Where(n => !stay.Exists(n.IsOf))];

            // Only the signed-in user goes on being the last: nobody is on the way to their own name.
            rows = [.. rows.OrderBy(r => r is MentionPersonRow { Person.Id: var id } && id == _lookup.Me)];
        }

        // A row that says the same is the same: the view need not draw it again.
        rows = [.. rows.Select(n => Rows.FirstOrDefault(n.IsSame) ?? n)];
        // A mark alone or a number is only a beginning: until it is a number that is held, Enter is not to make another of it.
        // What the keys chose then stays for as long as nothing is typed.
        var isNumber = _trigger is { Kind: not null } typed && typed.Query.Trim().All(char.IsAsciiDigit);
        var first = isNumber ? rows.FindIndex(r => r.Written.AsSpan(1).SequenceEqual(_trigger!.Value.Query)) : 0;
        var keep = (isNumber ? _shown == _trigger && SelectedIndex >= 0 : SelectedIndex > 0) ? Rows[SelectedIndex] : null;
        var selected = IsSearchSelected ? -1
            : keep is not null && rows.FindIndex(r => r.IsOf(keep)) is >= 0 and var kept ? kept
            : toFound ? Math.Max(rows.FindIndex(r => !Rows.Any(r.IsOf)), 0)
            : first;
        _shown = _trigger;
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].IsSelected = i == selected;
        }

        Rows = rows;
        OnPropertyChanged(nameof(IsShown));
    }

    private string Detail(MentionPerson person, HashSet<string> shared) =>
        shared.Contains(person.Name) && !person.Person.IsGroup && _lookup.SignInName?.Invoke(person.Id) is { } signIn
            ? signIn
            : person.Label;

    // With the caret inside the word, the choice replaces all of it, not only what is before the caret. After a space the next
    // word is another one: only a name that stands there whole is replaced.
    private int WordEnd(MentionTrigger trigger, string shown)
    {
        var text = _draft.Text;
        var end = trigger.At + trigger.Query.Length + 1;
        if (trigger.Query.Length == 0)
        {
            return end;
        }

        while (end < text.Length && !char.IsWhiteSpace(trigger.Query[^1])
            && (char.IsLetterOrDigit(text[end])
                || (text[end] is '-' or '\'' && shown.Contains(text[end], StringComparison.Ordinal)
                    && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]))))
        {
            end++;
        }

        var after = trigger.At + shown.Length;
        return text.AsSpan(trigger.At).StartsWith(shown, StringComparison.OrdinalIgnoreCase) && (after == text.Length || !char.IsLetterOrDigit(text[after]))
            ? Math.Max(end, after)
            : end;
    }

    // Those that gave all they have are not asked again.
    private Task LoadAsync() => Task.WhenAll(_lookup.Sources.Select((source, i) => _groups[i] is MentionPeopleRead ? Task.CompletedTask : LoadAsync(source, i)));

    private async Task LoadAsync(IMentionSource source, int group)
    {
        try
        {
            _groups[group] = await source.LoadAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A source says what failed itself; one that throws only leaves its group as it was.
            _groups[group] ??= new MentionPeopleMissing([], null);
            return;
        }

        if (_trigger is null)
        {
            Note = PeopleNote;
        }

        Show(isLater: true);
    }

    // The mark a list was closed on moves with the text before it, and is forgotten once it is edited away.
    private void OnEdited(int start, int removed, int inserted)
    {
        if (_dismissed is not { } at)
        {
            return;
        }

        if (at >= start + removed)
        {
            _dismissed = at + inserted - removed;
        }
        else if (at >= start)
        {
            _dismissed = null;
        }
    }
}
