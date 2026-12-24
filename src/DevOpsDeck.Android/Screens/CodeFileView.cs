using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A file of a repository on a branch: the lines as in a pull request's file, without changes and comments.</summary>
internal sealed class CodeFileView : ScreenView
{
    private readonly Shell _shell;
    private readonly CodeFileScreen _screen;
    private readonly CodeFilePage _page;
    private readonly CodeList _code = new(row => row is NoteRow note ? Ui.Padded(Ui.Small(note.Text), Sizes.Gap) : new Control());
    private readonly CodeTools _tools;
    private readonly StackPanel _header = new();
    private readonly StackPanel _state = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _above = new();

    internal CodeFileView(Shell shell, PhoneSession session, CodeFileScreen screen)
    {
        _shell = shell;
        _screen = screen;
        _page = session.CodeFile(screen);
        _tools = new CodeTools(_code, _page.Find);
        Children.Add(_header);
        Children.Add(new Panel { Children = { Pulled(_code, _page.RefreshAsync), _state } }.At(row: 1));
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
        var (name, folder) = CodePaths.Split(_page.Path);
        var repository = _page.RepositoryName;
        Fill(_header,
            Part("bar", [repository, _page.Address], () => ItemHeader.Build(
                _shell, repository is null ? _page.Branch : $"{repository}, {_page.Branch}", repository is null ? name : $"{repository}, {name}", _page.Address)),
            Part("name", [], () => Heading(name, folder)),
            _above);

        // Above what was read before, or in its place.
        var file = _page.File;
        var state = file.Value is null ? _state : _above;
        Fill(state == _state ? _above : _state);
        List<Control> says = [];
        if (_page.Trouble is { } trouble && !file.IsReading)
        {
            says.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind == TroubleKind.NoNetwork && file.Value is null ? "Pull down to try again." : null)));
        }
        else if (file.Value is null)
        {
            says.Add(Part("reading", [file.IsSlow], () => Line(file.IsSlow ? "Azure DevOps is slow to answer, still reading" : "Reading")));
        }

        Fill(state, says);
        _code.Show(_page.Rows);
        _tools.IsVisible = _page.Rows.Any(r => r is CodeRow);
        _tools.Follow();
    }

    private static Control Heading(string name, string folder)
    {
        var title = Ui.Text(name, TextSize.Large, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var text = Ui.Column(2, title);
        if (folder.Length > 0)
        {
            text.Children.Add(Ui.Small(folder));
        }

        return new Border { Child = text, Padding = new Thickness(Sizes.Edge, 0, Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }
}
