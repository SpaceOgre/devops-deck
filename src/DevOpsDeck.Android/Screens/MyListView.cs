using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One whole list of My work, on a page of its own; back returns to My work where it was.</summary>
internal sealed class MyListView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly MyList _list;
    private readonly StackPanel _says = new();
    private readonly StackPanel _rows;
    private WorkFilter _filter;

    internal MyListView(Shell shell, PhoneSession session, MyListScreen screen)
    {
        _shell = shell;
        _session = session;
        _list = screen.List;
        _filter = screen.Work;
        var title = _list switch
        {
            MyList.ToReview => "To review",
            MyList.Mine => "My pull requests",
            MyList.WorkItems => "My work items",
            MyList.FailedRuns => "My failed runs",
            MyList.Approvals => "Waiting for my approval",
        };
        var header = Ui.Column(0, ItemHeader.Build(shell, title, title, session.MyListAddress(_list)), _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        var (whole, rows) = Scrolled(() => session.RefreshAsync(Place.MyWork, pulled: true), ScrollWords.Heading);
        _rows = rows;
        Children.Add(whole.At(row: 1));
        session.Lists.Changed += Draw;
        session.MyRuns.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is MyListScreen { List: var list } && list == _list;

    internal override void Show(Screen screen)
    {
        if (screen is MyListScreen { Work: var work } && work != _filter)
        {
            _filter = work;
            Draw();
        }
    }

    internal override void Opened() => _ = _session.RefreshAsync(Place.MyWork, pulled: false);

    internal override void Closed()
    {
        _session.Lists.Changed -= Draw;
        _session.MyRuns.Changed -= Draw;
    }

    private void Draw()
    {
        var lists = _session.Lists;
        var runs = _session.MyRuns;
        var (readAt, isReading) = _list switch
        {
            MyList.ToReview => (lists.ToReview.ReadAt, lists.ToReview.IsReading),
            MyList.Mine => (lists.Created.ReadAt, lists.Created.IsReading),
            MyList.WorkItems => (lists.WorkItems.ReadAt, lists.WorkItems.IsReading),
            MyList.FailedRuns => (runs.Failed.ReadAt, runs.Failed.IsReading),
            MyList.Approvals => (runs.Approvals.ReadAt, runs.Approvals.IsReading),
        };
        var at = readAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var trouble = isReading && at is null ? null : lists.TroubleOf(Place.MyWork);
        var said = at is not null ? $"Updated {at}" : isReading ? "Reading" : "Not read yet";
        Fill(_says, [.. Says(lists.IsSlow(Place.MyWork), trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, ListWords.Beside(trouble, at)))),
            Part("read", [said], () => Ui.Padded(Ui.Small(said), 0, Sizes.SmallGap))]);

        Fill(_rows, _list switch
        {
            MyList.ToReview => Rows(lists.ToReview.Value?.OrderBy(p => p.CreatedAt ?? DateTimeOffset.MaxValue).ThenBy(p => p.Id).ToList(),
                lists.ToReview.IsReading, lists.ToReview.Trouble, "Nothing waits for your review.", p => Part($"pull {p.Id}", [p], () => ItemRows.PullRequest(_shell, _session, p, withAuthor: true))),
            MyList.Mine => Rows(lists.Created.Value?.Select(p => MyWork.InMyList(p, MyWork.IsNow(lists.Created))).ToList(),
                lists.Created.IsReading, lists.Created.Trouble, "You have no open pull requests.",
                p => Part($"pull {p.Id}", [p], () => ItemRows.PullRequest(_shell, _session, p, withAuthor: false))),
            MyList.WorkItems => WorkItems(),
            MyList.FailedRuns => Runs(Rows(runs.Failed.Value is null || runs.Failed.Trouble?.Kind == TroubleKind.MissingScope ? null : runs.ShownFailed,
                runs.Failed.IsReading, runs.Failed.Trouble, "None of your runs failed.", r => Part($"run {r.Id}", [r], () => RunRows.Run(_shell, _session, r))), runs.FailedFrom, null,
                MyWork.OnlySoMany(_list, runs.ShownFailed.Count)),
            MyList.Approvals => Runs(Rows(runs.Approvals.Value is null || runs.Approvals.Trouble?.Kind == TroubleKind.MissingScope ? null : runs.ShownApprovals,
                runs.Approvals.IsReading, runs.Approvals.Trouble, "Nothing waits for your approval.", a => Part($"approval {a.Id}", [a], () => RunRows.Approval(_shell, _session, a))), runs.ApprovalsFrom, runs.ApprovalsCut,
                MyWork.OnlySoMany(_list, runs.ShownApprovals.Count)),
        });
    }

    private IReadOnlyList<Control> Runs(IReadOnlyList<Control> rows, string? from, string? cut, string? last)
    {
        var notes = new[] { from, cut, _session.MyRuns.Missing }.OfType<string>().Select(n => Part($"note {n}", [n], () => Line(n)));
        return last is null ? [.. notes, .. rows] : [.. notes, .. rows, Part("only so many", [last], () => Line(last))];
    }

    private IReadOnlyList<Control> Rows<T>(IReadOnlyList<T>? rows, bool isReading, Trouble? trouble, string none, Func<T, Control> row)
    {
        if (rows is null)
        {
            var says = isReading ? "Reading" : trouble is null ? "Not read yet" : "Could not be read.";
            return [Part("no rows", [says], () => Line(says))];
        }

        return rows.Count == 0 ? [Part("empty", [none], () => Line(none))] : [.. rows.Select(row)];
    }

    private IReadOnlyList<Control> WorkItems()
    {
        var load = _session.Lists.WorkItems;
        var all = load.Value;
        var known = all is not null && all.All(w => w.IsStarted is not null);
        var chosen = _filter switch
        {
            WorkFilter.Working => all?.Where(w => w.IsStarted == true).ToList(),
            WorkFilter.NotStarted => all?.Where(w => w.IsStarted == false).ToList(),
            WorkFilter.All => all,
        };
        var rows = Rows(chosen, load.IsReading, load.Trouble, _filter switch
        {
            WorkFilter.Working => known ? "You are not working on anything." : "Pull down to read which you work on.",
            WorkFilter.NotStarted => known ? "Everything here is started." : "Pull down to read which are not started.",
            WorkFilter.All => "You have no open work items in the current sprints.",
        }, w => Part($"item {w.Id}", [w], () => ItemRows.WorkItem(_shell, w)));
        if (all is null)
        {
            return rows;
        }

        var chips = Part("chips", [_filter, all, known], () => Ui.Padded(Ui.Wrapped(
            Chip("All", all.Count, WorkFilter.All),
            Chip("Working on", known ? all.Count(w => w.IsStarted == true) : null, WorkFilter.Working),
            Chip("Not started", known ? all.Count(w => w.IsStarted == false) : null, WorkFilter.NotStarted)), Sizes.SmallGap, Sizes.SmallGap));
        return [chips, .. rows];
    }

    private Control Chip(string name, int? count, WorkFilter filter) =>
        Ui.Chip(count is { } n ? $"{name} {Ui.Count(n)}" : name, _filter == filter, () => _shell.Navigation.Replace(new MyListScreen(_list, filter)));
}
