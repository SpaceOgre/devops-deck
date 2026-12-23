using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The matching word, the find box and the marks beside the scroll bar of one diff (<see cref="FileDiffViewModel.Find"/>).
/// It works on the diff's layout and moves its cursor; the diff tells it when the layout or the threads changed
/// (<see cref="RefreshMatches"/>, then <see cref="UpdateMarks"/>).
/// </summary>
public sealed partial class DiffFind : ObservableObject
{
    private readonly FileDiffViewModel _diff;
    private int _currentWord = -1;
    private (FileDiff? Diff, DiffMode Mode) _matchedOn;

    // The whole file laid out (every region open) for the matches' order, kept per file and mode (not built per keystroke).
    private DiffLayout? _whole;

    // While the find box's text is typed: where the search began (each keystroke searches from there, Backspace too), and
    // the one region opened only to show the place typed to; it closes again on the next keystroke and stays open once
    // the user settles on that place (Enter, F3, Esc).
    private DiffPosition? _typedFrom;
    private int? _passingGap;

    // The caret's place on a line (a click, a word picked): next and previous count from its column on that line.
    private (DiffPosition Line, DiffSide? Side, int Column)? _caret;

    // The marks are built once per change: held while one runs (a keystroke searches, relayouts and moves), built at its end.
    private int _marksHeld;
    private bool _marksStale;

    internal DiffFind(FileDiffViewModel diff) => _diff = diff;

    /// <summary>Raised when a found place or a matching word's place was gone to: the view scrolls it into view, sideways too.</summary>
    public event EventHandler<DiffMatchTarget>? MatchScrollRequested;

    /// <summary>Raised when the find box opens (Ctrl+F, F3, the palette): the view puts the keyboard in it.</summary>
    public event EventHandler? FindFocusRequested;

    /// <summary>Raised when the find box closes (Esc): the view gives the keyboard back to the diff.</summary>
    public event EventHandler? FindClosed;

    /// <summary>
    /// The matching word (a click in an identifier, a double click, a selection of one): its places in the whole file,
    /// both sides, outlined; none for whitespace, punctuation or a selection over more.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchWord))]
    public partial DiffMatches WordMatches { get; private set; } = DiffMatches.None;

    /// <summary>The word highlighted, or null.</summary>
    public string? MatchWord => WordMatches.Query;

    /// <summary>The matching word's place gone to last with Ctrl+Shift+Down / Up (tests), or -1.</summary>
    public int CurrentWord => _currentWord;

    /// <summary>The marks beside the scroll bar: changes, threads, the matching word's and the find box's places.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DiffMark> Marks { get; private set; } = [];

    /// <summary>Whether the find box shows (Ctrl+F; Esc closes it).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFindButton))]
    public partial bool IsFindOpen { get; private set; }

    /// <summary>What the find box searches for; typing searches as it goes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FindCountText))]
    public partial string? FindText { get; set; }

    /// <summary>Whether case counts in the find box (off by default).</summary>
    [ObservableProperty]
    public partial bool FindMatchCase { get; set; }

    /// <summary>The find box's places in the whole file, both sides, also in collapsed regions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FindCountText))]
    public partial DiffMatches FindMatches { get; private set; } = DiffMatches.None;

    /// <summary>The current place's index in <see cref="FindMatches"/>, or -1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FindCountText))]
    public partial int CurrentFind { get; private set; } = -1;

    /// <summary>The count beside the find box: <c>3 of 12</c>, <c>No matches</c>.</summary>
    public string FindCountText => TextSearch.CountText(CurrentFind, FindMatches.Count, !string.IsNullOrEmpty(FindText));

    /// <summary>
    /// The word under the caret or selected in the diff, with where the caret is (the view's <c>WordCommand</c>): next and
    /// previous go from there, so a second place on the same line comes next. A null word clears it.
    /// </summary>
    [RelayCommand]
    public void PickWordAt(Shared.Design.Controls.DiffWordPick pick)
    {
        _caret = _diff.Layout is { } layout && pick.Row >= 0 && pick.Row < layout.Rows.Count && PositionOf(layout, pick.Row, pick.Side) is { } line
            ? (line, _diff.Mode == DiffMode.SideBySide ? pick.Side : null, pick.Column)
            : null;
        _currentWord = -1;
        PickWord(pick.Word);
    }

