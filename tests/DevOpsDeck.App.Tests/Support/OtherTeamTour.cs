using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>One place of the app: a page and what is done on it, by the names of <c>--action</c>.</summary>
/// <param name="Name">What it is called in a failure.</param>
/// <param name="Page">The page.</param>
/// <param name="Actions">Each is started once the one before it has settled.</param>
internal sealed record TourStop(string Name, string Page, params string[] Actions)
{
    /// <summary>Whether the last action opens something over the page: a dialog, the text for Claude or the palette.</summary>
    public bool OverThePage { get; init; }
}

/// <summary>
/// Every page and pane the second invented team (fixtures/other-team) has, opened one after the other: the view models in
/// <c>OtherTeamTests</c>, the window in <c>OtherTeamWindowTests</c>. A new page or pane gets a stop here.
/// </summary>
internal static class OtherTeamTour
{
    /// <summary>The stops, in the order they are visited in one shell.</summary>
    public static readonly IReadOnlyList<TourStop> Stops =
    [
        new("home", "home"),
        new("home, a failed run", "home", "select-failed-run"),
        new("home, an approval", "home", "select-approval"),
        new("pull requests, mine", "pullrequests", "view:all", "select-pull-request:6101", "tab:overview"),
        new("pull requests, comments", "pullrequests", "select-pull-request:6101", "tab:comments"),
        new("pull requests, files", "pullrequests", "select-pull-request:6101", "tab:files"),
        new("pull requests, commits", "pullrequests", "select-pull-request:6101", "tab:commits"),
        new("pull requests, to review", "pullrequests", "select-pull-request:6102", "tab:overview"),
        new("sprints, everyone", "sprints", "view:sprints", "scope:everyone", "expand-all", "select-work-item:4190"),
        new("sprints, a custom type", "sprints", "view:sprints", "select-work-item:6020"),
        new("sprints, a defect", "sprints", "view:sprints", "select-work-item:6021"),
        new("sprints, a chore", "sprints", "view:sprints", "select-work-item:6011"),
        new("sprints, the discussion", "sprints", "view:sprints", "select-work-item:6010", "tab:discussion"),
        new("backlog", "sprints", "view:backlog", "expand-all", "select-work-item:6040", "tab:overview"),
        new("backlog, a level of the team's own", "sprints", "level:Initiatives", "select-work-item:6005"),
        new("backlog, another level with its finished items", "sprints", "level:Themes", "show-finished"),
        new("backlog, the choice of level", "sprints", "level:Requirements", "levels") { OverThePage = true },
        new("plan", "sprints", "view:plan"),
        new("runs", "pipelines", "view:runs", "scope:everyone", "select-run:6202", "tab:stages"),
        new("a run's tests", "pipelines", "select-run:6202", "tab:tests"),
        new("a run's coverage", "pipelines", "select-run:6202", "tab:coverage"),
        new("a waiting run", "pipelines", "select-run:6203", "tab:stages"),
        new("a job's log", "pipelines", "select-run:6202", "open-failed-job"),
        new("pipelines", "pipelines", "view:pipelines", "select-pipeline:62"),
        new("the library", "pipelines", "view:library", "select-group:31", "select-variable:rounding"),
        new("editing a variable group", "pipelines", "view:library", "select-group:31", "edit", "set:rounding=half-up", "review") { OverThePage = true },
        new("a theme beside", "sprints", "view:sprints", "open-beside:workitem:6002"),
        new("a pull request beside", "sprints", "open-beside:pullrequest:6103"),
        new("a run beside", "sprints", "open-beside:pipelinerun:6201"),
        new("an approval beside", "sprints", "open-beside:approval:5a3c1e00-0000-4000-8000-00000000a620"),
        new("a help topic beside", "sprints", "open-beside:help:team-profile"),
        new("the dialog for a new requirement", "sprints", "hide-side", "focus:list", "level:Requirements", "new-story") { OverThePage = true },
        new("the dialog for a new initiative", "sprints", "level:Initiatives", "new-story") { OverThePage = true },
        new("the choice of a sprint to move to", "sprints", "view:sprints", "select-work-item:6010", "move-to-sprint") { OverThePage = true },
        new("the dialog that moves a requirement", "sprints", "view:sprints", "select-work-item:6010", "move-to-sprint:Sprint 24") { OverThePage = true },
        new("the dialog that edits a requirement", "sprints", "view:sprints", "select-work-item:6010", "edit") { OverThePage = true },
        new("the dialog that edits a check of a type of its own", "sprints", "view:sprints", "select-work-item:6020", "edit") { OverThePage = true },
        new("the dialog of an approval", "home", "select-approval", "approve-deployment") { OverThePage = true },
        new("the dialog that votes", "pullrequests", "select-pull-request:6102", "approve") { OverThePage = true },
        new("the dialog that sets auto-complete, which asks how to merge", "pullrequests", "select-pull-request:6101", "autocomplete") { OverThePage = true },
        new("the dialog of a new run", "pipelines", "view:pipelines", "run-pipeline:61") { OverThePage = true },
        new("the dialog that tags the commit of a run", "pipelines", "view:runs", "scope:everyone", "select-run:6202", "new-tag") { OverThePage = true },
        new("the dialog of a new tag", "wiki", "palette:New tag", "palette-enter", "name:ship/2026.50", "repository:ledger-service") { OverThePage = true },
        new("the text for Claude", "sprints", "view:sprints", "select-work-item:6020", "send-to-claude") { OverThePage = true },
        new("the palette", "sprints", "palette-level:all") { OverThePage = true },
        new("wiki", "wiki", "open-page:/Ledger/Rounding"),
        new("a wiki page that is written", "wiki", "open-page:/Ledger/Rounding", "edit-wiki-page", "write:\\nInvented."),
        new("the dialog that saves it", "wiki", "save-wiki-page") { OverThePage = true },
        new("the dialog of a new wiki page", "wiki", "close-wiki-editor", "new-wiki-page") { OverThePage = true },
        new("a wiki page beside", "sprints", "open-beside:wikipage:Billing-Engine.wiki//%2FLedger%2FRounding"),
        new("settings, general", "settings", "tab:general"),
        new("settings, pages", "settings", "tab:pages"),
        new("settings, notifications", "settings", "tab:notifications"),
        new("settings, connection", "settings", "tab:connection"),
        new("settings, team profile", "settings", "tab:profile"),
        new("settings, Claude", "settings", "tab:claude"),
        new("settings, folders", "settings", "tab:localfolders"),
        new("settings, about", "settings", "tab:about"),
        new("connect", "connect"),
    ];

