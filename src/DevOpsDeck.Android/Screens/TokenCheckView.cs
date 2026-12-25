using Avalonia.Automation;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The check of the stored token (<see cref="TokenCheckPage"/>).</summary>
internal sealed class TokenCheckView : ScreenView
{
    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;
    private readonly StackPanel _body = new() { MaxWidth = Sizes.Reading };

    internal TokenCheckView(Shell shell, Phone.PhoneApp app)
    {
        _shell = shell;
        _app = app;
        var title = Ui.Text("Check the token", TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var header = Ui.Column(0, Ui.BackButton(app.Back), Ui.Padded(title));
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        Children.Add(new ScrollViewer { Content = _body }.At(row: 1));
        app.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is TokenCheckScreen;

    internal override void Opened() => Draw();

    internal override void Closed() => _app.Changed -= Draw;

    private void Draw()
    {
        var page = _app.Checking;
        var (banner, title, under) = (page.Banner, page.Title, page.Under);
        var reads = page.Reads;
        var writes = page.Writes;
        var (checking, refused, extend) = (page.IsChecking, page.IsRefused, page.CanExtend);
        List<Control> parts = [];
        if (banner is not null)
        {
            parts.Add(Part("banner", [banner], () => Ui.Padded(
                Ui.Banner(banner.Text, banner.IsRefusal ? "Failed" : "Waiting", lead: banner.Lead + ".", icon: banner.IsRefusal ? "Icon.Phone.Key" : null), Sizes.Gap, Sizes.Gap)));
        }

        if (refused)
        {
            parts.Add(Part("paste", [], () => Button(Ui.Primary("Paste a new token", _app.PasteNewToken))));
        }

        // Over an older result, as after a failure: the button is by what it is about.
        if (page.IsLastCheck || refused || title is null)
        {
            parts.Add(Again(page, checking));
        }

        if (title is not null || under is not null)
        {
            parts.Add(Part("head", [title, under], () => Head(title, under)));
        }

        if (reads.Count > 0)
        {
            if (!page.IsLastCheck)
            {
                parts.Add(Part("reads heading", [], () => Ui.Section("Reads")));
            }

            parts.AddRange(reads.Select(r => Part("read " + r.Name, [r], () => Read(r))));
        }

        if (extend)
        {
            parts.Add(Part("extend", [], () => Ui.Padded(
                Ui.Banner("You can change what this one may do on its page in Azure DevOps. Then check it again here.", "Waiting", lead: "No new token is needed."), Sizes.IconGap, Sizes.Gap)));
            if (_app.TokenPage is { } address)
            {
                parts.Add(Part("page", [address], () => Button(Ui.Primary("Open the token page", () => _shell.OpenInBrowser(address), icon: "Icon.External"))));
            }
        }

        if (writes.Count > 0)
        {
            parts.Add(Part("writes heading", [], () => Ui.Section("Writes")));
            parts.AddRange(writes.Select(w => Part("write " + w.Name, [w], () => Written(w))));
            parts.Add(Part("why", [], () => Ui.Padded(
                Ui.Small("Azure DevOps does not say what a token may write, so the app only knows what it has done."), Sizes.IconGap, Sizes.Gap)));
        }

        if (!page.IsLastCheck && !refused && title is not null)
        {
            parts.Add(Again(page, checking));
        }

        Fill(_body, parts);
    }

    private Control Again(TokenCheckPage page, bool checking) => Part("again", [checking], () =>
    {
        var button = Ui.Secondary(checking ? "Checking" : "Check again", () => _ = page.CheckAsync());
        button.IsEnabled = !checking;
        return Button(button);
    });

    private static Control Button(Button button)
    {
        button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        return Ui.Padded(button, Sizes.SmallGap, Sizes.Gap);
    }

    private static Control Head(string? title, string? under)
    {
        var column = Ui.Column(2);
        if (title is not null)
        {
            var words = Ui.Text(title, bold: true);
            AutomationProperties.SetHeadingLevel(words, 2);
            column.Children.Add(words);
        }

        if (under is not null)
        {
            var line = Ui.Small(under);
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
            column.Children.Add(line);
        }

        return Ui.Padded(column, Sizes.IconGap, Sizes.Gap);
    }

    private static Control Read(CheckLine line)
    {
#pragma warning disable CS8524 // A number without a name is none.
        var (icon, state) = line.State switch
        {
            PartState.Works => (Ui.StatusIcon(StatusKind.Succeeded), "works"),
            PartState.Missing => (Ui.StatusIcon(StatusKind.Failed), "missing"),
            PartState.Without => (Ui.Icon("Icon.Neutral", colour: "Text.Muted"), "not in this token"),
            PartState.Unknown => (Ui.Icon("Icon.Neutral", colour: "Text.Muted"), "not known"),
        };
#pragma warning restore CS8524
        return Row(icon, line.Name, state, line.Detail, line.State == PartState.Missing ? "Status.Failed.Foreground" : "Text.Muted");
    }

    private static Control Written(WriteLine line)
    {
#pragma warning disable CS8524 // A number without a name is none.
        var icon = line.State switch
        {
            WriteState.Worked => Ui.StatusIcon(StatusKind.Succeeded),
            WriteState.Refused => Ui.StatusIcon(StatusKind.Failed),
            WriteState.NotTried => Ui.Icon("Icon.Neutral", colour: "Text.Muted"),
        };
#pragma warning restore CS8524
        return Row(icon, line.Name, line.Under, line.Under, "Text.Muted");
    }

    private static Control Row(Control icon, string name, string state, string? under, string colour)
    {
        var words = Ui.Column(2, Ui.Text(name));
        if (under is not null)
        {
            words.Children.Add(Ui.Small(under, colour));
        }

        var said = under is null || under == state ? $"{name}: {state}" : $"{name}: {state}. {under}";
        return Ui.RowOf(Ui.Beside(icon, words), said, null).Named(said);
    }
}
