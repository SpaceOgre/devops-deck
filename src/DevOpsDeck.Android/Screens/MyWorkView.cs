using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>My work: four numbers that open the whole lists, what needs me, and what I work on (<see cref="MyWork"/>).</summary>
internal sealed class MyWorkView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _rows;

    private readonly Phone.Updates.NewsCard _news;

    internal MyWorkView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        var header = Ui.Column(0, PlaceHeader.Build(shell, Place.MyWork, _line), _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        _news = new(shell.Updates);
        var (whole, rows) = Scrolled(() => session.RefreshAsync(Place.MyWork, pulled: true), ScrollWords.Heading);
        _rows = rows;
        Children.Add(whole.At(row: 1));
        session.Lists.Changed += Draw;
        session.MyRuns.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is PlaceScreen { Place: Place.MyWork };

    internal override void Opened()
    {
        if (_news.Opened(IsAtTop))
        {
            Draw();
        }

        _ = _session.RefreshAsync(Place.MyWork, pulled: false);
    }

    internal override void Closed()
    {
        _session.Lists.Changed -= Draw;
        _session.MyRuns.Changed -= Draw;
    }

    private bool IsAtTop => _rows.Parent is ScrollViewer { Offset.Y: <= 0 };

    private void Draw()
    {
        _ = _news.Opened(IsAtTop);
        var lists = _session.Lists;
        var at = lists.ReadAt(Place.MyWork) is { } read ? Trouble.Clock(read, _session.Time) : null;
        _line.Line = lists.Line(Place.MyWork);
        var trouble = lists.IsReading(Place.MyWork) && at is null ? null : lists.TroubleOf(Place.MyWork);
        Fill(_says, Says(lists.IsSlow(Place.MyWork), trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, ListWords.Beside(trouble, at)))));

        var page = MyWork.Of(_session);
        var runs = _session.MyRuns;
        List<Control> parts = [];
        if (_news.Offer is { } news)
        {
            parts.Add(Part("news", [news.Version], () => News(news)));
        }

        parts.AddRange(
        [
            Part("numbers", [.. page.Numbers], () => Numbers(page.Numbers)),
            Part("needs", [page.Count, page.OrMore], () => Ui.Section("Needs you", page.Count > 0 ? $"{Ui.Count(page.Count)}{(page.OrMore ? "+" : null)}" : null)),
        ]);
        foreach (var (note, name) in new[] { (runs.ApprovalsFrom is { } a ? $"Approvals: {a}" : null, "approvals from"), (runs.FailedFrom is { } f ? $"Failed runs: {f}" : null, "failed from"), (runs.ApprovalsCut, "cut"), (runs.Missing, "missing"), (page.NotChecked, "not checked") })
        {
            if (note is not null)
            {
                parts.Add(Part(name, [note], () => Line(note)));
            }
        }

        var index = 0;
        foreach (var line in page.Lines)
        {
            parts.Add(Part($"need {index++}", [line], () => Need(line)));
        }

        if (page.Nothing is { } nothing)
        {
            parts.Add(Part("nothing", [nothing], () => Line(nothing)));
        }

        parts.Add(Part("working", [page.WorkingCount], () => Ui.Section("Working on", page.WorkingCount is > 0 and var n ? Ui.Count(n) : null)));
        parts.AddRange(page.Working.Select(w => Part($"item {w.Id}", [w], () => ItemRows.WorkItem(_shell, w))));
        if (page.WorkingSays is { } says)
        {
            parts.Add(Part("working says", [says], () => Line(says)));
        }

        if (page.WorkingCount - page.Working.Count is > 0 and var more)
        {
            parts.Add(Part("more working", [more], () => More($"{Ui.Count(more)} more", new MyListScreen(MyList.WorkItems, WorkFilter.Working))));
        }

        Fill(_rows, parts);
    }

    private Control Need(NeedLine line) => line switch
    {
        NeedApproval approval => RunRows.Approval(_shell, _session, approval.Approval),
        NeedRun run => RunRows.Run(_shell, _session, run.Run),
        NeedMine mine => Mine(mine),
        NeedReview review => Review(review.Pull),
        NeedMore more => More(more.Words, new MyListScreen(more.List)),
    };

    private Control Mine(NeedMine need)
    {
        var pr = need.Pull;
        var second = Ui.Wrapped(Ui.Small($"!{pr.Id}."), Ui.Small(need.Reason, RunRows.Colour(need.Status)));
        second.ItemSpacing = Sizes.SmallGap;
        return Ui.ListRow(Ui.StatusIcon(need.Status), Ui.Text(pr.Title, bold: true), second,
            $"Pull request {pr.Id}, {pr.Title}, yours, {need.Reason}", () => _shell.Navigation.Push(new PullRequestScreen(pr.Id)));
    }

    private Control Review(PullRequestRow pr)
    {
        var words = $"!{pr.Id} {pr.Author}";
        Control second = pr.CreatedAt is { } opened
            ? new AgeText(opened, _session.Time, age => $"{words}, {(age == "now" ? "just now" : $"{age} ago")}", "Text.Muted")
            : Ui.Small(words);
        return Ui.ListRow(Ui.StatusIcon(StatusKind.Waiting), Ui.Text(pr.Title, bold: true), second,
            $"Pull request {pr.Id}, {pr.Title}, by {pr.Author}, waits for your review", () => _shell.Navigation.Push(new PullRequestScreen(pr.Id)));
    }

    private Control More(string words, MyListScreen screen)
    {
        var row = new DockPanel { HorizontalSpacing = Sizes.Gap };
        var sign = Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Accent");
        DockPanel.SetDock(sign, Dock.Right);
        row.Children.Add(sign);
        row.Children.Add(Ui.Text(words, colour: "Text.Accent"));
        return Ui.RowOf(row, $"{words}, opens the list", () => _shell.Navigation.Push(screen));
    }

    // A tap on it opens About; the cross puts it away for this version, and the dot on Settings stays.
    private Border News(Phone.Updates.PhoneOffer offer)
    {
        var title = UpdateWords.IsOut(offer.Version);
        var words = Ui.Column(2, Ui.Text(title, bold: true), Ui.Small(Phone.Updates.PhoneUpdateWords.CardUnder, "Text.Secondary"));
        var open = Ui.Flat(words, () => _shell.Navigation.Push(new AboutScreen()), $"{title}, {Phone.Updates.PhoneUpdateWords.CardUnder}");
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Left;
        var close = Ui.Flat(Ui.Icon("Icon.Close", colour: "Text.Secondary"), PutAway, $"Put away the notice about version {offer.Version}");
        close.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(open);
        grid.Children.Add(close.At(column: 1));
        return new Border
        {
            Child = grid,
            Margin = new Thickness(Sizes.Edge, Sizes.Gap),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
        }.Token(Border.BorderBrushProperty, "Text.Accent").Token(Border.BackgroundProperty, "Surface.Raised");

        void PutAway()
        {
            _news.PutAway();
            Draw();
        }
    }

    private Control Numbers(IReadOnlyList<MyNumber> numbers)
    {
        var boxes = new NumberBoxes();
        foreach (var number in numbers)
        {
            var text = number.Count is { } count ? $"{Ui.Count(count)}{(number.OrMore ? "+" : null)}" : "–";
            var spoken = number.Count is null ? $"{number.Name}: not read" : $"{number.Name}: {Ui.Count(number.Count.Value)}{(number.OrMore ? " or more" : null)}";
            var button = Ui.Flat(NumberBoxes.Box(text, number.Name), () => _shell.Navigation.Push(new MyListScreen(number.List)), $"{spoken}, opens the list");
            button.Padding = default;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            boxes.Children.Add(button);
        }

        return Ui.Padded(boxes, Sizes.Gap, Sizes.SmallGap);
    }
}