    /// <summary>What the same team has more with a profile of five environments (fixtures/five-environments): a shell of its own.</summary>
    public static readonly IReadOnlyList<TourStop> EnvironmentStops =
    [
        new("deployments", "deployments"),
        new("a target with a run on its way", "deployments", "select-target:payments-gateway/Integration testing"),
        new("a target whose last run failed", "deployments", "select-target:payments-gateway/Acceptance for partners"),
        new("a target that waits", "deployments", "select-target:ledger-service/Live"),
        new("a target nothing was deployed to", "deployments", "select-target:archive-viewer/Live"),
    ];

    /// <summary>Whether something is open over the page.</summary>
    public static bool HasDialog(MainWindowViewModel shell) =>
        shell.Services.Actions.IsConfirming || shell.Services.Claude.IsOpen || shell.Palette.IsOpen
        || shell.CurrentPage is SprintsViewModel { Levels.IsOpen: true };

    /// <summary>Closes what a stop left open over the page: a dialog, the text for Claude, the palette. Nothing is sent.</summary>
    public static void CloseDialogs(MainWindowViewModel shell)
    {
        shell.Services.Actions.Cancel();
        shell.Services.Claude.Close();
        shell.Palette.Close();
        if (shell.CurrentPage is SprintsViewModel sprints)
        {
            sprints.Levels.IsOpen = false;
        }
    }
}
