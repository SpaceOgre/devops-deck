using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Pull requests: to review, and created by me.</summary>
internal sealed class ListsView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _rows;

    internal ListsView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        var header = Ui.Column(0, PlaceHeader.Build(shell, Place.PullRequests, _line), _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        var (whole, rows) = Scrolled(() => session.RefreshAsync(Place.PullRequests, pulled: true), ScrollWords.Heading);
        _rows = rows;
        Children.Add(whole.At(row: 1));
        session.Lists.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is PlaceScreen { Place: Place.PullRequests };

    internal override void Opened() => _ = _session.RefreshAsync(Place.PullRequests, pulled: false);

    internal override void Closed() => _session.Lists.Changed -= Draw;

    private void Draw()
    {
        var lists = _session.Lists;
        var at = lists.ReadAt(Place.PullRequests) is { } read ? Trouble.Clock(read, _session.Time) : null;
        _line.Line = lists.Line(Place.PullRequests);
        var trouble = lists.IsReading(Place.PullRequests) && at is null ? null : lists.TroubleOf(Place.PullRequests);
        Fill(_says, Says(lists.IsSlow(Place.PullRequests), trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, ListWords.Beside(trouble, at)))));

        Fill(_rows,
            Section("Needs my review", lists.ToReview, "Nothing waits for your review.", r => ItemRows.PullRequest(_shell, _session, r, withAuthor: true)),
            Section("Created by me", lists.Created, "You have no open pull requests.", r => ItemRows.PullRequest(_shell, _session, r, withAuthor: true)));
    }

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
