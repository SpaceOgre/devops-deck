using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Design.TextFind;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What the diff of a file needs from the pane that shows it: read a file, go to another, close, copy, open.</summary>
public interface IFileDiffHost
{
    /// <summary>Reads a file's diff (both sides, compared and coloured).</summary>
    Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken);

    /// <summary>A fresh diff was fetched and applied.</summary>
    void Fetched()
    {
    }

    /// <summary>Opens the file <paramref name="delta"/> places on in the Files tab's order; false at either end.</summary>
    bool MoveFile(int delta);

    /// <summary>Back to the file list (Esc, the back button).</summary>
    void CloseDiff();

    /// <summary>Copies the file's path (the action pipeline's toast says so).</summary>
    Task CopyPathAsync(ChangedFile file);

    /// <summary>Opens the file's diff on the pull request in the browser.</summary>
    Task OpenInBrowserAsync(ChangedFile file);

    /// <summary>Saves the mode chosen (per user, in settings).</summary>
    void SaveMode(DiffMode mode);

    /// <summary>Saves Whole file on or off (per user, in settings), for the next file and the other diff.</summary>
    void SaveWholeFile(bool wholeFile)
    {
    }

    /// <summary>Makes a thread the pull request's selected thread (one for the Comments tab and the diff).</summary>
    void SelectThread(ThreadRow thread);

    /// <summary>Starts Comment on line on the diff's <see cref="FileDiffViewModel.CommentAnchor"/> (the dialog, through the pipeline).</summary>
    void CommentOnLine();

    /// <summary>A file's diff is shown (read, or taken from what is kept): the host may now go to a thread in it.</summary>
    void Shown();

    /// <summary>Marks the file viewed, or not (the header's Viewed box, Shift+V).</summary>
    void ToggleViewed(ChangedFile file)
    {
    }

    /// <summary>Shows or hides the file tree beside the diff (the header's button, B).</summary>
    void ToggleFileTree()
    {
    }

    /// <summary>Opens the file in the editor from the linked folder, at the cursor's line (the header's button, Shift+O).</summary>
    Task OpenInEditorAsync(ChangedFile file) => Task.CompletedTask;

    /// <summary>Shows "Send to Claude" for the diff's selected lines.</summary>
    void SendSelectionToClaude(ChangedFile file)
    {
    }
}

/// <summary>
/// The diff of one changed file of the selected pull request, shown in place of the detail pane's tabs: the file's
/// header (what happened to it, its path, "3 of 9"), the notes, and the diff in the mode chosen (side by side only while
/// the pane is at least <see cref="SideBySideMinWidth"/> wide; narrower, unified with a note). Reads through one
/// <see cref="SelectionLoad"/> (another file stops the read before it) and keeps the last <see cref="MaxKept"/> files
/// read, so going back and forth costs nothing; another pull request starts afresh (<see cref="Forget"/>). Its links
/// for the key router are its changes: j/k (and F7, Shift+F7) go between them, Enter opens the file in the browser, Esc
/// goes back to the list of files. No Avalonia types.
/// <para>
/// Its threads (<see cref="SetThreads"/>: the pane's <see cref="ThreadRow"/>s, the same objects the Comments tab shows)
/// are placed by <see cref="DiffThreads"/> under their lines (<see cref="Annotations"/>, <see cref="Highlights"/>), and
/// their lines are kept out of gaps. A line cursor (<see cref="CursorRow"/>, j/k, a click, F7) is where N comments; it is
/// kept by line across reloads and mode switches.
/// </para>
/// </summary>
public sealed partial class FileDiffViewModel : ObservableObject, IPaneLinks, IDisposable
{
    /// <summary>Files read and kept per pull request (the most recently shown).</summary>
    public const int MaxKept = 5;

    /// <summary>The narrowest the pane may be for side by side.</summary>
    public const double SideBySideMinWidth = 760;

    private readonly IFileDiffHost _host;
    private readonly List<LoadedFileDiff> _kept = [];
    private readonly HashSet<int> _opened = [];

