using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One changed file in one column, with its comments under their lines.</summary>
internal sealed class FileView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly FileScreen _screen;
    private readonly FilePage _page;
    private readonly CodeList _code;
    private readonly StackPanel _header = new();
    private readonly StackPanel _state = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _above = new();
    private readonly Border _footer = new();
    private readonly CodeTools _tools;
    private bool _wentToThread;

    internal FileView(Shell shell, PhoneSession session, FileScreen screen)
    {
        _shell = shell;
        _session = session;
        _screen = screen;
        _page = session.File(screen.PullRequestId, screen.Path);
        _code = new CodeList(Between);
        _tools = new CodeTools(_code, _page.Find);
        Children.Add(_header);
        Children.Add(new Panel { Children = { Pulled(_code, _page.RefreshAsync), _state } }.At(row: 1));
        Children.Add(Ui.Column(0, _tools, _footer).At(row: 2));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _page.Close();
    }

    private void Draw()
    {
        var (index, count) = (_page.Index, _page.Count);
        var pr = _page.PullRequest;
        Fill(_header,
            Part("bar", [index, count, pr.Address], () => ItemHeader.Build(
                _shell, index < 0 ? $"!{pr.Id}, a file" : $"!{pr.Id}, file {index + 1} of {count}", $"!{pr.Id} {pr.Title}", pr.Address)),
            Part("name", [_page.Diff.Value], Heading),
            _above);

        // Above what was read before, or in its place.
        var state = _page.Diff.Value is null ? _state : _above;
        Fill(state == _state ? _above : _state);
        List<Control> says = [];
        if (_page.Trouble is { } trouble && !_page.Diff.IsReading && !pr.Details.IsReading && !pr.Files.IsReading)
        {
            says.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind == TroubleKind.NoNetwork ? "Changes and files need one." : null)));
        }
        else if (_page.Diff.Value is null)
        {
            var slow = _page.Diff.IsSlow || pr.Details.IsSlow || pr.Files.IsSlow;
            says.Add(Part("reading", [slow], () => Line(slow ? "Azure DevOps is slow to answer, still reading" : "Reading")));
        }

        Fill(state, says);
        _code.Show(_page.Rows);
        if (_screen.ThreadId is { } thread && _page.Diff.Value is not null && !_wentToThread)
        {
            // Once, when it is there; after that the finger decides.
            _wentToThread = true;
            Dispatcher.UIThread.Post(() => _code.ScrollTo(r => r is ThreadRow { Thread.Id: var id } && id == thread), DispatcherPriority.Background);
        }

        _tools.IsVisible = _page.Rows.Any(r => r is CodeRow);
        _tools.Follow();

        // While something is looked for, the keyboard has the room.
        _footer.IsVisible = !_page.Find.IsOpen;
        _footer.Child = Part("footer", [index, count], Footer);
    }

    private Control Heading()
    {
        var path = _page.Path.TrimStart('/');
        var slash = path.LastIndexOf('/');
        var name = Ui.Text(path[(slash + 1)..], TextSize.Large, bold: true);
        AutomationProperties.SetHeadingLevel(name, 1);
        var facts = Ui.Wrapped();
        if (slash > 0)
        {
            facts.Children.Add(Ui.Small(path[..slash]));
        }

        if (_page.Diff.Value?.Diff is { } diff)
        {
            facts.Children.Add(Ui.Small($"+{diff.Added}", "Status.Succeeded.Foreground").Named($"{diff.Added} lines added"));
            facts.Children.Add(Ui.Small($"\u2212{diff.Removed}", "Status.Failed.Foreground").Named($"{diff.Removed} lines removed"));
        }

        return new Border { Child = Ui.Column(2, name, facts), Padding = new Thickness(Sizes.Edge, 0, Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    private Control Between(FileRow row) => row switch
    {
        GapRow gap => Wide(Ui.Flat(Ui.Small($"Show {gap.Count} unchanged lines", "Text.Accent"), () => _page.OpenGap(gap.Key))),
        ThreadRow thread => ThreadCard.Build(_shell, _session, _page.PullRequest, thread.Thread, thread.Where, null),
        NoteRow note => Ui.Padded(Ui.Small(note.Text), 6, 6),
        // A line of code is drawn by the list itself (CodeList).
        CodeRow => new Control(),
    };

    private static Control Wide(Control control)
    {
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        return control;
    }

    private Control Footer()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        grid.Children.Add(Move("Previous file", _page.Neighbour(-1)));
        grid.Children.Add(Wide(Ui.Flat(Ui.Small("All files", "Text.Secondary"), () =>
        {
            // Under it is the pull request, maybe with another tab: a file can be opened from a comment. A link opens it without one.
            if (_shell.Navigation.Stack is [.., PullRequestScreen pr, _] && pr.Id == _screen.PullRequestId)
            {
                _shell.Navigation.Back();
                _shell.Navigation.Replace(pr with { Tab = PullRequestTab.Files });
            }
            else
            {
                _shell.Navigation.Replace(new PullRequestScreen(_screen.PullRequestId, PullRequestTab.Files));
            }
        })).At(column: 1));
        grid.Children.Add(Move("Next file", _page.Neighbour(1)).At(column: 2));
        return new Border { Child = grid, BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");
    }

    private Control Move(string name, string? path)
    {
        var button = Ui.Flat(Ui.Small(name, path is null ? "Text.Disabled" : "Text.Primary"),
            () => _shell.Navigation.Replace(new FileScreen(_page.PullRequest.Id, path!)));
        button.IsEnabled = path is not null;
        return Wide(button);
    }
}