    /// <summary>Highlights a word's places (null or not a word: none).</summary>
    public void PickWord(string? word)
    {
        var valid = WordMatch.WordOf(word);
        if (valid == WordMatches.Query)
        {
            return;
        }

        WordMatches = valid is not null && _diff.Loaded?.Diff is { } file ? DiffMatches.OfWord(file, _diff.Mode, valid, WholeLayout(file)) : DiffMatches.None;
        _currentWord = -1;
        UpdateMarks();
    }

    /// <summary>Clears the matching word (Esc); false when none is highlighted.</summary>
    public bool ClearWord()
    {
        if (WordMatches.Query is null)
        {
            return false;
        }

        WordMatches = DiffMatches.None;
        _currentWord = -1;
        UpdateMarks();
        return true;
    }

    /// <summary>Goes to the matching word's next (or previous) place, round (Ctrl+Shift+Down, Ctrl+Shift+Up); false without one.</summary>
    public bool MoveWord(int delta)
    {
        if (Step(WordMatches, _currentWord, delta) is not { } next)
        {
            return false;
        }

        using var hold = HoldMarks();
        _currentWord = next;
        GoToMatch(WordMatches.All[next], passing: false);
        return true;
    }

    /// <summary>
    /// Opens the find box (Ctrl+F) with the text selected on one line, else the matching word, else what it had, and
    /// asks the view to put the keyboard in it.
    /// </summary>
    public void OpenFind()
    {
        using var hold = HoldMarks();
        _typedFrom = null;
        var prefill = DiffSelectionText.OneLine(_diff.Layout, _diff.SelectedRange) ?? MatchWord;
        IsFindOpen = true;
        if (prefill is not null && prefill != FindText)
        {
            FindText = prefill;
        }
        else
        {
            Search(goTo: true);
        }

        FindFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The header's Find button (shown while the box is closed).</summary>
    [RelayCommand]
    public void OpenFindFromButton() => OpenFind();

    /// <summary>Whether the header shows Find (a diff is shown and the box is closed).</summary>
    public bool ShowsFindButton => _diff.IsShown && !IsFindOpen;

    /// <summary>Closes the find box and clears its places (Esc); the view gives the keyboard back to the diff.</summary>
    [RelayCommand]
    public void CloseFind()
    {
        if (!IsFindOpen)
        {
            return;
        }

        // Closed on a place: its region stays open (the user settled on it).
        _passingGap = null;
        _typedFrom = null;
        IsFindOpen = false;
        FindMatches = DiffMatches.None;
        CurrentFind = -1;
        UpdateMarks();
        FindClosed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Goes to the next (or previous) found place, round, opening its region (Enter, F3; Shift+Enter, Shift+F3); opens the box when it is closed.</summary>
    public bool MoveFind(int delta)
    {
        if (!IsFindOpen)
        {
            OpenFind();
            return true;
        }

        using var hold = HoldMarks();

        // Settled: the place typed to is left (its region closes) for the next one, whose region stays open.
        ClosePassingGap();
        _typedFrom = null;
        if (Step(FindMatches, CurrentFind, delta) is not { } next)
        {
            return false;
        }

        CurrentFind = next;
        GoToMatch(FindMatches.All[next], passing: false);
        UpdateMarks();
        return true;
    }

    /// <summary>A mark beside the scroll bar clicked: its line, its collapsed region opened, the cursor on it.</summary>
    [RelayCommand]
    public void GoToMark(DiffMark mark)
    {
        using var hold = HoldMarks();
        if (mark.Kind == DiffMarkKind.Thread && mark.Row < 0)
        {
            // The threads above the first row (the file's, an earlier version's): their block.
            _diff.ScrollToThread(-1);
            return;
        }

        if (mark.At is { } at && _diff.GoToLine(at.Side, at.Line) && _diff.Layout is { } layout)
        {
            _diff.ScrollTo(layout.RowOf(at));
        }
        else if (_diff.Layout is { } shown && mark.Row >= 0 && mark.Row < shown.Rows.Count)
        {
            _diff.SetCursor(mark.Row, null);
            _diff.ScrollTo(mark.Row);
        }
    }

    partial void OnFindTextChanged(string? value) => Search(goTo: true);

    partial void OnFindMatchCaseChanged(bool value) => Search(goTo: true);

    // The index after (or before) the current one, round; from none, the first place after the cursor (or the last before),
    // by line and column: a second place on the caret's line comes next, and the places hidden in the region the cursor is
    // on come before the lines under it.
    private int? Step(DiffMatches matches, int current, int delta)
    {
        if (matches.Count == 0 || _diff.Layout is not { } layout)
        {
            return null;
        }

        if (current >= 0 && current < matches.Count)
        {
            return ((current + delta) % matches.Count + matches.Count) % matches.Count;
        }

        var from = Math.Max(0, _diff.CursorRow);
        var onGap = from < layout.Rows.Count && layout.Rows[from].Kind == DiffRowKind.Gap;
        var caret = _caret is { } c && layout.RowOf(c.Line) == from ? (c.Side, c.Column) : ((DiffSide? Side, int Column)?)null;
        if (delta >= 0)
        {
            for (var i = 0; i < matches.Count; i++)
            {
                if (Against(layout, matches.All[i], from, onGap, caret) > 0)
                {
                    return i;
                }
            }

            return 0;
        }

        for (var i = matches.Count - 1; i >= 0; i--)
        {
            if (Against(layout, matches.All[i], from, onGap, caret) < 0)
            {
                return i;
            }
        }

        return matches.Count - 1;
    }

    // Where a place is against the cursor: below 0 before it, above 0 after it, 0 at it (the place the caret is in, or a
    // place on the cursor's line without a caret there). Hidden in the region the cursor is on: after it.
    internal static int Against(DiffLayout layout, DiffMatch match, int cursorRow, bool onGap, (DiffSide? Side, int Column)? caret)
    {
        var row = layout.RowOf(match.Position);
        if (row != cursorRow)
        {
            return row.CompareTo(cursorRow);
        }

        if (onGap)
        {
            return 1;
        }

        if (caret is not { } c)
        {
            return 0;
        }

        // Side by side the left side's places come before the right's on a row.
        if (layout.Mode == DiffMode.SideBySide && c.Side is { } side && match.Side != side && layout.Rows[row].Kind != DiffRowKind.Context)
        {
            return match.Side == DiffSide.Right ? 1 : -1;
        }

        return match.Start > c.Column ? 1 : match.Start + match.Length < c.Column ? -1 : 0;
    }

    // Puts the cursor on a place's line (opening its region, only in passing while typing) and asks the view to show its
    // characters.
    private void GoToMatch(DiffMatch match, bool passing)
    {
        if (!_diff.GoToLine(match.Side, match.Line + 1, passing) || _diff.Layout is not { } layout)
        {
            return;
        }

        MatchScrollRequested?.Invoke(this, new DiffMatchTarget(layout.RowOf(match.Position), _diff.Mode == DiffMode.SideBySide ? match.Side : null, match.Start, match.Length));
    }

    // The find box's places for its text, searched as it is typed: from where the typing began (not from the last place
    // typed to, so Backspace goes back), the first one current and shown, its region opened only in passing. One marks
    // update per keystroke.
    private void Search(bool goTo)
    {
        using var hold = HoldMarks();
        ClosePassingGap();
        _typedFrom ??= _diff.CursorAt;
        FindMatches = IsFindOpen && _diff.Loaded?.Diff is { } file ? DiffMatches.OfText(file, _diff.Mode, FindText, FindMatchCase, WholeLayout(file)) : DiffMatches.None;
        var from = _diff.Layout is { } shown ? _typedFrom is { } at ? shown.RowOf(at) : _diff.CursorRow : -1;
        CurrentFind = FindMatches.Count == 0 || _diff.Layout is not { } layout ? -1 : FindMatches.FirstFrom(layout, Math.Max(0, from));
        if (goTo && CurrentFind >= 0)
        {
            GoToMatch(FindMatches.All[CurrentFind], passing: true);
        }
        else if (goTo && _typedFrom is { } back && _diff.Layout is { } again && again.RowOf(back) is var row and >= 0 && row != _diff.CursorRow)
        {
            // Nothing found: the cursor goes back to where the typing began.
            _diff.SetCursor(row, _diff.CursorSide);
            _diff.ShowCursor(row);
        }

        UpdateMarks();
    }

    // The region opened only to show the place typed to closes again (the next keystroke goes elsewhere, or Enter moves on).
    private void ClosePassingGap()
    {
        if (_passingGap is not { } key)
        {
            return;
        }

        _passingGap = null;
        _diff.CloseGap(key);
    }

    private DiffLayout WholeLayout(FileDiff file)
    {
        if (_whole is not { } whole || !ReferenceEquals(whole.Diff, file) || whole.Mode != _diff.Mode)
        {
            _whole = whole = DiffLayout.Build(file, _diff.Mode, openAll: true);
        }

        return whole;
    }

    private static DiffPosition? PositionOf(DiffLayout layout, int row, DiffSide? side)
    {
        var (left, right) = layout.PositionsOf(row);
        return side == DiffSide.Left ? left ?? right : right ?? left;
    }

    // Another file or mode: the word and the find box's text searched again (the places' order follows the mode).
    public void RefreshMatches()
    {
        var key = (_diff.Loaded?.Diff, _diff.Mode);
        if (key == _matchedOn)
        {
            return;
        }

        _matchedOn = key;
        if (_diff.Loaded?.Diff is not { } file)
        {
            WordMatches = DiffMatches.None;
            FindMatches = DiffMatches.None;
            CurrentFind = -1;
            return;
        }

        WordMatches = WordMatches.Query is { } word ? DiffMatches.OfWord(file, _diff.Mode, word, WholeLayout(file)) : DiffMatches.None;
        _currentWord = -1;
        if (IsFindOpen)
        {
            FindMatches = DiffMatches.OfText(file, _diff.Mode, FindText, FindMatchCase, WholeLayout(file));
            CurrentFind = -1;
        }
    }

    public void UpdateMarks()
    {
        if (_marksHeld > 0)
        {
            _marksStale = true;
            return;
        }

        _marksStale = false;
        MarksBuilt++;
        Marks = _diff.Layout is { } layout ? DiffMarks.Of(layout, _diff.Threads.Marks(), WordMatches, FindMatches, CurrentFind) : [];
        OnPropertyChanged(nameof(MarksToolTip));
    }

    /// <summary>How many times the marks were built (tests: once per keystroke).</summary>
    internal int MarksBuilt { get; private set; }

    private MarksHold HoldMarks()
    {
        _marksHeld++;
        return new MarksHold(this);
    }

    private void ReleaseMarks()
    {
        if (--_marksHeld == 0 && _marksStale)
        {
            UpdateMarks();
        }
    }

    private readonly struct MarksHold(DiffFind owner) : IDisposable
    {
        public void Dispose() => owner.ReleaseMarks();
    }

    /// <summary>
    /// The marks strip's tooltip: what its lanes are, and the matching word's count (<c>10000+</c> past the cap, whose
    /// places past it are neither marked nor reached).
    /// </summary>
    public string MarksToolTip
    {
        get
        {
            const string lanes = "The whole file: changes, comment threads, the highlighted word and found places (a click goes there)";
            if (WordMatches.Query is not { } word)
            {
                return lanes;
            }

            var count = WordMatches.Count.ToString(CultureInfo.InvariantCulture);
            return WordMatches.IsCapped
                ? $"{lanes}. \"{word}\": {count}+ places; only the first {count} are marked and reached"
                : $"{lanes}. \"{word}\": {count} {(WordMatches.Count == 1 ? "place" : "places")}";
        }
    }

    /// <summary>Another file: the word, the caret and what the typing remembers go; the find box stays as it is.</summary>
    internal void Reset()
    {
        _passingGap = null;
        _typedFrom = null;
        _caret = null;
        WordMatches = DiffMatches.None;
        _currentWord = -1;
    }

    /// <summary>A line was clicked: next and previous count from it, not from a caret on it.</summary>
    internal void ForgetCaret() => _caret = null;

    /// <summary>The region <paramref name="key"/> was opened to show a line, only in passing while typing (null: to stay, or closed).</summary>
    internal void SetPassingGap(int? key) => _passingGap = key;

    /// <summary>A diff shows, or no longer.</summary>
    internal void ShownChanged() => OnPropertyChanged(nameof(ShowsFindButton));
}

/// <summary>Where a found place is: its row, its side (side by side; unified: null) and its characters.</summary>
public readonly record struct DiffMatchTarget(int Row, DiffSide? Side, int Start, int Length);