    // The thread controls were let go while the diff is closed (ReleaseThreads).
    private bool _released;
    private bool _openAll;
    public FileDiffViewModel(IFileDiffHost host, DiffMode mode)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        Find = new DiffFind(this);
        RequestedMode = mode;
        Load.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(Error));
        };
    }

    /// <summary>Raised when F7 or Shift+F7 went to a change: the view scrolls to its row.</summary>
    public event EventHandler<int>? ScrollRequested;

    /// <summary>Raised when the line cursor moved by a key: the view brings its row into view.</summary>
    public event EventHandler<int>? CursorMoved;

    /// <summary>Comment on line, bound to the cursor's line by the pane (its button in the header).</summary>
    public BoundAction? CommentAction { get; set; }

    /// <summary>
    /// Why Comment on line is off in this diff (one commit's: threads belong to the pull request's iterations), shown as
    /// a note; null where comments are on. With a reason the header has no comment button and the gutter no "+".
    /// </summary>
    public string? CommentsOffReason { get; init; }

    /// <summary>Whether the header has the Viewed box (a pull request's files; not one commit's).</summary>
    public bool MarksViewed { get; init; } = true;

    /// <summary>The back button's text: <c>Files</c>.</summary>
    public string BackText { get; init; } = "Back to Files";

    /// <summary>The back button's tooltip.</summary>
    public string BackToolTip { get; init; } = "Back to Files (Esc)";

    /// <summary>The Open in browser button's tooltip.</summary>
    public string OpenInBrowserToolTip { get; init; } = "Open the file's diff in the browser (O)";

    /// <summary>The gutter's "+" (null: none, when comments are off).</summary>
    public System.Windows.Input.ICommand? LineCommentCommand => CommentsOffReason is null ? CommentOnCommand : null;

    /// <summary>The header's Comment on line button shows (a diff shown, comments on).</summary>
    public bool ShowsCommentButton => IsShown && CommentsOffReason is null && CommentAction is not null;

    /// <summary>Raised when a thread was moved to (Shift+J, Shift+K, Show in diff): the view scrolls to its row and band (-1: above the rows).</summary>
    public event EventHandler<int>? ThreadScrollRequested;

    /// <summary>The read of the file shown.</summary>
    public SelectionLoad Load { get; } = new();

    /// <summary>The matching word, the find box and the marks beside the scroll bar.</summary>
    public DiffFind Find { get; }

    /// <summary>The threads placed in this file's diff.</summary>
    internal DiffThreadPlacement Threads { get; } = new();

    /// <summary>The file shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PathText), nameof(KindText), nameof(KindLetter), nameof(KindTone), nameof(RenamedFrom), nameof(ToolTip), nameof(ComparedText))]
    public partial ChangedFile? File { get; private set; }

    /// <summary>Where the file is in the Files tab: <c>3 of 9</c>.</summary>
    [ObservableProperty]
    public partial string PositionText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasPreviousFile { get; private set; }

    [ObservableProperty]
    public partial bool HasNextFile { get; private set; }

    /// <summary>The file as read, or null while it is read (or failed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(ShowsCommentButton), nameof(Reason), nameof(NotesText), nameof(StatsText), nameof(OldTokens), nameof(NewTokens), nameof(NoChangesText))]
    public partial LoadedFileDiff? Loaded { get; private set; }

    /// <summary>The mode the user chose (kept in settings).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mode), nameof(ModeNote), nameof(IsSideBySideChosen), nameof(ModeButtonText))]
    public partial DiffMode RequestedMode { get; private set; }

    /// <summary>The pane's width, from the view: side by side needs <see cref="SideBySideMinWidth"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mode), nameof(ModeNote))]
    public partial double AvailableWidth { get; set; } = double.PositiveInfinity;

    /// <summary>The rows drawn: the diff in <see cref="Mode"/> with the gaps opened so far.</summary>
    [ObservableProperty]
    public partial DiffLayout? Layout { get; private set; }

    /// <summary>The change F7 went to last (an index into the layout's changes), -1 for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChangeText))]
    public partial int CurrentChange { get; private set; } = -1;

    /// <summary>The file's threads between the rows (see <see cref="DiffThreads"/>).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Shared.Design.Controls.DiffAnnotation>? Annotations { get; private set; }

    /// <summary>The lines each thread covers.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Shared.Design.Controls.DiffHighlight>? Highlights { get; private set; }

    /// <summary>The line cursor's row, or -1.</summary>
    [ObservableProperty]
    public partial int CursorRow { get; private set; } = -1;

    /// <summary>Side by side, the cursor's side; null in unified.</summary>
    [ObservableProperty]
    public partial DiffSide? CursorSide { get; private set; }

    /// <summary>The text selected in the diff (set by the view): N makes it a range comment when it can be one.</summary>
    public DiffTextRange? SelectedRange { get; set; }

    /// <summary>Whether resolved threads show (folded to one line); the toggle hides them. On by default.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResolvedToggleText))]
    public partial bool ShowResolved { get; private set; } = true;

    /// <summary>The file's resolved threads (shown or not).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResolvedToggleText), nameof(HasResolved))]
    public partial int ResolvedCount { get; private set; }

    /// <summary>The file's threads in words: <c>3 threads, 1 unresolved</c>, or null without any.</summary>
    [ObservableProperty]
    public partial string? ThreadsText { get; private set; }

    public bool HasResolved => ResolvedCount > 0;

    /// <summary>The toggle's text: <c>Hide resolved (2)</c> or <c>Show resolved (2)</c>.</summary>
    public string ResolvedToggleText => $"{(ShowResolved ? "Hide" : "Show")} resolved ({ResolvedCount.ToString(CultureInfo.InvariantCulture)})";

    /// <summary>The threads shown, in order top to bottom (Shift+J and Shift+K go along them).</summary>
    public IReadOnlyList<DiffThreadItem> ThreadOrder => Threads.Placed.Order;

    public bool HasFoldableThreads => ThreadOrder.Any(item => !item.Thread.IsUnresolved || item.Thread.IsLong);

    [RelayCommand]
    public void ExpandAllThreads() => SetAllThreads(expanded: true);

    [RelayCommand]
    public void CollapseAllThreads() => SetAllThreads(expanded: false);

    private void SetAllThreads(bool expanded)
    {
        foreach (var item in ThreadOrder)
        {
            if (item.Thread.IsLong)
            {
                item.Thread.IsExpanded = expanded;
            }

            if (!item.Thread.IsUnresolved)
            {
                item.IsCollapsed = !expanded;
            }
        }
    }

    /// <summary>The row a shown thread follows (-1: above the rows), or null when it is not shown.</summary>
    public int? RowOfThread(int threadId) => Threads.Placed.Rows.TryGetValue(threadId, out var row) ? row : null;

    /// <summary>
    /// Where Comment on line goes: the text selected when it can be a range (one side), else the cursor's line; null with
    /// no cursor, on a gap or note row, or before the file is read.
    /// </summary>
    public DiffThreadAnchor? CommentAnchor
    {
        get
        {
            if (Layout is not { } layout || File is not { } file)
            {
                return null;
            }

            if (SelectedRange is { } range && DiffThreadAnchor.ForRange(layout, range, file, Threads.LatestIteration) is { } ranged)
            {
                return ranged;
            }

            return CursorRow >= 0 ? DiffThreadAnchor.ForRow(layout, CursorRow, CursorSide, file, Threads.LatestIteration) : null;
        }
    }

    /// <summary>The text of the anchor's first line (for the dialog).</summary>
    public string LineTextOf(DiffThreadAnchor anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        var lines = anchor.Side == DiffSide.Left ? Loaded?.Diff?.Old.Lines : Loaded?.Diff?.New.Lines;
        return lines is not null && anchor.StartLine - 1 < lines.Count ? lines[anchor.StartLine - 1] : string.Empty;
    }

    public bool IsLoading => Load.IsLoading;

    public string? Error => Load.Error;

    /// <summary>Whether the diff itself shows (else <see cref="Reason"/> says why not).</summary>
    public bool IsShown => Loaded is { State: FileDiffState.Shown };

    /// <summary>Why no diff shows (binary, too large, not available), or null.</summary>
    public string? Reason => Loaded?.Reason;

    /// <summary>The notes above the diff (line endings, encoding, colours), one per line, or null.</summary>
    public string? NotesText => Loaded is { Notes.Count: > 0 } loaded ? string.Join(Environment.NewLine, loaded.Notes) : null;
    /// <summary>When the sides are the same line by line (a rename without edits, or line endings only).</summary>
    public string? NoChangesText => Loaded is { State: FileDiffState.Shown, Diff.Blocks.Count: 0 } loaded
        ? loaded.Diff!.OnlyLineEndingsChanged ? null : File?.Kind == FileChangeKind.Renamed ? "Renamed without changes to its content." : "No changes to the content."
        : null;

    public IReadOnlyList<SyntaxToken[]>? OldTokens => Loaded?.OldTokens;

    public IReadOnlyList<SyntaxToken[]>? NewTokens => Loaded?.NewTokens;

    /// <summary>The lines added and removed: <c>+12 −3</c>.</summary>
    public string? StatsText => Loaded?.Diff is { } diff
        ? $"+{diff.Added.ToString(CultureInfo.InvariantCulture)} −{diff.Removed.ToString(CultureInfo.InvariantCulture)}"
        : null;

    /// <summary>The mode drawn: side by side when chosen and the pane is wide enough, else unified.</summary>
    public DiffMode Mode => RequestedMode == DiffMode.SideBySide && AvailableWidth >= SideBySideMinWidth ? DiffMode.SideBySide : DiffMode.Unified;

    public bool IsSideBySideChosen => RequestedMode == DiffMode.SideBySide;

    /// <summary>The mode button's text: what a click switches to.</summary>
    public string ModeButtonText => RequestedMode == DiffMode.SideBySide ? "Unified" : "Side by side";

    /// <summary>Side by side chosen but the pane too narrow: says so.</summary>
    public string? ModeNote => RequestedMode == DiffMode.SideBySide && Mode == DiffMode.Unified
        ? "Side by side needs a wider pane; showing unified."
        : null;

    /// <summary>Where F7 is: <c>Change 2 of 5</c>, or how many there are.</summary>
    public string? ChangeText => Layout is not { ChangeRows.Count: > 0 } layout
        ? null
        : CurrentChange >= 0
            ? $"Change {(CurrentChange + 1).ToString(CultureInfo.InvariantCulture)} of {layout.ChangeRows.Count.ToString(CultureInfo.InvariantCulture)}"
            : layout.ChangeRows.Count == 1 ? "1 change" : $"{layout.ChangeRows.Count.ToString(CultureInfo.InvariantCulture)} changes";

    /// <summary>The path without its leading <c>/</c>.</summary>
    public string PathText => File?.Path.TrimStart('/') ?? string.Empty;

    public string KindText => FileKindText.Name(File?.Kind);

    public string KindLetter => FileKindText.Letter(File?.Kind);

    public BadgeTone KindTone => FileKindText.Tone(File?.Kind);

    /// <summary>On a renamed file: <c>from src/Old.cs</c>.</summary>
    public string? RenamedFrom => File?.OriginalPath is { } original ? $"from {original.TrimStart('/')}" : null;

    /// <summary>What the diff compares when it is not "All changes", or null.</summary>
    public string? ComparedText => File?.Since?.Text;

    public string ToolTip => File is { } file ? FileKindText.ToolTip(file) : $"{KindText}: {PathText}";

    /// <summary>Files kept now (tests).</summary>
    internal int KeptCount => _kept.Count;

    /// <summary>Shows <paramref name="file"/>: from what is kept, else read (stopping any read before it).</summary>
    public void Show(ChangedFile file, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(file);
        var same = File == file;
        File = file;
        PositionText = $"{(index + 1).ToString(CultureInfo.InvariantCulture)} of {count.ToString(CultureInfo.InvariantCulture)}";
        HasPreviousFile = index > 0;
        HasNextFile = index < count - 1;
        if (same && (Loaded is not null || Load.IsLoading))
        {
            if (Loaded is not null)
            {
                // Its threads were let go when the diff closed: placed again (the layout and cursor stay, unless the
                // threads' lines changed meanwhile).
                if (_released)
                {
                    _released = false;
                    PlaceThreadsAgain();
                }

                _host.Shown();
            }

            return;
        }

        _released = false;
        _opened.Clear();
        _openAll = false;
        Find.Reset();
        CurrentChange = -1;
        CursorAt = null;
        CursorRow = -1;
        SelectedRange = null;
        ClearThreads();
        if (_kept.FirstOrDefault(k => k.File == file) is { } kept)
        {
            Load.Stop();
            _kept.Remove(kept);
            _kept.Add(kept);
            Apply(kept);
            return;
        }

        Loaded = null;
        Layout = null;
        Read(file);
    }

    /// <summary>
    /// F5: reads the open file again when its read failed (its error line shows), keeping the cursor, the find box and the
    /// mode; a file read is not read again, since it is fixed by the commits it names. A read started since
    /// <paramref name="since"/> (<see cref="SelectionLoad.Mark"/>) is not started again.
    /// </summary>
    public void RetryIfFailed(long since)
    {
        if (File is not { } file || Loaded is not null || !Load.Failed || Load.StartedSince(since))
        {
            return;
        }

        Read(file);
    }

    private void Read(ChangedFile file) => Load.Start(ct => _host.LoadAsync(file, ct), loaded =>
    {
        if (loaded.File != File)
        {
            return;
        }

        Keep(loaded);
        Apply(loaded);
        _host.Fetched();
    }, "Could not load the file's diff");

    /// <summary>
    /// Lets the open file's thread controls go while the diff is closed (they hold the threads' Markdown); the file read
    /// and its layout are kept, so showing it again places the threads afresh and reads nothing.
    /// </summary>
    public void ReleaseThreads()
    {
        _released = true;
        ClearThreads();
    }

    /// <summary>Forgets every file read (another pull request, or its files read again).</summary>
    public void Forget()
    {
        Load.Stop();
        _kept.Clear();
        ClearThreads();
        Loaded = null;
        Layout = null;
        File = null;
    }

    /// <summary>
    /// The pull request's threads (every one, as the pane shows them) and the latest iteration (0: unknown): the open
    /// file's are placed in its diff. A reload of the same threads updates them in place: the layout is built again only
    /// when the lines that must show changed, so the scroll position and the drawn rows stay.
    /// </summary>
    public void SetThreads(IReadOnlyList<ThreadRow> threads, int latestIteration, ThreadRow? selected, bool linesUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(threads);
        Threads.Set(threads, latestIteration, selected, linesUnknown);
        if (Loaded?.Diff is null || File is null || _released)
        {
            return;
        }

        PlaceThreadsAgain();
    }

    /// <summary>The selected thread changed: its lines are outlined.</summary>
    public void SetSelectedThread(ThreadRow? selected)
    {
        Threads.Selected = selected;
        if (Layout is not null)
        {
            PlaceThreads();
        }
    }

    /// <summary>Whether <paramref name="thread"/> shows in this diff now.</summary>
    public bool Shows(ThreadRow? thread) => thread is not null && Threads.Placed.Rows.ContainsKey(thread.Id);

    /// <summary>
    /// Selects the next (or previous) thread of the file in the order they show, from the selected one (or from the top),
    /// scrolls to it and puts the cursor on its line; null when there is none.
    /// </summary>
    public ThreadRow? MoveThread(int delta)
    {
        if (Threads.Next(delta) is not { } thread)
        {
            return null;
        }

        _host.SelectThread(thread);
        GoToThread(thread.Id);
        return thread;
    }

    /// <summary>Opens the selected thread when it is collapsed to one line (V in a diff); false when it is open already.</summary>
    public bool ToggleSelected()
    {
        if (Threads.Selected is { } selected && Threads.ItemOf(selected.Id) is { IsCollapsed: true } item)
        {
            item.IsCollapsed = false;
            return true;
        }

        return false;
    }

    /// <summary>Scrolls to a thread of the file and puts the cursor on its line (Show in diff); false when it does not show.</summary>
    public bool GoToThread(int threadId)
    {
        if (!Threads.Placed.Rows.TryGetValue(threadId, out var row))
        {
            return false;
        }

        if (row >= 0)
        {
            SetCursor(row, Threads.ItemOf(threadId)?.Thread.Thread.Anchor?.Side is { } side && Mode == DiffMode.SideBySide ? side : null);
        }

        ThreadScrollRequested?.Invoke(this, row);
        return true;
    }

    /// <summary>Puts the cursor on a line of the new (right) or original (left) side; false when the diff has no such line.</summary>
    public bool GoToLine(DiffSide side, int line) => GoToLine(side, line, passing: false);

    // Passing: a region opened to show the line is only shown in passing (the find box while typing).
    internal bool GoToLine(DiffSide side, int line, bool passing)
    {
        if (Layout is not { } layout)
        {
            return false;
        }

        var row = layout.RowOf(new DiffPosition(side, line));
        if (row < 0)
        {
            return false;
        }

        if (layout.Rows[row].Kind == DiffRowKind.Gap)
        {
            var key = DiffLayout.GapKey(layout.Rows[row]);
            _opened.Add(key);
            Find.SetPassingGap(passing ? key : null);
            Relayout();
            row = Layout!.RowOf(new DiffPosition(side, line));
        }

        SetCursor(row, Mode == DiffMode.SideBySide ? side : null);
        CursorMoved?.Invoke(this, row);
        return true;
    }

    /// <summary>A line clicked: the cursor goes there.</summary>
    [RelayCommand]
    public void PickLine(Shared.Design.Controls.DiffLineTarget target)
    {
        Find.ForgetCaret();
        SetCursor(target.Row, target.Side);
    }

    /// <summary>A line's "+" clicked: the cursor goes there and Comment on line starts on it.</summary>
    [RelayCommand]
    public void CommentOn(Shared.Design.Controls.DiffLineTarget target)
    {
        SelectedRange = null;
        SetCursor(target.Row, target.Side);
        _host.CommentOnLine();
    }

    /// <summary>Hides or shows the resolved threads.</summary>
    [RelayCommand]
    public void ToggleResolved()
    {
        ShowResolved = !ShowResolved;
        PlaceThreadsAgain();
    }

    /// <summary>Goes <paramref name="delta"/> changes on (F7, Shift+F7); false when the file has none.</summary>
    public bool GoToChange(int delta) => MoveChange(delta);

    /// <summary>Goes to the next change (F7), from the one shown.</summary>
    [RelayCommand]
    public void NextChange() => MoveChange(1);

    /// <summary>Goes to the previous change (Shift+F7).</summary>
    [RelayCommand]
    public void PreviousChange() => MoveChange(-1);

    /// <summary>Unified or side by side, saved for the next time.</summary>
    public void SetMode(DiffMode mode)
    {
        if (RequestedMode == mode)
        {
            return;
        }

        RequestedMode = mode;
        _host.SaveMode(mode);
        Relayout();
    }

    [RelayCommand]
    public void ToggleMode() => SetMode(RequestedMode == DiffMode.SideBySide ? DiffMode.Unified : DiffMode.SideBySide);

    /// <summary>
    /// Whole file (Shift+W, the header's button): every unchanged line shows, in both modes, for every file until it is
    /// turned off; off, the default context comes back (gaps opened by hand close again). Kept in settings.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WholeFileToolTip))]
    public partial bool WholeFile { get; private set; }

    /// <summary>The Whole file button's tooltip.</summary>
    public string WholeFileToolTip => WholeFile
        ? "Whole file is on: every line shows. Shift+W shows only the changes with 3 lines around them (kept for every file)"
        : "Show every line of the file, not only the changes with 3 lines around them (Shift+W, kept for every file)";

    /// <summary>Turns Whole file on or off without saving it (the setting as it is when a file opens).</summary>
    public void ApplyWholeFile(bool wholeFile)
    {
        if (WholeFile == wholeFile)
        {
            return;
        }

        WholeFile = wholeFile;
        if (!wholeFile)
        {
            _opened.Clear();
            _openAll = false;
            Find.SetPassingGap(null);
        }

        Relayout();
    }

    /// <summary>Whole file on or off, saved for the next file.</summary>
    [RelayCommand]
    public void ToggleWholeFile()
    {
        ApplyWholeFile(!WholeFile);
        _host.SaveWholeFile(WholeFile);
    }

    /// <summary>A gap row clicked: its lines show.</summary>
    [RelayCommand]
    public void Expand(DiffRow row)
    {
        if (row.Kind != DiffRowKind.Gap)
        {
            return;
        }

        _opened.Add(DiffLayout.GapKey(row));
        Relayout();
    }

    /// <summary>Shows every unchanged line.</summary>
    [RelayCommand]
    public void ExpandAll()
    {
        _openAll = true;
        Relayout();
    }

    [RelayCommand]
    public void Close() => _host.CloseDiff();

    /// <summary>Whether the file shown is marked viewed (the pane sets it).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewed), nameof(IsChangedSinceViewed), nameof(ViewedToolTip))]
    public partial FileViewedState Viewed { get; set; }

    /// <summary>The header's Viewed box.</summary>
    public bool IsViewed => Viewed == FileViewedState.Viewed;

    /// <summary>Marked viewed, then changed by a later push.</summary>
    public bool IsChangedSinceViewed => Viewed == FileViewedState.ChangedSinceViewed;

    public string ViewedToolTip => Viewed switch
    {
        FileViewedState.Viewed => "Viewed: mark the file as not viewed (Shift+V)",
        FileViewedState.ChangedSinceViewed => "Changed since you marked it viewed: mark it viewed again (Shift+V)",
        FileViewedState.NotViewed => "Mark the file as viewed (Shift+V)",
    };

    /// <summary>The file tree's column beside the diff (the pane lays it out): the header's toggle shows its state and why.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTreeShown), nameof(CanToggleTree), nameof(TreeToggleToolTip))]
    public partial FileTreeColumn TreeColumn { get; set; }

    public bool IsTreeShown => TreeColumn.Shown;

    public bool CanToggleTree => TreeColumn.CanToggle;

    public string TreeToggleToolTip => TreeColumn.ToolTip ?? string.Empty;

    [RelayCommand]
    public void ToggleViewed()
    {
        if (File is { } file)
        {
            _host.ToggleViewed(file);
        }
    }

    [RelayCommand]
    public void ToggleFileTree() => _host.ToggleFileTree();

    [RelayCommand]
    public void PreviousFile() => _host.MoveFile(-1);

    [RelayCommand]
    public void NextFile() => _host.MoveFile(1);

    [RelayCommand]
    public Task CopyPathAsync() => File is { } file ? _host.CopyPathAsync(file) : Task.CompletedTask;

    [RelayCommand]
    public Task OpenInBrowserAsync() => File is { } file ? _host.OpenInBrowserAsync(file) : Task.CompletedTask;

    [RelayCommand]
    public Task OpenInEditorAsync() => File is { } file ? _host.OpenInEditorAsync(file) : Task.CompletedTask;

    /// <summary>The header's "Send to Claude...": the selected lines, or the cursor's.</summary>
    [RelayCommand]
    public void SendSelectionToClaude()
    {
        if (File is { } file)
        {
            _host.SendSelectionToClaude(file);
        }
    }

    /// <summary>Whether the pane offers "Send to Claude".</summary>
    [ObservableProperty]
    public partial bool HasClaude { get; set; }

    /// <summary>The lines "Send to Claude" quotes; null without a diff.</summary>
    public DiffSelectionText? SelectionForClaude() => DiffSelectionText.Of(Layout, SelectedRange, CursorRow, CursorSide);

    /// <summary>Whether the pane can open files in an editor (the header's button).</summary>
    [ObservableProperty]
    public partial bool HasEditor { get; set; }

    /// <summary>The line under the header about the linked folder, or null without a link.</summary>
    [ObservableProperty]
    public partial Shared.Checkouts.CheckoutLine? LocalLine { get; set; }

    /// <summary>
    /// The file's line under the cursor as an editor counts it (1-based, the new side): a removed line gives the nearest
    /// new line after it, else before it. Null without a cursor on a line.
    /// </summary>
    private int? Nearest(DiffLayout layout, int step)
    {
        for (var row = CursorRow; row >= 0 && row < layout.Rows.Count && layout.Rows[row].Kind != DiffRowKind.Gap; row += step)
        {
            if (layout.PositionsOf(row).Right is { } position)
            {
                return position.Line;
            }
        }

        return null;
    }

    public int? EditorLine
    {
        get
        {
            if (Layout is not { } layout || CursorRow < 0 || CursorRow >= layout.Rows.Count || layout.PositionsOf(CursorRow) is (null, null))
            {
                return null;
            }

            // The nearest new line below, else above, never past a folded gap: its lines are not the cursor's.
            return Nearest(layout, 1) ?? Nearest(layout, -1);
        }
    }

    // The key router's links: the lines (j/k move the line cursor; F7 goes between changes).
    int IPaneLinks.Count => Layout?.Rows.Count ?? 0;

    bool IPaneLinks.Move(int delta) => MoveCursor(delta);

    // Enter on a gap opens it; on a line, the file in the browser (the router says nothing opens without a link).
    bool IPaneLinks.OpenCurrent()
    {
        if (Layout is { } layout && CursorRow >= 0 && CursorRow < layout.Rows.Count && layout.Rows[CursorRow].Kind == DiffRowKind.Gap)
        {
            Expand(layout.Rows[CursorRow]);
            return true;
        }

        _ = OpenInBrowserAsync();
        return File is not null;
    }

    // Esc: the find box's places first, then the matching word, then back to the files.
    bool IPaneLinks.Back()
    {
        if (Find.IsFindOpen)
        {
            Find.CloseFind();
            return true;
        }

        if (Find.ClearWord())
        {
            return true;
        }

        _host.CloseDiff();
        return true;
    }

    public void Dispose() => Load.Dispose();

    partial void OnAvailableWidthChanged(double oldValue, double newValue)
    {
        var wasSideBySide = oldValue >= SideBySideMinWidth;
        if (wasSideBySide != newValue >= SideBySideMinWidth && RequestedMode == DiffMode.SideBySide)
        {
            Relayout();
        }
    }

    private bool MoveChange(int delta)
    {
        if (Layout is not { ChangeRows.Count: > 0 } layout)
        {
            return false;
        }

        var next = CurrentChange < 0
            ? delta > 0 ? 0 : layout.ChangeRows.Count - 1
            : Math.Clamp(CurrentChange + delta, 0, layout.ChangeRows.Count - 1);
        CurrentChange = next;
        SetCursor(layout.ChangeRows[next], CursorSide);
        ScrollRequested?.Invoke(this, layout.ChangeRows[next]);
        return true;
    }

    // Moves the line cursor by delta rows (from none: the first row, or the first row in view is the view's business),
    // past the "No newline" notes; a gap is a stop (Enter opens it).
    private bool MoveCursor(int delta)
    {
        if (Layout is not { Rows.Count: > 0 } layout)
        {
            return false;
        }

        var row = CursorRow < 0 ? (delta > 0 ? 0 : layout.Rows.Count - 1) : Math.Clamp(CursorRow + delta, 0, layout.Rows.Count - 1);
        while (layout.Rows[row].Kind == DiffRowKind.NoNewline && row + Math.Sign(delta) >= 0 && row + Math.Sign(delta) < layout.Rows.Count)
        {
            row += Math.Sign(delta);
        }

        if (layout.Rows[row].Kind == DiffRowKind.NoNewline)
        {
            return false;
        }

        // Side by side, the cursor keeps its side while the row has a line there, else takes the row's side.
        SetCursor(row, CursorSide);
        CursorMoved?.Invoke(this, row);
        return true;
    }

    internal void SetCursor(int row, DiffSide? side)
    {
        if (Layout is not { } layout || row < 0 || row >= layout.Rows.Count)
        {
            CursorRow = -1;
            CursorAt = null;
            return;
        }

        var r = layout.Rows[row];
        DiffSide? shown = null;
        if (Mode == DiffMode.SideBySide)
        {
            shown = side switch
            {
                DiffSide.Left => r.HasOld ? DiffSide.Left : r.HasNew ? DiffSide.Right : side,
                DiffSide.Right => r.HasNew ? DiffSide.Right : r.HasOld ? DiffSide.Left : side,
                null => r.HasNew ? DiffSide.Right : r.HasOld ? DiffSide.Left : null,
            };
        }

        CursorSide = shown;
        CursorRow = row;
        var (left, right) = layout.PositionsOf(row);
        CursorAt = shown == DiffSide.Left ? left ?? right : right ?? left;
        OnPropertyChanged(nameof(CommentAnchor));
    }

    // The line cursor's place, kept by line across a new layout.
    internal DiffPosition? CursorAt { get; private set; }

    /// <summary>The view brings the cursor's row, a row, or a thread (-1: the block above the rows) into view.</summary>
    internal void ShowCursor(int row) => CursorMoved?.Invoke(this, row);

    internal void ScrollTo(int row) => ScrollRequested?.Invoke(this, row);

    internal void ScrollToThread(int row) => ThreadScrollRequested?.Invoke(this, row);

    /// <summary>Closes a region opened before; nothing when it is not open.</summary>
    internal void CloseGap(int key)
    {
        if (_opened.Remove(key))
        {
            Relayout();
        }
    }

    partial void OnLoadedChanged(LoadedFileDiff? value) => Find.ShownChanged();

    /// <summary>The drafts on the file changed.</summary>
    internal void DraftsChanged()
    {
        if (Loaded is not null && !_released)
        {
            PlaceThreadsAgain();
        }
    }

    /// <summary>The diff of <paramref name="file"/> when it is read and kept, else null.</summary>
    internal LoadedFileDiff? ReadOf(ChangedFile file) => Loaded?.File == file ? Loaded : _kept.Find(k => k.File == file);

    private void ClearThreads()
    {
        Threads.Clear();
        Annotations = null;
        Highlights = null;
    }

    // The threads changed, or which of them show: a new layout only when other lines must show.
    private void PlaceThreadsAgain()
    {
        if (Threads.PinsChanged(File, ShowResolved))
        {
            Relayout();
        }
        else
        {
            PlaceThreads();
        }
    }

    private void PlaceThreads()
    {
        if (Layout is not { } layout || File is not { } file)
        {
            Threads.PlaceNone();
            OnPropertyChanged(nameof(HasFoldableThreads));
            Annotations = null;
            Highlights = null;
            Find.UpdateMarks();
            return;
        }

        Threads.Place(layout, file, ShowResolved);
        Find.UpdateMarks();
        Annotations = Threads.Placed.Annotations;
        Highlights = Threads.Placed.Highlights;
        ResolvedCount = Threads.ResolvedCount;
        ThreadsText = Threads.Text;
        OnPropertyChanged(nameof(ThreadOrder));
        OnPropertyChanged(nameof(HasFoldableThreads));
    }

    private void Keep(LoadedFileDiff loaded)
    {
        _kept.RemoveAll(k => k.File == loaded.File);
        _kept.Add(loaded);
        while (_kept.Count > MaxKept)
        {
            _kept.RemoveAt(0);
        }
    }

    private void Apply(LoadedFileDiff loaded)
    {
        Loaded = loaded;
        Relayout();

        // The cursor starts on the first change, so N comments there at once.
        if (CursorAt is null && Layout is { ChangeRows.Count: > 0 } layout)
        {
            SetCursor(layout.ChangeRows[0], null);
        }

        _host.Shown();
    }

    private void Relayout()
    {
        var pins = Threads.TakePins(File, ShowResolved);
        var cursor = CursorAt;
        var cursorSide = CursorSide;
        Layout = Loaded?.Diff is { } diff ? DiffLayout.Build(diff, Mode, _opened, _openAll || WholeFile, pins) : null;
        if (Layout is null || CurrentChange >= Layout.ChangeRows.Count)
        {
            CurrentChange = -1;
        }

        Find.RefreshMatches();
        PlaceThreads();

        // The cursor stays on its line (in a gap: on the gap).
        if (cursor is { } at && Layout is { } layout)
        {
            SetCursor(layout.RowOf(at), Mode == DiffMode.SideBySide ? cursorSide ?? at.Side : null);
            CursorAt = at;
        }
        else
        {
            CursorRow = -1;
        }

        OnPropertyChanged(nameof(ChangeText));
    }
}
