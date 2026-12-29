using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Updates;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the app is: its version, a newer one, its pages on GitHub, its licences and what leaves the phone.</summary>
internal sealed class AboutView : ScreenView
{
    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };

    internal AboutView(Shell shell, Phone.PhoneApp app)
    {
        _shell = shell;
        _app = app;
        var title = Ui.Text("About", TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var header = Ui.Column(0, Ui.BackButton(app.Back), Ui.Padded(title));
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        Children.Add(ScrollHandle.Over(new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }).At(row: 1));
        app.Updates.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is AboutScreen;

    // What "looked today" says changes with the day.
    internal override void Opened() => Draw();

    internal override void Closed() => _app.Updates.Changed -= Draw;

    private void Draw()
    {
        var environment = _app.Environment;
        var updates = _app.Updates;
        var state = updates.State;
        var build = environment.Build;
        var chevron = () => (Control)Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted");
        List<Control> parts = [Part("head", [], Head)];
        if (state.Problem != PhoneUpdateProblem.None)
        {
            parts.Add(Part("problem", [state.Problem], () => Problem(state.Problem)));
        }

        if (state.Offer is { } offer)
        {
            parts.Add(Part("offer", [offer], () => Offer(offer)));
        }

        var note = PhoneUpdateWords.VersionNote(state, environment.Time);
        if (state.Ability == PhoneUpdateAbility.Looks)
        {
            parts.Add(Part("look", [updates.Looks], () => Ui.Switch(
                UpdateWords.LookForNewVersions, PhoneUpdateWords.LookUnder, updates.Looks, () => updates.SetLook(!updates.Looks))));
            parts.Add(Part("version", [note, state.IsLooking], () => Version(note, state.IsLooking)));
        }
        else
        {
            var version = state.Ability == PhoneUpdateAbility.OwnBuild ? UpdateWords.BuiltFromSource(build.Version) : build.Title;
            parts.Add(Part("version", [note], () => Row(version, note, chevron(), () => _shell.OpenInBrowser(UpdateAddresses.Releases))));
        }

        parts.AddRange(
        [
            Part("new", [], () => Row(AboutWords.WhatIsNew, AboutWords.OnGitHub, chevron(), () => _shell.OpenInBrowser(ProjectAddresses.WhatIsNew(build.Version, environment.IsRelease)))),
            Part("source", [], () => Row(AboutWords.SourceCode, AboutWords.SourceCodeUnder, chevron(), () => _shell.OpenInBrowser(ProjectAddresses.Repository))),
            Part("report", [], () => Row(AboutWords.Report, AboutWords.ReportUnder, chevron(), () => _shell.OpenInBrowser(ProjectAddresses.NewIssue))),
            Part("licences", [], () => Row(AboutWords.Licences, AboutWords.LicencesUnder, chevron(), () => _shell.Navigation.Push(new LicencesScreen()))),
            Part("copy", [], () => Row(AboutWords.Copy, $"version, commit, {Host.Device.Window.System}, phone model", null, () => Host.Device.Texts.Copy($"{AboutWords.Name} version details", environment.VersionDetails))),
            Part("leaves heading", [], () => Ui.Section(AboutWords.LeavesPhone)),
            Part("leaves", [], () => Ui.Padded(Ui.Column(Sizes.SmallGap, Ui.Text(AboutWords.PhoneSends), Ui.Small(AboutWords.PhoneAlso)), Sizes.IconGap, Sizes.Edge)),
        ]);
        Fill(_rows, parts);
    }

    private Control Head()
    {
        var name = Centred(Ui.Text(AboutWords.Name, TextSize.Heading, bold: true));
        AutomationProperties.SetHeadingLevel(name, 2);
        var build = _app.Environment.Build;
        var version = Centred(Ui.Text(build.CommitText is { } commit ? $"{build.Title} · {commit}" : build.Title));
        var head = Ui.Column(Sizes.SmallGap, Ui.Logo(Sizes.AboutLogo), name, version, Centred(Ui.Small(AboutWords.Unofficial, "Text.Secondary")));
        return new Border { Child = head, Padding = new Thickness(Sizes.Edge, Sizes.Gap, Sizes.Edge, Sizes.Edge), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    private static Control Problem(PhoneUpdateProblem problem)
    {
        var (title, detail) = problem switch
        {
            PhoneUpdateProblem.NoAnswer => (UpdateWords.NoAnswerTitle, UpdateWords.NoAnswer),
            PhoneUpdateProblem.NotTrusted => (UpdateWords.NotTrustedTitle, UpdateWords.NotTrusted),
            PhoneUpdateProblem.NotReadable => (UpdateWords.NotReadableTitle, UpdateWords.NotReadable),
            PhoneUpdateProblem.None => (string.Empty, string.Empty),
        };
        return Ui.Banner(detail, "Waiting", lead: $"{title}.");
    }

    // What is new is text from outside the app: it is only shown, never read as markup.
    private Control Offer(PhoneOffer offer)
    {
        var title = Ui.Text(UpdateWords.IsOut(offer.Version), TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 2);
        var card = Ui.Column(Sizes.Gap, title, Ui.Small(UpdateWords.Have(_app.Environment.Version, offer.Size), "Text.Secondary"));
        foreach (var line in offer.New)
        {
            card.Children.Add(Ui.Beside(Ui.Text("•", colour: "Text.Secondary"), Ui.Text(line)));
        }

        card.Children.Add(Ui.Primary(PhoneUpdateWords.Download, () => _shell.DownloadInBrowser(offer.Download)));
        var all = Ui.Flat(Ui.Text(UpdateWords.Everything(offer.Version), colour: "Text.Accent"), () => _shell.OpenInBrowser(offer.Page), UpdateWords.Everything(offer.Version));
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.Padding = new Thickness(0, Sizes.Gap);
        card.Children.Add(all);
        return new Border
        {
            Child = card,
            Margin = new Thickness(Sizes.Edge, Sizes.Gap),
            Padding = new Thickness(Sizes.Edge, Sizes.IconGap, Sizes.Edge, Sizes.Gap),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
        }.Token(Border.BorderBrushProperty, "Text.Accent").Token(Border.BackgroundProperty, "Surface.Raised");
    }

    private Control Version(string note, bool isLooking)
    {
        var look = Ui.Secondary(UpdateWords.LookNow, () => _ = _app.Updates.LookNowAsync());
        look.IsEnabled = !isLooking;
        var row = Ui.Setting(_app.Environment.Build.Title, Lowered(note), look, _app.Environment.Build.Title, null);
        AutomationProperties.SetLiveSetting(row, AutomationLiveSetting.Polite);
        return row;
    }

    // The words under a title start small, as the settings' do; a name such as GitHub keeps its capital.
    private static string Lowered(string under) =>
        under.StartsWith("GitHub", StringComparison.Ordinal) ? under : char.ToLowerInvariant(under[0]) + under[1..];

    private static Control Row(string title, string under, Control? right, Action tap)
    {
        under = Lowered(under);
        return Ui.Setting(title, under, right, $"{title}, {under}", tap);
    }

    private static TextBlock Centred(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center;
        text.HorizontalAlignment = HorizontalAlignment.Center;
        return text;
    }
}
