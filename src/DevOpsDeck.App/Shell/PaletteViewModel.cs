using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The command palette (Ctrl+K): a filter box over the registered commands, and above them the items its text names
/// (<see cref="Results"/>: a pasted Azure DevOps link or a typed id, see <see cref="PaletteItems"/>). The commands are
/// listed in groups (<see cref="PaletteLayout"/>); a row ending in "…" opens a group in full (a level,
/// <see cref="Level"/>). Up and Down move the selection across rows (never a heading), Enter runs it (an item opens beside),
/// Shift+Enter opens an item in the browser, Escape goes back a level and closes at the first.
/// Every word typed must appear in a command's title, detail or keywords. An item's title and state are read once typing
/// pauses for <see cref="PaletteItems.Debounce"/> (one read per item and pause, each item read once while the palette is
/// open), and never hold up typing or the commands. Text that names no item has one more row, last: searching Azure DevOps
/// for it (<see cref="PaletteSearch"/>), a level of its own that keeps the text and sends it only on Enter.
/// </summary>
public sealed partial class PaletteViewModel : ObservableObject, IDisposable
{
    private readonly Dictionary<ItemRef, Action<PaletteItemResult>> _read = [];
    private static readonly string[] _levelNames = ["all", "pages", "actions"];

    private IReadOnlyList<PaletteCommand> _all = [];
    private string _placeholder = DefaultPlaceholder;
    private PaletteCommand? _opener;
    private object? _current;
    private CancellationTokenSource? _reading;
    private string _recognised = string.Empty;
    private PaletteSearchRun? _search;

    // The result Enter was pressed on before its read answered: opened by the answer, unless the reading stopped.
    private PaletteItemResult? _opensWhenRead;
    // The search's rows by their command, so a row keeps its identity (and its container) as groups answer.
    private readonly Dictionary<PaletteCommand, PaletteEntry> _found = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the text names and how to read and open it; null: the palette only filters commands (tests of commands alone).</summary>
    public PaletteItems? Lookup { get; init; }

    /// <summary>The search of Azure DevOps; null: not offered.</summary>
    public PaletteSearch? Search { get; init; }

    /// <summary>The clock the pause in typing is measured on (a fake one in tests).</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    /// <summary>The selected row: a <see cref="PaletteItemResult"/> or a <see cref="PaletteEntry"/>.</summary>
    public object? Current
    {
        get => _current;
        set
        {
            // Never a heading or a note, whoever asks (an automation client can select one, which the view undoes).
            if (value is not (PaletteHeading or PaletteNote) && SetProperty(ref _current, value))
            {
                OnPropertyChanged(nameof(Selected));
                OnPropertyChanged(nameof(SelectedResult));
            }
        }
    }

    /// <summary>The selected command, or null (none, or an item result is selected).</summary>
    public PaletteCommand? Selected => (Current as PaletteEntry)?.Command;

    /// <summary>The selected item result, or null.</summary>
    public PaletteItemResult? SelectedResult => Current as PaletteItemResult;

    /// <summary>The second level shown, or null at the first.</summary>
    public PaletteLevel? Level { get; private set; }

    /// <summary>The commands listed now, the rows that open a level included.</summary>
    public ObservableCollection<PaletteCommand> Items { get; } = [];

    /// <summary>The items the text names, first in the list.</summary>
    public ObservableCollection<PaletteItemResult> Results { get; } = [];

    /// <summary>What the list shows: <see cref="Results"/>, then a <see cref="PaletteHeading"/> per group and its <see cref="PaletteEntry"/> rows.</summary>
    public ObservableCollection<object> Rows { get; } = [];

    public bool HasNoMatches => IsOpen && Rows.Count == 0;

    /// <summary>Completes once the results' reads after the last pause have answered (tests and screenshots wait for it).</summary>
    public Task ResultsLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>The text box's placeholder when nothing is typed.</summary>
    public const string DefaultPlaceholder = "Type a command, paste a link, or #123, !123, run 123";

    /// <summary>What the text box says while empty: the default, or a picker's prompt (<c>Move User Story 4160 to…</c>).</summary>
    [ObservableProperty]
    public partial string Placeholder { get; private set; } = DefaultPlaceholder;

    /// <summary>Opens the palette on <paramref name="commands"/>; <paramref name="placeholder"/> as its prompt (a picker's).</summary>
    public void Open(IReadOnlyList<PaletteCommand> commands, string? placeholder = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _placeholder = placeholder ?? DefaultPlaceholder;
        Placeholder = _placeholder;
        Level = null;
        _opener = null;
        _all = commands;
        _read.Clear();
        _recognised = string.Empty;
        StopSearching();
        Results.Clear();
        Filter = string.Empty;
        ApplyFilter();
        IsOpen = true;
        OnPropertyChanged(nameof(HasNoMatches));
    }

