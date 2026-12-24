using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>One row of the list: a person, or a work item or pull request, with the name or title split round the part that matches.</summary>
public sealed partial class MentionRow : ObservableObject
{
    public MentionRow(MentionMatch match, string detail)
        : this(match.Person.Name, match.MatchStart, match.MatchLength, detail) => Person = match.Person;

    public MentionRow(MentionItemMatch match)
        : this(match.Item.Shown.Title, match.MatchStart, match.MatchLength, match.Item.Label ?? string.Empty) => Item = match.Item;

    private MentionRow(string text, int start, int length, string detail) =>
        (Before, Match, After, Detail) = (text[..start], text.Substring(start, length), text[(start + length)..], detail);

    /// <summary>Why a person is offered, or their sign-in name when another row has the same name; who opened a pull request.</summary>
    public string Detail { get; }

    /// <summary>The person, or null.</summary>
    public MentionPerson? Person { get; }

    /// <summary>The work item or pull request, or null.</summary>
    public MentionItem? Item { get; }

    public string Before { get; }

    public string Match { get; }

    public string After { get; }

    /// <summary>What stands in the text when it is chosen: <c>@Robin Sample</c>, <c>#4101</c>.</summary>
    public string Written => Person is { } person ? "@" + person.Name : Item!.Shown.Written;

    /// <summary>Whether it is about the same one as <paramref name="other"/>, maybe with another name or title.</summary>
    internal bool IsOf(MentionRow other) => Person is { } person ? person.Id == other.Person?.Id : Item!.Shown.Written == other.Item?.Shown.Written;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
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
/// nothing matches, and stays closed for a mark it was closed on. The people are asked for the first time it would open;
/// work items are searched for only by <see cref="SearchAsync"/>. No Avalonia types.
/// </summary>
public sealed partial class MentionSuggestions : ObservableObject
{
    private readonly MentionDraft _draft;
    private readonly MentionLookup _lookup;
    private readonly IReadOnlyList<MentionPerson>[] _groups;
    private readonly string _marks;
    private Task? _loading;
    private string? _peopleNote;

    // The words that are being searched for, and what the last search found.
    private string? _searching;
    private (string Words, MentionItemsFound Found)? _found;
    private bool _saysOnly;
    private MentionTrigger? _trigger;
    private int? _dismissed;

    public MentionSuggestions(MentionDraft draft, MentionLookup lookup)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        _groups = [.. lookup.Sources.Select(_ => (IReadOnlyList<MentionPerson>)[])];
        _marks = lookup.Items is null ? "@" : MentionSyntax.AllMarks;
        _draft.Edited += OnEdited;
    }

    /// <summary>The rows, best first; empty while the list is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(SelectedIndex))]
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

    public bool IsOpen => Rows.Count > 0;

    /// <summary>There is something to show: rows, a search that is offered, or only what <see cref="Note"/> says.</summary>
    public bool IsShown => _trigger is not null && (IsOpen || SearchFor is not null || _saysOnly);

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

    /// <summary>Completes when the groups asked for have answered.</summary>
    public Task WhenLoadedAsync() => _loading ?? Task.CompletedTask;

    /// <summary>
    /// The text or the caret moved. <paramref name="typed"/>: the text was changed by the user, which may open the list;
    /// moving the caret only updates or closes an open one.
    /// </summary>
    public void Update(int caret, bool typed)
    {
        var trigger = MentionSyntax.Find(_draft.Text, caret, _marks);
        if (trigger is { } found && _draft.Ranges.Any(r => r.Start == found.At))
        {
            trigger = null;
        }

        // A list that is waiting for its people counts as open: the caret follows the text a moment later.
        if (trigger is not { } now || now.At == _dismissed || (!typed && _trigger is null))
        {
            Close();
            return;
        }

        _trigger = now;
        if (now.Kind is null)
        {
            _loading ??= LoadAllAsync();
        }

        Show();
    }

    public void Move(int delta)
    {
        var index = SelectedIndex;
        if (index >= 0)
        {
            Select(Math.Clamp(index + delta, 0, Rows.Count - 1));
        }
    }

    public void Select(int index)
    {
        for (var i = 0; i < Rows.Count; i++)
        {
            Rows[i].IsSelected = i == index;
        }

        OnPropertyChanged(nameof(SelectedIndex));
    }

