using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>One row of the list: the person, with their name split round the part that matches.</summary>
public sealed partial class MentionRow(MentionMatch match, string detail) : ObservableObject
{
    /// <summary>Why they are offered, or their sign-in name when another row has the same name.</summary>
    public string Detail { get; } = detail;

    public MentionPerson Person { get; } = match.Person;

    public string Before { get; } = match.Person.Name[..match.MatchStart];

    public string Match { get; } = match.Person.Name.Substring(match.MatchStart, match.MatchLength);

    public string After { get; } = match.Person.Name[(match.MatchStart + match.MatchLength)..];

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>The person chosen for the <c>@</c> at <see cref="At"/>, and how much of the text they replace.</summary>
public sealed record MentionChoice(int At, int Length, MentionPerson Person);

/// <summary>
/// The list of people while an <c>@</c> is typed: when it opens, what it shows and which row is chosen. It opens as the
/// text is typed, closes when nothing matches, and stays closed for an <c>@</c> it was closed on. The people are asked
/// for the first time it would open. No Avalonia types.
/// </summary>
public sealed partial class MentionSuggestions : ObservableObject
{
    private readonly MentionDraft _draft;
    private readonly MentionLookup _lookup;
    private readonly IReadOnlyList<MentionPerson>[] _groups;
    private Task? _loading;
    private MentionTrigger? _trigger;
    private int? _dismissed;

    public MentionSuggestions(MentionDraft draft, MentionLookup lookup)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        _groups = [.. lookup.Sources.Select(_ => (IReadOnlyList<MentionPerson>)[])];
        _draft.Edited += OnEdited;
    }

    /// <summary>The rows, best first; empty while the list is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(SelectedIndex))]
    public partial IReadOnlyList<MentionRow> Rows { get; private set; } = [];

    /// <summary>A line about a group that could not be read, or null.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    public bool IsOpen => Rows.Count > 0;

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

    /// <summary>Where the <c>@</c> the list is for stands, or -1.</summary>
    public int At => _trigger?.At ?? -1;

    /// <summary>Completes when the groups asked for have answered.</summary>
    public Task WhenLoadedAsync() => _loading ?? Task.CompletedTask;

    /// <summary>
    /// The text or the caret moved. <paramref name="typed"/>: the text was changed by the user, which may open the list;
    /// moving the caret only updates or closes an open one.
    /// </summary>
    public void Update(int caret, bool typed)
    {
        var trigger = MentionSyntax.Find(_draft.Text, caret);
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
        _loading ??= LoadAllAsync();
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

    /// <summary>The chosen row's person and what to replace; closes the list. Null while it is closed.</summary>
    public MentionChoice? Accept()
    {
        if (_trigger is not { } trigger || SelectedIndex is not (>= 0 and var index))
        {
            return null;
        }

        var person = Rows[index].Person;
        var choice = new MentionChoice(trigger.At, WordEnd(trigger, person.Name) - trigger.At, person);
        Close();
        return choice;
    }

    /// <summary>Closes the list and keeps it closed for this <c>@</c>.</summary>
    public void Dismiss()
    {
        _dismissed = _trigger?.At ?? _dismissed;
        Close();
    }

    public void Close()
    {
        _trigger = null;
        if (IsOpen)
        {
            Rows = [];
        }
    }

    private void Show()
    {
        if (_trigger is not { } trigger)
        {
            return;
        }

        var keep = SelectedIndex > 0 ? Rows[SelectedIndex].Person.Id : (Guid?)null;
        var found = MentionFilter.Filter(_groups, trigger.Query, _lookup.Me);
        var shared = found.GroupBy(m => m.Person.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = found.Select(m => new MentionRow(m, Detail(m.Person, shared))).ToList();
        if (rows.Count > 0)
        {
            var selected = keep is { } id ? rows.FindIndex(r => r.Person.Id == id) : 0;
            rows[Math.Max(selected, 0)].IsSelected = true;
        }

        Rows = rows;
    }

    private string Detail(MentionPerson person, HashSet<string> shared) =>
        shared.Contains(person.Name) && !person.Person.IsGroup && _lookup.SignInName?.Invoke(person.Id) is { } signIn
            ? signIn
            : person.Label;

    // With the caret inside the word, the choice replaces all of it, not only what is before the caret.
    private int WordEnd(MentionTrigger trigger, string name)
    {
        var text = _draft.Text;
        var end = trigger.At + trigger.Query.Length + 1;
        if (trigger.Query.Length == 0)
        {
            return end;
        }

        while (end < text.Length
            && (char.IsLetterOrDigit(text[end])
                || (text[end] is '-' or '\'' && name.Contains(text[end], StringComparison.Ordinal)
                    && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]))))
        {
            end++;
        }

        var shown = "@" + name;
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
        Note = result.Note ?? Note;
        Show();
    }

    // The @ a list was closed on moves with the text before it, and is forgotten once it is edited away.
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