    public void Close()
    {
        StopReading();
        StopSearching();
        IsOpen = false;
        OnPropertyChanged(nameof(HasNoMatches));
    }

    /// <summary>Moves the selection by <paramref name="delta"/> rows, wrapping round at either end.</summary>
    public void MoveSelection(int delta)
    {
        _opensWhenRead = null;
        if (Rows.Count == 0)
        {
            return;
        }

        var rows = Rows.Where(r => r is not (PaletteHeading or PaletteNote)).ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var index = Current is null ? -1 : rows.IndexOf(Current);
        index = index < 0 ? (delta > 0 ? 0 : rows.Count - 1) : ((index + delta) % rows.Count + rows.Count) % rows.Count;
        Current = rows[index];
    }

    /// <summary>
    /// Enter: closes the palette and runs the selected command, or opens the selected item beside (a browser result: in
    /// the browser). <paramref name="inBrowser"/> (Shift+Enter): an item opens in the browser instead; a command runs as
    /// with Enter, but for one with a browser form of its own (a search result). An item that was read and is not there
    /// (Not found, No access) does nothing, and the palette stays.
    /// </summary>
    public void RunSelected(bool inBrowser = false)
    {
        switch (Current)
        {
            case PaletteEntry entry:
                Run(entry.Command, inBrowser);
                break;
            case PaletteItemResult result:
                Open(result, inBrowser);
                break;
        }
    }