    /// <summary>What the chosen row puts in the text, and in place of what; closes the list. Null while it is closed.</summary>
    public MentionChoice? Accept()
    {
        if (_trigger is not { } trigger || SelectedIndex is not (>= 0 and var index))
        {
            return null;
        }

        var row = Rows[index];
        var choice = new MentionChoice(trigger.At, WordEnd(trigger, row.Written) - trigger.At, row.Written, row.Person);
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
    public async Task SearchAsync()
    {
        if (_lookup.Items is not { } items || SearchFor is not { } words || IsSearching)
        {
            return;
        }

        _searching = words;
        Show();
        var found = await items.SearchAsync(words);

        // Another was begun meanwhile: this one is not asked for any more.
        if (_searching == words)
        {
            _searching = null;
            _found = (words, found);
            Show();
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
        _trigger = null;
        _saysOnly = false;
        (SearchFor, IsSearching) = (null, false);
        if (IsOpen)
        {
            Rows = [];
        }

        if (wasShown)
        {
            OnPropertyChanged(nameof(IsShown));
        }
    }

    private void Show()
    {
        if (_trigger is not { } trigger)
        {
            return;
        }

        if (trigger.Kind is { } kind)
        {
            ShowItems(kind, trigger.Query);
            return;
        }

        var found = MentionFilter.Filter(_groups, trigger.Query, _lookup.Me);
        var shared = found.GroupBy(m => m.Person.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Note = _peopleNote;
        (SearchFor, IsSearching) = (null, false);

        // Alone it says why nobody is offered, and gives way as soon as a name is typed.
        _saysOnly = Note is not null && trigger.Query.Length == 0;
        ShowRows([.. found.Take(_lookup.MostRows ?? int.MaxValue).Select(m => new MentionRow(m, Detail(m.Person, shared)))]);
    }

    private void ShowItems(MentionKind kind, string query)
    {
        var searched = kind == MentionKind.WorkItem ? _found : null;
        var matches = MentionItemFilter.Filter(_lookup.Items!.Held(kind).Concat(searched?.Found.Items ?? []), query)
            .Take(_lookup.MostRows ?? int.MaxValue)
            .ToList();
        var words = SearchText.Searched(query);
        var isAnswer = searched is { } last && last.Words == words && words.Length > 0;
        var hadMatches = matches.Count > 0;
        if (isAnswer)
        {
            // It may have been found by more than its title.
            matches.AddRange(searched!.Value.Found.Items.Where(i => !matches.Exists(m => m.Item.Shown.Id == i.Shown.Id)).Select(i => new MentionItemMatch(i)));
        }

        // A number is left as it is typed; and after a space that ends every match, the sentence goes on.
        var isOffered = kind == MentionKind.WorkItem && !isAnswer && words.Length > 0 && !words.All(char.IsAsciiDigit)
            && (matches.Count > 0 || !query.Any(char.IsWhiteSpace));
        Note = !isAnswer ? null
            : hadMatches && searched!.Value.Found is { Items.Count: 0, HasFailed: false } ? "No other work items found."
            : searched!.Value.Found.Note;
        _saysOnly = Note is not null;
        (SearchFor, IsSearching) = (isOffered ? words : null, isOffered && _searching == words);
        ShowRows([.. matches.Select(m => new MentionRow(m))]);
    }

    private void ShowRows(List<MentionRow> rows)
    {
        var keep = SelectedIndex > 0 ? Rows[SelectedIndex] : null;
        if (rows.Count > 0)
        {
            var selected = keep is null ? 0 : rows.FindIndex(r => r.IsOf(keep));
            rows[Math.Max(selected, 0)].IsSelected = true;
        }

        Rows = rows;
        OnPropertyChanged(nameof(IsShown));
    }

    private string Detail(MentionPerson person, HashSet<string> shared) =>
        shared.Contains(person.Name) && !person.Person.IsGroup && _lookup.SignInName?.Invoke(person.Id) is { } signIn
            ? signIn
            : person.Label;

    // With the caret inside the word, the choice replaces all of it, not only what is before the caret.
    private int WordEnd(MentionTrigger trigger, string shown)
    {
        var text = _draft.Text;
        var end = trigger.At + trigger.Query.Length + 1;
        if (trigger.Query.Length == 0)
        {
            return end;
        }

        while (end < text.Length
            && (char.IsLetterOrDigit(text[end])
                || (text[end] is '-' or '\'' && shown.Contains(text[end], StringComparison.Ordinal)
                    && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]))))
        {
            end++;
        }

        return text.AsSpan(trigger.At).StartsWith(shown, StringComparison.OrdinalIgnoreCase)
            ? Math.Max(end, trigger.At + shown.Length)
            : end;
    }

    private Task LoadAllAsync() => Task.WhenAll(_lookup.Sources.Select(LoadAsync));

    private async Task LoadAsync(IMentionSource source, int group)
    {
        MentionSourceResult result;
        try
        {
            result = await source.LoadAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A source says what failed itself; one that throws only leaves its group empty.
            return;
        }

        _groups[group] = result.People;
        _peopleNote = result.Note ?? _peopleNote;
        if (_trigger is null)
        {
            Note = _peopleNote;
        }

        Show();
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
