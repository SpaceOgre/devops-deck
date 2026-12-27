using Avalonia.Automation;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;
#if FIXTURES
using DevOpsDeck.Phone.Fixtures;
#endif

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Links from other apps, the connection, how the app is protected, the theme, what the phone keeps, and leaving.</summary>
internal sealed class SettingsView : ScreenView
{
    private static readonly (ThemeChoice Theme, string Name)[] _themes =
        [(ThemeChoice.AsThePhone, "As the phone"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark")];

    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;
    private readonly PhoneSession _session;
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };

    internal SettingsView(Shell shell, Phone.PhoneApp app, PhoneSession session)
    {
        _shell = shell;
        _app = app;
        _session = session;
        var title = Ui.Text("Settings", TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var header = Ui.Column(0, Ui.BackButton(app.Back), Ui.Padded(title));
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        Children.Add(new ScrollViewer { Content = _rows }.At(row: 1));
        app.Changed += Draw;
        app.Updates.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is SettingsScreen;

    // Also when the app is back from Android's page.
    internal override void Opened() => Draw();

    internal override void Closed()
    {
        _app.Changed -= Draw;
        _app.Updates.Changed -= Draw;
    }

    private void Draw()
    {
        var settings = _app.Settings;
        var links = LinkState.Now();
        List<Control> rows =
        [
            Part("links heading", [], () => Ui.Section("Links")),
            Part("links", [LinkSetup.Under(links), LinkSetup.Button(links)], () => new LinksBlock(_shell, links)),
            Part("connection heading", [], () => Ui.Section("Connection")),
            Part("connection", [], Connection),
            Part("check", [_app.Checking.Row], () => Ui.Setting(
                "Check the token", _app.Checking.Row, Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted"), $"Check the token, {_app.Checking.Row}", () => _ = _app.CheckTokenAsync())),
            Part("token", [], () => Ui.Setting("New token", "the old one stops being used", Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted"), "New token", _app.PasteNewToken)),
            Part("writing", [], () => Ui.Setting(
                "To comment, change a status or text, or approve", $"optional: {WriteScopes.WorkItems}, for comments on pull requests {WriteScopes.Threads}, and to approve or reject deployments {WriteScopes.Approvals} on the token. {WriteScopes.NotSeen}", null, "To comment, change a status or text, or approve", null)),
            Part("do heading", [], () => Ui.Section("What you can do from here")),
            Part("vote", [settings.ChangePullRequests], () => Voting(settings.ChangePullRequests)),
            Part("profile heading", [], () => Ui.Section("Team profile")),
            Part("profile", [_app.Profile, _app.ProfileRefusal], Profile),
            Part("app heading", [], () => Ui.Section("This app")),
            Part("fingerprint", [settings.AskFingerprint], () => Protection.Fingerprint(_shell, _app)),
            Part("explained", [], () => new LockExplained(_shell, _app)),
            Part("hide", [settings.HideContent], () => Ui.Switch(
                "Hide the content in recent apps", LockWords.Hide, settings.HideContent, () => _app.Set(s => s with { HideContent = !s.HideContent }))),
            Part("theme", [settings.Theme], () => ThemeRow(settings.Theme)),
            Part("lists", [settings.RememberLists], () => Ui.Switch(
                "Remember the lists", "titles and states, to start fast, comments and texts that are not sent, and changes without an answer. Off, an app that Android stops while it sends does not say at its next start what may have been changed", settings.RememberLists, () => _app.Set(s => s with { RememberLists = !s.RememberLists }))),
            Part("disconnect", [_app.IsDisconnecting], () => new DisconnectBlock(_app)),
        ];
#if FIXTURES
        rows.Add(Part("pretend", [Host.Invented.Pretends], Pretending));
        rows.Add(Part("stored", [], Stored));
        rows.Add(Part("pretend version", [PretendVersion.Chosen], () => PretendVersion.Row(_app)));
#endif
        rows.Add(Part("about", [_app.Updates.State.Offer?.Version], About));
        Fill(_rows, rows);
    }

    // The last row: what the app is, its licences and its pages.
    private Control About()
    {
        var version = $"version {_app.Environment.Version}";
        if (_app.Updates.State.Offer is { } offer)
        {
            version = $"{version}, {offer.Version} is out";
        }

        return Ui.Setting(
            $"About {AboutWords.Name}", version, Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted"),
            $"About {AboutWords.Name}, {version}", () => _shell.Navigation.Push(new AboutScreen()));
    }

    private Control Connection()
    {
        var saved = _session.Saved;
        return Ui.Setting(
            $"{saved.Project}, {saved.Team}",
            saved.UserName is { } person ? $"{_session.OrganisationName}, as {person}" : _session.OrganisationName,
            Ui.Text("Change", colour: "Text.Accent"),
            "Change the project and team",
            _app.ChooseProject);
    }

    private StackPanel Voting(bool isOn)
    {
        var block = new StackPanel();
        block.Children.Add(Ui.Switch(WriteScopes.ChangePullRequests, WriteScopes.ChangePullRequestsUnder, isOn, () => _app.Set(s => s with { ChangePullRequests = !s.ChangePullRequests })));
        block.Children.Add(isOn
            ? RunRows.Box($"Needs {WriteScopes.Code} on the token", [Ui.Small(WriteScopes.CodeWarning, "Text.Secondary")], StatusKind.Waiting)
            : Line("Off, nothing of this shows, and the token does not need it."));
        return block;
    }

    // A file exported on the computer, read once: Android's own list of files opens, and nothing is sent.
    private StackPanel Profile()
    {
        var block = new StackPanel();
        if (_app.ProfileRefusal is { } refusal)
        {
            var banner = Ui.Banner(refusal, "Failed");
            AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Polite);
            block.Children.Add(banner);
        }

        if (_app.Profile is not { } profile)
        {
            block.Children.Add(Ui.Setting("No profile", TeamProfile.Offer, Ui.Text("Choose", colour: "Text.Accent"), "Choose a team profile", Choose));
            return block;
        }

        if (profile.Problem is { } problem)
        {
            block.Children.Add(Ui.Banner($"{problem} It is not used.", "Waiting"));
        }

        var under = string.Join('\n', new[] { profile.Has, profile.From(_session.Time) }.OfType<string>());
        block.Children.Add(Ui.Setting(profile.Name, under, Ui.Text("Replace", colour: "Text.Accent"), $"{profile.Name}, {under}. Replace the team profile", Choose));
        block.Children.Add(Ui.Setting("Remove the profile", "from this phone only", null, "Remove the team profile", _app.RemoveProfile));
        return block;

        static void Choose() => MainActivity.Current?.ChooseProfile();
    }

    private Control ThemeRow(ThemeChoice chosen) => Ui.Setting(
        "Theme", null, Ui.Picker("Theme", _themes, _themes.First(t => t.Theme == chosen), t => t.Name, t => _app.Set(s => s with { Theme = t.Theme })), "Theme", null);

#if FIXTURES
    private static Control Pretending() => Ui.Setting(
        "Pretend", "this build only", Ui.Picker("Pretend", Enum.GetValues<Pretend>(), Host.Invented.Pretends, p => p.ToString(), p => Host.Invented.Pretends = p), "Pretend", null);

    private static StackPanel Stored()
    {
        var column = new StackPanel();
        column.Children.Add(Ui.Setting("What is stored of the token", "this build only", null, "Show what is stored of the token", () => _ = ShowAsync()));
        return column;

        async Task ShowAsync()
        {
            var stored = await Task.Run(Host.Stored);
            if (column.Children.Count > 1)
            {
                column.Children.RemoveAt(1);
            }

            column.Children.Add(Ui.Padded(Ui.Small(stored, "Text.Secondary"), Sizes.Gap));
        }
    }
#endif
}