    public void Run(PaletteCommand command, bool inBrowser = false)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Opens is { } level)
        {
            _opener = command;
            Show(level);
            return;
        }

        if (command.SearchFor is { } text)
        {
            _opener = command;
            EnterSearch(text);
            return;
        }

        Close();
        (inBrowser && command.RunInBrowser is { } browse ? browse : command.Run)();
    }

    /// <summary>
    /// Searches Azure DevOps for <paramref name="text"/> in the search level, stopping the search before it. False when
    /// search is not offered (no connection) or the text is blank or a link.
    /// </summary>
    public bool EnterSearch(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.Trim();
        if (!IsOpen || Search is not { IsAvailable: true } search || trimmed.Length == 0 || PaletteItems.IsAddress(trimmed))
        {
            return false;
        }

        // Started before anything changes: a search that cannot start leaves the palette as it was.
        var run = search.Start(PaletteSearch.Searched(trimmed), SearchChanged);
        StopSearching();
        StopReading();
        Results.Clear();
        _recognised = string.Empty;
        _search = run;
        Level = new PaletteLevel(PaletteSearch.Name, null) { IsSearch = true };
        Placeholder = Level.Name;
        ResultsLoaded = _search.Loaded;
        if (Filter != trimmed)
        {
            // Its change lists the rows.
            Filter = trimmed;
        }
        else
        {
            ApplyFilter();
        }

        OnPropertyChanged(nameof(Level));
        return true;
    }

    /// <summary>Whether <see cref="OpenLevel"/> knows <paramref name="name"/>.</summary>
    public static bool IsLevelName(string name) =>
        _levelNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Opens the level of <paramref name="name"/> as its row would: <c>all</c> (every command), <c>pages</c> or
    /// <c>actions</c> (every action on the first subject), for <c>--action</c>. False when there is none.
    /// </summary>
    public bool OpenLevel(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        PaletteGroup? group = null;
        if (!string.Equals(name, "all", StringComparison.OrdinalIgnoreCase))
        {
            var kind = string.Equals(name, "pages", StringComparison.OrdinalIgnoreCase) ? PaletteGroupKind.GoTo
                : string.Equals(name, "actions", StringComparison.OrdinalIgnoreCase) ? PaletteGroupKind.Subject
                : (PaletteGroupKind?)null;
            group = _all.Select(c => c.Group).FirstOrDefault(g => g?.Kind == kind);
            if (group?.AllTitle is null)
            {
                return false;
            }
        }

        Show(new PaletteLevel(group?.AllTitle?.TrimEnd('…') ?? PaletteLayout.AllCommandsName, group));
        return true;
    }

    /// <summary>Escape: from a level back to the first (the row that opened it selected), else closes.</summary>
    public void Back()
    {
        if (Level is null)
        {
            Close();
            return;
        }

        var opener = _opener;
        _opener = null;
        if (Level.IsSearch)
        {
            // Stops the reads; the text stays, so it is there to change or search again.
            StopSearching();
            Level = null;
            Placeholder = _placeholder;
            ApplyFilter();
            OnPropertyChanged(nameof(Level));
        }
        else
        {
            Show(null);
        }

        Current = Rows.OfType<PaletteEntry>().FirstOrDefault(e => opener?.SearchFor is null
            ? e.Command.Title == opener?.Title
            : e.Command.SearchFor is not null) ?? Current;
    }

    private void Show(PaletteLevel? level)
    {
        Level = level;
        Placeholder = level?.Name ?? _placeholder;
        if (Filter.Length > 0)
        {
            Filter = string.Empty;
        }
        else
        {
            ApplyFilter();
        }

        OnPropertyChanged(nameof(Level));
    }

    /// <summary>Opens an item result (a click, Enter; <paramref name="inBrowser"/>: Ctrl+click, Shift+Enter); false when it cannot be opened. A typed number whose project is not known yet opens when its read answers (<see cref="PaletteItems.WaitsForRead"/>).</summary>
    public bool Open(PaletteItemResult result, bool inBrowser)
    {
        ArgumentNullException.ThrowIfNull(result);
        var opens = inBrowser || !result.IsItem ? result.BrowserUri is not null : !result.IsUnavailable;
        if (!opens || Lookup is null)
        {
            return false;
        }

        if (!inBrowser && Lookup.WaitsForRead(result))
        {
            _opensWhenRead = result;
            result.ShowWaiting();
            return true;
        }

        Close();
        return Lookup.Open(result, inBrowser);
    }

    partial void OnFilterChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        if (Level is { IsSearch: true })
        {
            SearchRows();
            return;
        }

        RecogniseText();
        // An item the text names has its result above: not listed as recent too.
        var commands = Results.Count == 0 ? _all : [.. _all.Where(c => c.Item is not { } item || Results.All(r => r.Ref != item))];
        var rows = PaletteLayout.Rows(commands, Filter, Level).ToList();
        if (Level is null && SearchOffered && Results.Count == 0 && Lookup?.SearchTextOf(Filter) is { } text)
        {
            rows.AddRange(SearchRow(text));
        }

        Items.Clear();
        foreach (var entry in rows.OfType<PaletteEntry>())
        {
            Items.Add(entry.Command);
        }

        Rows.Clear();
        foreach (var row in Results.Cast<object>().Concat(rows))
        {
            Rows.Add(row);
        }

        Current = Rows.FirstOrDefault(r => r is not PaletteHeading);
        OnPropertyChanged(nameof(HasNoMatches));
    }

    // Not in a picker (its rows are its own).
    private bool SearchOffered => Search is { IsAvailable: true } && _all.All(c => c.Group?.Kind != PaletteGroupKind.Choices);

    // The last group: the one row that searches for the text.
    private static object[] SearchRow(string text)
    {
        var group = new PaletteGroup(PaletteGroupKind.Search, "Azure DevOps", "Icon.Search");
        var command = new PaletteCommand(PaletteSearch.RowTitle(text), () => { })
        {
            SearchFor = text,
            Group = group,
            Detail = PaletteSearch.IsCut(text) ? $"only its first {PaletteSearch.MaxTextLength} characters" : null,
        };
        return [new PaletteHeading(group.Heading), PaletteLayout.Entry(command, [])];
    }

    // The search level's rows: each group under its heading. Once the text differs from the one searched, only the row
    // that searches for the new one: nothing is sent until Enter.
    private void SearchRows()
    {
        var text = Filter.Trim();
        var rows = new List<object>();
        if (_search is { } run && PaletteSearch.Searched(text) == run.Text)
        {
            var words = PaletteLayout.Words(run.Text);
            if (PaletteSearch.IsCut(text))
            {
                rows.Add(new PaletteNote($"Only the first {PaletteSearch.MaxTextLength} characters were searched."));
            }

            foreach (var source in run.Groups.GroupBy(g => g.Source))
            {
                rows.Add(new PaletteHeading(source.Key.Heading));

                // What every project says is said once; else each says its own.
                var isSame = source.Select(g => g.Note).Distinct().Count() == 1;
                foreach (var group in source)
                {
                    if (group.Note is { } note && (!isSame || group == source.First()))
                    {
                        rows.Add(new PaletteNote(isSame || group.Project is null ? note : $"{group.Project}: {note}"));
                    }

                    foreach (var command in group.Commands)
                    {
                        if (!_found.TryGetValue(command, out var entry))
                        {
                            _found[command] = entry = PaletteLayout.Entry(command, words);
                        }

                        rows.Add(entry);
                    }
                }
            }
        }
        else if (text.Length > 0 && !PaletteItems.IsAddress(text))
        {
            rows.AddRange(SearchRow(text));
        }
        else
        {
            rows.Add(new PaletteNote(text.Length == 0 ? "Type what to search for, then press Enter." : "A link is not searched for: press Esc to open it."));
        }

        // The result shown as current stays current as groups answer, above it too: it is what Enter, or the release of
        // a press, opens. None is made current before every group above it has answered, so the first one does not move.
        var chosen = Current is PaletteEntry { Command.SearchFor: null } shown ? shown.Command : null;
        ShowRows(rows);
        Items.Clear();
        foreach (var entry in rows.OfType<PaletteEntry>())
        {
            Items.Add(entry.Command);
        }

        var current = rows.OfType<PaletteEntry>().FirstOrDefault(e => ReferenceEquals(e.Command, chosen));
        Current = current ?? First(rows);
        if (current is not null)
        {
            // Rows came in above it: the list selects it and brings it into view again.
            OnPropertyChanged(nameof(Current));
        }

        OnPropertyChanged(nameof(HasNoMatches));
    }

    // The row made current when none is kept: the first result, unless a group above it is still reading.
    private PaletteEntry? First(List<object> rows)
    {
        if (_search is not { } run || PaletteSearch.Searched(Filter) != run.Text)
        {
            return rows.OfType<PaletteEntry>().FirstOrDefault();
        }

        var top = run.Groups.SkipWhile(g => !g.IsReading && g.Commands.Count == 0).FirstOrDefault();
        return top is { IsReading: false } ? _found.GetValueOrDefault(top.Commands[0]) : null;
    }

    // Changes Rows to rows without clearing them: a row that stays is neither removed nor made again, so the list keeps
    // its container, and a press on it its release.
    private void ShowRows(List<object> rows)
    {
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (!rows.Any(r => ReferenceEquals(r, Rows[i])))
            {
                Rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= Rows.Count || !ReferenceEquals(Rows[i], rows[i]))
            {
                Rows.Insert(i, rows[i]);
            }
        }
    }

    // A group answered. Not while the text is another one: its rows are not shown then.
    private void SearchChanged()
    {
        if (Level is { IsSearch: true } && _search is { } run && PaletteSearch.Searched(Filter) == run.Text)
        {
            SearchRows();
        }
    }

    private void StopSearching()
    {
        _search?.Dispose();
        _search = null;
        _found.Clear();
    }

    // The results for the text, read after a pause; the same text again (a space added) keeps them as they are.
    private void RecogniseText()
    {
        var text = Filter.Trim();
        if (Lookup is null || text == _recognised)
        {
            return;
        }

        _recognised = text;
        StopReading();
        Results.Clear();
        var waiting = new List<PaletteItemResult>();
        foreach (var result in Lookup.Recognise(text))
        {
            Results.Add(result);
            if (result is { IsItem: true, Kind.Peek: not null })
            {
                // Read once while the palette is open: typing it again shows the answer with no request.
                if (_read.TryGetValue(result.Ref!.Value, out var show))
                {
                    show(result);
                }
                else
                {
                    waiting.Add(result);
                }
            }
        }

        if (waiting.Count > 0)
        {
            var reading = _reading = new CancellationTokenSource();
            ResultsLoaded = ReadAfterPauseAsync(waiting, reading.Token);
        }
    }

    private async Task ReadAfterPauseAsync(IReadOnlyList<PaletteItemResult> results, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(PaletteItems.Debounce, Time, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await Task.WhenAll(results.Select(r => ReadAsync(r, cancellationToken)));
    }

    private async Task ReadAsync(PaletteItemResult result, CancellationToken cancellationToken)
    {
        // Kept by what was typed: once it is found it may be another project's.
        var asked = result.Ref!.Value;
        Action<PaletteItemResult> show;
        try
        {
            var peek = await Lookup!.PeekAsync(result, cancellationToken);
            show = r => r.Show(peek);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031 // Any failure is shown quietly on the row: the palette and its commands go on.
        catch (Exception error)
#pragma warning restore CA1031
        {
            var note = PaletteItems.Unavailable(error);
            show = r => r.ShowUnavailable(note);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _read[asked] = show;
        show(result);
        DropDoubles(result);
        if (ReferenceEquals(result, _opensWhenRead))
        {
            Open(result, inBrowser: false);
        }
    }

    // Its read may say that it is another project's, whose item stands among the recent ones: not listed twice.
    private void DropDoubles(PaletteItemResult result)
    {
        foreach (var entry in Rows.OfType<PaletteEntry>().Where(e => e.Command.Item is { } item && item == result.Ref).ToList())
        {
            var at = Rows.IndexOf(entry);
            Rows.RemoveAt(at);
            Items.Remove(entry.Command);
            if (Rows[at - 1] is PaletteHeading && (at == Rows.Count || Rows[at] is PaletteHeading))
            {
                Rows.RemoveAt(at - 1);
            }

            if (ReferenceEquals(Current, entry) || Current is null)
            {
                Current = result;
            }
        }
    }

    /// <summary>Stops a read in progress (the window owns the palette for its whole life; tests dispose it).</summary>
    public void Dispose()
    {
        StopReading();
        StopSearching();
    }

    private void StopReading()
    {
        _opensWhenRead = null;
        _reading?.Cancel();
        _reading?.Dispose();
        _reading = null;
    }
}
