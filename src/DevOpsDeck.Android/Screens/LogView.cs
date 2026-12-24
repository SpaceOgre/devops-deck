using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A step's log: plain lines, as those of a file. Nothing in it is a link or is drawn as anything but text.</summary>
internal sealed class LogView : ScreenView
{
    private readonly Shell _shell;
    private readonly LogScreen _screen;
    private readonly LogPage _page;
    private readonly PhoneSession _session;
    private readonly CodeList _lines = new(row => row is NoteRow note ? Ui.Padded(Ui.Small(note.Text), Sizes.Gap) : new Control());
    private readonly CodeTools _tools;
    private readonly StackPanel _header = new();
    private readonly StackPanel _state = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _above = new();

    internal LogView(Shell shell, PhoneSession session, LogScreen screen)
    {
        _shell = shell;
        _session = session;
        _screen = screen;
        _page = session.Log(screen);
        _tools = new CodeTools(_lines, _page.Find, "Find in log");
        Children.Add(_header);
        Children.Add(new Panel { Children = { Pulled(_lines, _page.RefreshAsync), _state } }.At(row: 1));
        Children.Add(_tools.At(row: 2));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var (place, run, log) = (_page.Place, _page.Run, _page.Log);
        Fill(_header,
            Part("bar", [run?.Name, place?.Name, _page.Address], () => ItemHeader.Build(
                _shell, run?.Name ?? "Log", place is null ? "Log" : $"{run?.Name}, {place.Name}", _page.Address)),
            Part("name", [place?.Name, place?.Job.Name], () => Heading(place?.Name ?? "Log", place?.Step is null ? null : place.Job.Name)),
            _above);

        // Above what was read before, or in its place.
        var state = log.Value is null ? _state : _above;
        Fill(state == _state ? _above : _state);
        List<Control> says = [];
        if (log is { Trouble: { } trouble, IsReading: false })
        {
            says.Add(Part("trouble", [trouble, log.ReadAt], () => TroubleBanner(trouble, trouble.Kind != TroubleKind.NoNetwork ? null
                : log.ReadAt is { } at ? $"This is from {Trouble.Clock(at, _session.Time)}." : "Pull down to try again.")));
        }
        else if (log.Value is null)
        {
            says.Add(Part("reading", [log.IsSlow], () => Line(log.IsSlow ? "Azure DevOps is slow to answer, still reading" : "Reading")));
        }

        Fill(state, says);
        _lines.Show(_page.Rows);
        _tools.IsVisible = _page.Rows.Any(r => r is CodeRow);
        _tools.Follow();
    }

    private static Border Heading(string name, string? job)
    {
        var title = Ui.Text(name, TextSize.Large, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var text = Ui.Column(2, title);
        if (job is not null)
        {
            text.Children.Add(Ui.Small(job));
        }

        return new Border { Child = text, Padding = new Thickness(Sizes.Edge, 0, Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }
}
