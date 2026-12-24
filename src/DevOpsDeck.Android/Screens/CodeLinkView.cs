using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Code from another app's link, until its repository is known: then the folder or the file is in its place.</summary>
internal sealed class CodeLinkView : ScreenView
{
    private readonly Shell _shell;
    private readonly CodeLinkScreen _screen;
    private readonly CodeLinkPage _page;
    private readonly StackPanel _body;

    internal CodeLinkView(Shell shell, PhoneSession session, CodeLinkScreen screen)
    {
        _shell = shell;
        _screen = screen;
        _page = session.CodeLink(screen);
        Children.Add(ItemHeader.Build(shell, Ui.Text(_page.Repository, bold: true, wrap: false), _page.Repository, _page.Address));
        (var whole, _body) = Scrolled(_page.RefreshAsync);
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _page.Close();
    }

    private void Draw()
    {
        if (_page.Found is { } found && _shell.Navigation.Top == _screen)
        {
            _shell.Navigation.Replace(found);
            return;
        }

        List<Control> parts = [];
        if (_page.Trouble is { } trouble)
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind == TroubleKind.NoNetwork ? "Pull down to try again." : null)));
        }
        else if (_page.IsNotHere)
        {
            parts.Add(Part("not here", [], () => Ui.Banner(
                "This repository is not among those the app can show. It may be empty, disabled, or not one your token may read.",
                "Waiting",
                _page.Address is { } address ? Ui.Secondary("Open in the browser", () => _shell.OpenInBrowser(address), icon: "Icon.External") : null)));
        }
        else
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        if (_page.IsSlow)
        {
            parts.Add(Slow());
        }

        Fill(_body, parts);
    }
}
