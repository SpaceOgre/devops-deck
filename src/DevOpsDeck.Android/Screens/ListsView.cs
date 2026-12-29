using Avalonia.Controls;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Pull requests: mine (to review, and created by me) or all active ones, as filtered.</summary>
internal sealed class ListsView : ScreenView
{
    // About a row's height: a project can have hundreds, and only those near the screen are drawn.
    private const double RowHeight = 64;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly PhoneLists _lists;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly Border _tabs = new();

    // Each tab has a column of its own, and so keeps its place.
    private readonly Tab _mine;
    private readonly Tab _everyone;

    internal ListsView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _lists = session.Lists;
        var header = Ui.Column(0, PlaceHeader.Build(shell, Place.PullRequests, _line), _says, _tabs);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        _mine = NewTab(2);
        _everyone = NewTab(1);
        _lists.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is PlaceScreen { Place: Place.PullRequests };

    internal override void Opened() => _ = _session.RefreshAsync(Place.PullRequests, pulled: false);

    internal override void Closed() => _lists.Changed -= Draw;

    private Tab NewTab(int sections)
    {
        var (whole, content) = Scrolled(() => _session.RefreshAsync(Place.PullRequests, pulled: true), ScrollWords.Heading);
        var scroll = (ScrollViewer)content.Parent!;
        Children.Add(whole.At(row: 1));
        return new Tab(whole, content, scroll, [.. Enumerable.Range(0, sections).Select(_ => LazyRows(scroll, RowHeight))]);
    }

