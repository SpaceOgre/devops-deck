using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>My work (what waits for my approval, my failed runs, to review, mine, my work items) and Pull requests (to review, created by me).</summary>
internal sealed class ListsView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly Place _place;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _rows;

    internal ListsView(Shell shell, PhoneSession session, Place place)
    {
        _shell = shell;
        _session = session;
        _place = place;
        var header = Ui.Column(0, PlaceHeader.Build(shell, place, _line), _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        var (whole, rows) = Scrolled(() => session.RefreshAsync(place, pulled: true));
        _rows = rows;
        Children.Add(whole.At(row: 1));
        session.Lists.Changed += Draw;
        if (place == Place.MyWork)
        {
            session.MyRuns.Changed += Draw;
        }

        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is PlaceScreen { Place: var place } && place == _place;

    internal override void Opened() => _ = _session.RefreshAsync(_place, pulled: false);

    internal override void Closed()
    {
        _session.Lists.Changed -= Draw;
        _session.MyRuns.Changed -= Draw;
    }

    private void Draw()
    {
        var lists = _session.Lists;
        var at = lists.ReadAt(_place) is { } read ? Trouble.Clock(read, _session.Time) : null;
        _line.Line = lists.Line(_place);
        var trouble = lists.IsReading(_place) && at is null ? null : lists.TroubleOf(_place);
        Fill(_says, Says(lists.IsSlow(_place), trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
        {
            TroubleKind.NoNetwork when at is not null => $"These lists are from {at}. Descriptions, comments, changes and files need a network.",
            TroubleKind.NoNetwork => "Pull down to try again.",
            _ => null,
        }))));

        List<Control> parts =
        [
            Section("Needs my review", lists.ToReview, "Nothing waits for your review.", r => ItemRows.PullRequest(_shell, _session, r, withAuthor: true)),
            Section(_place == Place.MyWork ? "My pull requests" : "Created by me", lists.Created, "You have no open pull requests.",
                r => ItemRows.PullRequest(_shell, _session, r, withAuthor: _place == Place.PullRequests)),
        ];
        if (_place == Place.MyWork)
        {
            // On top, and only when there are any: what somebody or something waits for me with.
            var runs = _session.MyRuns;
            parts.InsertRange(0, new[]
            {
                Block("Waiting for my approval", runs.ShownApprovals, a => RunRows.Approval(_shell, _session, a), runs.ApprovalsFrom, runs.ApprovalsCut),
                Block("My runs that failed", runs.ShownFailed, r => RunRows.Run(_shell, _session, r), runs.FailedFrom),
            }.OfType<Control>());
            parts.Add(Section("My work items", lists.WorkItems, "You have no open work items in the current sprints.", r => ItemRows.WorkItem(_shell, r)));
            if (runs.ShownApprovals.Count == 0 && runs.ApprovalsCut is { } cut)
            {
                parts.Add(Part("cut", [cut], () => Line(cut)));
            }

            if (runs.Missing is { } missing)
            {
                parts.Add(Part("missing", [missing], () => Line(missing)));
            }
        }

        Fill(_rows, parts);
    }

    private Control? Block<T>(string name, IReadOnlyList<T> rows, Func<T, Control> row, params string?[] notes) =>
        rows.Count == 0 ? null : Part(name, [.. rows, .. notes], () =>
        {
            var section = new StackPanel { Children = { Ui.Section(name, Ui.Count(rows.Count)) } };
            section.Children.AddRange(notes.OfType<string>().Select(Line));
            section.Children.AddRange(rows.Select(row));
            return section;
        });

    private Control Section<T>(string name, Load<IReadOnlyList<T>> list, string none, Func<T, Control> row)
        where T : class =>
        Part(name, [list.Value, list.Value is null && list.IsReading, list.Trouble], () =>
        {
            var section = new StackPanel { Children = { Ui.Section(name, list.Value is { Count: > 0 } some ? Ui.Count(some.Count) : null) } };
            if (list.Value is null)
            {
                section.Children.Add(Line(list.IsReading ? "Reading" : list.Trouble is null ? "Not read yet" : "Could not be read."));
            }
            else if (list.Value.Count == 0)
            {
                section.Children.Add(Line(none));
            }

            section.Children.AddRange((list.Value ?? []).Select(row));
            return section;
        });
}
