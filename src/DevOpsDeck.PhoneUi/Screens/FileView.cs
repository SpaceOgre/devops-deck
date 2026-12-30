using Avalonia;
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
    private readonly CodeBar _bar;
    private readonly ContentControl _viewed = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private (int Version, ChangedFile File, string Name)? _viewedDrawn;
    private bool _wentToThread;

    internal FileView(Shell shell, PhoneSession session, FileScreen screen)
    {
        _shell = shell;
        _session = session;
        _screen = screen;
        _page = session.File(screen.PullRequestId, screen.Path);
        _page.ShowWhole(shell.WholeFile);
        _code = new CodeList(Between);
        _bar = new CodeBar(shell, _code, _page.Find);
        _header.Children.AddRange([_bar.Top, _above]);
        _bar.Top.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                ShowViewed();
            }
        };
        Children.Add(_header);
        Children.Add(new Panel { Children = { _code.Handled(Pulled(_code, _page.RefreshAsync)), _state } }.At(row: 1));
        Children.Add(new StackPanel { Children = { _viewed, _bar.Bottom } }.At(row: 2));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override void Opened()
    {
        _page.ShowWhole(_shell.WholeFile);
        _ = _page.OpenAsync();
    }

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _page.Close();
    }

    private void Draw()
    {
        var pr = _page.PullRequest;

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

        if (_page.Diff.Value is not null && pr.Marks is { IsRead: true } marks && _page.File is { } file && marks.StateOf(file) == FileViewedState.ChangedSinceViewed)
        {
            says.Add(Part("changed", [], () => Ui.Banner(ViewedViews.Changed, "Waiting")));
        }

        Fill(state, says);
        ShowViewed();
        _code.Show(_page.Rows);
        if (_screen.ThreadId is { } thread && _page.Diff.Value is not null && !_wentToThread)
        {
            // Once, when it is there; after that the finger decides.
            _wentToThread = true;
            Dispatcher.UIThread.Post(() => _code.ScrollTo(r => r is ThreadRow { Thread.Id: var id } && id == thread), DispatcherPriority.Background);
        }

        ShowBar();
    }

    // Only for a file that is there to look at.
    private ViewedTool? Viewed() =>
        _page.Diff.Value is not null && _page.PullRequest is { Marks: { IsRead: true } marks, Files.Value: { } files } && _page.File is { } file
            ? ViewedViews.Of(marks, files.Shown, file, path => _shell.Navigation.Replace(new FileScreen(_page.PullRequest.Id, path)))
            : null;

    // Under the file while the bar is in two rows; drawn anew only when it says another thing, so it keeps the focus.
    private void ShowViewed()
    {
        var tool = CodeBarRules.IsOneRow(_bar.Top.Bounds.Width) ? null : Viewed();
        if (tool is null || _page.PullRequest.Marks is not { } marks || _page.File is not { } file)
        {
            (_viewed.Content, _viewedDrawn) = (null, null);
        }
        else if (_viewedDrawn != (marks.Version, file, tool.Name))
        {
            _viewedDrawn = (marks.Version, file, tool.Name);
            _viewed.Content = ViewedViews.Button(tool);
        }
    }

    private void ShowBar()
    {
        var pr = _page.PullRequest;
        var (name, folder, path) = CodeBarWords.Path(_page.Path);
        var diff = _page.Diff.Value?.Diff;
        var (previous, next) = (_page.Neighbour(-1), _page.Neighbour(1));
        var title = $"!{pr.Id} {pr.Title}";
        _bar.Show(new CodeBarState(name, path, folder, CodeBarWords.BackTo(pr.Id), title, title, pr.Address)
        {
            Viewed = Viewed(),
            Added = diff?.Added,
            Removed = diff?.Removed,
            Files = new FilePlace(_page.Index, _page.Count, Move(previous), Move(next), AllFiles),
            IsWhole = _page.IsWhole,
            ShowWhole = whole =>
            {
                _shell.ShowWholeFiles(whole);
                _page.ShowWhole(whole);
            },
        });

        Action? Move(string? to) => to is null ? null : () => _shell.Navigation.Replace(new FileScreen(pr.Id, to));
    }

    private void AllFiles()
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
}