    private void Draw()
    {
        var at = _lists.ReadAt(Place.PullRequests) is { } read ? Trouble.Clock(read, _session.Time) : null;
        _line.Line = _lists.Line(Place.PullRequests);
        var trouble = _lists.IsReading(Place.PullRequests) && at is null ? null : _lists.TroubleOf(Place.PullRequests);
        Fill(_says, Says(_lists.IsSlow(Place.PullRequests), trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, ListWords.Beside(trouble, at)))));

        var (shown, filter) = (_lists.Tab, _lists.Filter);
        _tabs.Child = Part("tabs", [shown, filter.IsEmpty], () => Ui.TabsAndFilter(["Mine", "All active"], (int)shown, Choose, !filter.IsEmpty,
            () => _shell.Navigation.Push(new PullFilterSheet())));

        _mine.Whole.IsVisible = shown == PullTab.Mine;
        _everyone.Whole.IsVisible = shown == PullTab.AllActive;
        var tab = shown == PullTab.Mine ? _mine : _everyone;
        // Another filter begins at the top; the same one, read again, stays where it is.
        if (tab.Of != filter)
        {
            (tab.Of, tab.Scroll.Offset) = (filter, default);
        }

        Fill(tab.Content, shown == PullTab.Mine ? Mine() : Everyone());
    }

    private void Choose(int index)
    {
        _lists.Show((PullTab)index);
        _ = _session.RefreshAsync(Place.PullRequests, pulled: false);
    }

    private List<Control> Mine()
    {
        var (review, created) = (_lists.ToReview, _lists.Created);
        var parts = Above("mine");
        // Both read, nothing left of them, and nothing that could not be looked at.
        var isNoneLeft = !_lists.Filter.IsEmpty && _lists.NotFiltered == 0 && review.Value is { } toReview && created.Value is { } mine
            && _lists.Filtered(toReview).Count + _lists.Filtered(mine).Count == 0;
        if (isNoneLeft)
        {
            parts.Add(NoneLeft("mine"));
        }

        Section(parts, "Needs my review", review, _mine.Rows[0], "Nothing waits for your review.", isNoneLeft);
        Section(parts, "Created by me", created, _mine.Rows[1], "You have no open pull requests.", isNoneLeft);
        return parts;
    }

    private void Section(List<Control> parts, string name, Load<IReadOnlyList<PullRequestRow>> list, RowsPanel<LazyPart> panel, string none, bool isLeftOut)
    {
        var rows = isLeftOut || list.Value is not { } all ? [] : _lists.Filtered(all);
        // A list that is left out of the page is empty: it would go on drawing its rows while the page is scrolled.
        panel.Show([.. rows.Select(r => Row(name, r))]);
        if (isLeftOut)
        {
            return;
        }

        var count = list.Value is not { Count: > 0 } some ? null
            : _lists.Filter.IsEmpty ? Ui.Count(some.Count) : $"{Ui.Count(rows.Count)} of {Ui.Count(some.Count)}";
        parts.Add(Part(name, [count], () => Ui.Section(name, count)));
        var words = list.Value is null ? list.IsReading ? "Reading" : list.Trouble is null ? "Not read yet" : "Could not be read."
            : list.Value.Count == 0 ? none
            : rows.Count == 0 && _lists.NotFiltered == 0 ? "Nothing here matches the filter."
            : null;
        if (words is not null)
        {
            parts.Add(Part($"{name} words", [words], () => Line(words)));
        }

        parts.Add(panel);
    }

    private List<Control> Everyone()
    {
        var load = _lists.AllActive;
        var parts = Above("all");
        var all = load.Value?.Rows ?? [];
        var rows = _lists.Filtered(all);
        var panel = _everyone.Rows[0];
        panel.Show([.. rows.Select(r => Row("all", r))]);
        if (load.Value is null)
        {
            var words = load.IsReading ? "Reading" : load.Trouble is null ? "Not read yet" : "Could not be read.";
            parts.Add(Part("all words", [words], () => Line(words)));
            return parts;
        }

        if (load.Value.IsCut)
        {
            var cut = _lists.Filter.IsEmpty ? LoadPullRequests.AllActiveCutWords : $"{LoadPullRequests.AllActiveCutWords} The filter only looks at these.";
            parts.Add(Part("cut", [cut], () => Line(cut)));
        }

        if (all.Count == 0)
        {
            parts.Add(Part("all none", [], () => Line("No pull request is active.")));
        }
        else if (rows.Count == 0 && _lists.NotFiltered == 0)
        {
            parts.Add(NoneLeft("all"));
        }
        else
        {
            var name = _lists.Filter.IsEmpty
                ? all.Count == 1 ? "1 pull request" : $"{Ui.Count(all.Count)} pull requests"
                : $"{Ui.Count(rows.Count)} of {Ui.Count(all.Count)}";
            parts.Add(Part("all count", [name], () => Ui.Section(name)));
            parts.Add(panel);
        }

        return parts;
    }

    // What stands above a tab's rows: what is filtered by, and what the filter could not look at.
    private List<Control> Above(string tab)
    {
        List<Control> parts = [];
        if (_lists.Filter.IsEmpty)
        {
            return parts;
        }

        var chips = _lists.Filter.Chips(_lists.ReadForTab, _session.Saved.UserName);
        parts.Add(Part($"{tab} chips", [_lists.Filter, string.Join('\n', chips.Select(c => c.Label))], () =>
            Ui.RemovableChips(chips.Select(c => (c.Label, (Action)(() => _lists.Show(c.Without)))))));
        if (_lists.NotFiltered is > 0 and var count)
        {
            var (are, them) = count == 1 ? ("is", "it") : ("are", "them");
            var words = $"{Ui.Count(count)} from an earlier read {are} not shown until read again: the filter cannot look at {them}."
                + (_lists.IsReading(Place.PullRequests) ? "" : " Pull down to read again.");
            parts.Add(Part($"{tab} stored", [words], () => Line(words)));
        }

        return parts;
    }

    private Control NoneLeft(string tab) => Part($"{tab} none left", [], () =>
    {
        var remove = Ui.Secondary("Remove the filter", () => _lists.Show(PullFilter.None));
        return Ui.Column(0, Line("Nothing matches the filter."), Ui.Padded(remove, Sizes.Gap));
    });

    private LazyPart Row(string section, PullRequestRow row) =>
        new($"{section} {row.Id}", [row], () => ItemRows.PullRequest(_shell, _session, row, withAuthor: true));

    private sealed class Tab(Control whole, StackPanel content, ScrollViewer scroll, RowsPanel<LazyPart>[] rows)
    {
        public Control Whole { get; } = whole;

        public StackPanel Content { get; } = content;

        public ScrollViewer Scroll { get; } = scroll;

        public RowsPanel<LazyPart>[] Rows { get; } = rows;

        /// <summary>The filter its place is of.</summary>
        public PullFilter Of { get; set; } = PullFilter.None;
    }
}
