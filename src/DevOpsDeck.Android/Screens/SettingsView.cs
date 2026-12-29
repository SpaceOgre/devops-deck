using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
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

/// <summary>The projects, the token, links from other apps, how the app is protected, the theme, what the phone keeps, and leaving.</summary>
internal sealed class SettingsView : ScreenView
{
    private static readonly (ThemeChoice Theme, string Name)[] _themes =
        [(ThemeChoice.AsThePhone, "As the phone"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark")];

    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;
    private readonly PhoneSession _session;
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };
    private readonly ScrollViewer _scroll;

    // The heading over the switch "Change pull requests".
    private Control? _doHeading;

    // The screen was asked to begin at that switch, and has.
    private bool _wentToSwitch;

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
        _scroll = new ScrollViewer { Content = _rows };
        Children.Add(ScrollHandle.Over(_scroll).At(row: 1));
        app.Changed += Draw;
        app.Updates.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is SettingsScreen;

    // Once, after the rows have their places: a finger's own scrolling is not undone when the screen is shown again.
    internal override void Show(Screen screen)
    {
        if (screen is SettingsScreen { AtSwitch: true } && !_wentToSwitch)
        {
            _wentToSwitch = true;
            Dispatcher.UIThread.Post(
                () => _scroll.Offset = new Vector(0, _doHeading?.TranslatePoint(default, _rows)?.Y ?? 0),
                DispatcherPriority.Background);
        }
    }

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
        var changes = settings.Shown?.ChangePullRequests == true;
        var deploys = settings.Shown?.StartDeployments == true;
        var here = _app.Projects.HasSeveral ? $"What you can do in {_session.Saved.Project}" : "What you can do from here";
        var token = _session.Saved.UserName is { } person ? $"as {person}. {_app.Checking.Row}" : _app.Checking.Row;
        List<Control> rows =
        [
            Part("projects heading", [], () => Ui.Section("Projects")),
            .. _app.Projects.All.Select(p => Part($"project {p.Id}", [p], () => Project(p))),
            .. _app.Profiles.Waiting is { } waiting ? [Part("waiting profile", [waiting], () => Waiting(waiting))] : Array.Empty<Control>(),
            Part("add", [_app.Projects.CanAdd], () => ProjectSign.Add(_app)),
            Part("token heading", [], () => Ui.Section(_session.OrganisationName)),
            Part("check", [token], () => Ui.Setting("The token", token, Ui.Text("Check", colour: "Text.Accent"), $"The token, {token}. Check it", () => _ = _app.CheckTokenAsync())),
            Part("token", [], () => Ui.Setting("New token", "the old one stops being used", Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted"), "New token", _app.PasteNewToken)),
            Part("writing", [], () => Ui.Setting(
                "To comment, change a status or text, or approve", $"optional: {WriteScopes.WorkItems}, for comments on pull requests {WriteScopes.Threads}, and to approve or reject deployments {WriteScopes.Approvals} on the token. {WriteScopes.NotSeen}", null, "To comment, change a status or text, or approve", null)),
            Part("do heading", [here], () => _doHeading = Ui.Section(here)),
            Part("vote", [changes], () => Voting(changes)),
            .. _session.Team is not ({ Deployments: not null } or { Releases: not null }) && !deploys ? Array.Empty<Control>() : [Part("deploy", [deploys], () => Deploying(deploys))],
            Part("links heading", [], () => Ui.Section("Links")),
            Part("links", [LinkSetup.Under(links), LinkSetup.Button(links)], () => new LinksBlock(_shell, links)),
            Part("app heading", [], () => Ui.Section("This phone")),
            Part("fingerprint", [settings.AskFingerprint], () => Protection.Fingerprint(_shell, _app)),
            Part("explained", [], () => new LockExplained(_shell, _app)),
            Part("hide", [settings.HideContent], () => Ui.Switch(
                "Hide the content in recent apps", LockWords.Hide, settings.HideContent, () => _app.Set(s => s with { HideContent = !s.HideContent }))),
            Part("theme", [settings.Theme], () => ThemeRow(settings.Theme)),
            Part("lists", [settings.RememberLists], () => Ui.Switch(
                "Remember the lists", LockWords.UnderLists(settings.RememberLists), settings.RememberLists, () => _app.Set(s => s with { RememberLists = !s.RememberLists }))),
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

    private StackPanel Voting(bool isOn)
    {
        var block = new StackPanel();
        block.Children.Add(Ui.Switch(WriteScopes.ChangePullRequests, WriteScopes.ChangePullRequestsUnder, isOn, () => _app.Set(s => s.WithShown(p => p with { ChangePullRequests = !p.ChangePullRequests }))));
        block.Children.Add(isOn
            ? RunRows.Box($"Needs {WriteScopes.Code} on the token", [Ui.Small(WriteScopes.CodeWarning, "Text.Secondary")], StatusKind.Waiting)
            : Line("Off, nothing of this shows, and the token does not need it."));
        return block;
    }

    // Shown only for a project with deploy targets or versions, or where it is on.
    private StackPanel Deploying(bool isOn)
    {
        var block = new StackPanel();
        block.Children.Add(Ui.Switch(WriteScopes.StartDeployments, WriteScopes.StartDeploymentsUnder, isOn, () => _ = ToggleDeploymentsAsync()));
        block.Children.Add(RunRows.Box($"Needs {WriteScopes.Build} on the token", [Ui.Small(WriteScopes.BuildWarning, "Text.Secondary"), Ui.Small(WriteScopes.TagsNeed, "Text.Secondary")], StatusKind.Waiting));
        if (!isOn)
        {
            block.Children.Add(Line("Off, nothing of this shows, and the token does not need it."));
        }

        return block;
    }

    private async Task ToggleDeploymentsAsync()
    {
        if (_app.Settings.Shown?.StartDeployments == true)
        {
            _app.TurnDeploymentsOff();
        }
        else if (await _app.TurnDeploymentsOnAsync(() => MainActivity.Current is { } activity && PhoneUi.Fingerprint.IsPossible(activity)
            ? PhoneUi.Fingerprint.AskAsync(activity, $"Turn on {WriteScopes.StartDeployments}", _session.Saved.Project) : Task.FromResult(false)) is { } why)
        {
            _shell.Notice(why);
        }
    }

    private Control Project(ProjectRow project) => ProjectSign.Row(
        project, [project.Team, project.Profile], Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted"),
        $"{project.Name}, {project.Team}, {project.Profile}{(project.IsShown ? ", shown" : null)}", () => _shell.Navigation.Push(new ProjectScreen(project.Id)));

    // Of a version with one project, which showed it as not used.
    private Control Waiting(WaitingProfile profile)
    {
        var under = $"a team profile for {profile.Project}, which is not on this phone. It is used when you add that project";
        return Ui.Setting(profile.Name, under, Ui.Text("Remove", colour: "Text.Accent"), $"{profile.Name}, {under}. Remove the profile", _app.Profiles.RemoveWaiting);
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
