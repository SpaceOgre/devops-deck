using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>
/// Every confirm dialog, opened in the real window on the fixtures. With Show technical details off it says in plain words
/// what will happen and holds no address, method, JSON or GUID anywhere (text, tooltip or accessible name); with it on,
/// the same open dialog also shows the request. A type that builds an <see cref="ActionRequest"/> and is neither a case
/// here nor listed as having no dialog fails the test.
/// </summary>
public partial class ConfirmDialogPlainWordsTests
{
    private sealed record Case(string Name, Type[] Covers, string Page, string[] Open, string[] Facts)
    {
        // For a dialog no --action opens from the fixtures: built here from what the page holds.
        public Func<MainWindowViewModel, Task>? Ask { get; init; }
    }

    // Sent at once, or sending nothing and run at once (Copy, Open in browser), so there is no dialog to check.
    // ResolveThread and ReactivateThread only call ThreadStatusChange, which is a case.
    private static readonly Type[] _withoutDialog =
    [
        typeof(CopyPullRequest), typeof(CopyPipelineRun), typeof(CopyWorkItem), typeof(OpenDeployTarget), typeof(OpenVersion),
        typeof(DevOpsDeck.App.Features.PullRequests.OpenInBrowser), typeof(OpenPipelineRunInBrowser), typeof(OpenWorkItemInBrowser),
        typeof(AddCommentReaction), typeof(CommentReactionRequest), typeof(RemoveCommentReaction),
        typeof(LikeComment), typeof(RemoveCommentLike), typeof(MakePriority), typeof(RemovePriority),
        typeof(ResolveThread), typeof(ReactivateThread), typeof(ReorderBacklogStory), typeof(OpenTokensPage), typeof(DevOpsDeck.App.Features.Wiki.WikiActions),
        typeof(DevOpsDeck.App.Features.Pipelines.Library.LibraryActions),
    ];

    // Dialogs that send nothing to Azure DevOps.
    private static readonly Type[] _withoutScope = [typeof(Disconnect), typeof(ClearCache), typeof(RemoveNotificationRegistration)];

    private static readonly string[] _askOnly = ["move a planned story now", "exit with an unsent plan", "discard the plan", "discard a wiki text"];

    private static readonly bool[] _offAndOn = [false, true];

    private static readonly Case[] _cases =
    [
        new("vote", [typeof(VotePullRequest)], "pullrequests", ["select-pull-request:4821", "approve"], ["!4821", "orders-api · "]),
        new("set auto-complete", [typeof(SetAutoComplete)], "pullrequests", ["select-pull-request:4809", "autocomplete"], ["!4809", "Merge strategy: "]),
        new("set auto-complete, how to merge asked", [typeof(SetAutoComplete)], "pullrequests", ["select-pull-request:4809"],
            ["!4809", "Merge strategy", "Squash commit", "All commits become one new commit on main.", "nor a team profile"])
        {
            // The fixtures' profile decides it, so the dialog is asked for here without one.
            Ask = shell =>
            {
                var (connection, pr) = Selected(shell);
                var without = new ActiveConnection(connection.Http, connection.Project, connection.ProjectId, connection.Team, connection.TeamId);
                var action = SetAutoComplete.Create(without, pr, Guid.NewGuid(), AutoCompleteDefaults.Default, null) with { Name = PullRequestActions.SetAutoComplete.Name };
                _ = shell.Services.Actions.RunAsync(action);
                action.Form!.Fill("merge-strategy:squash");
                return Task.CompletedTask;
            },
        },
        new("cancel auto-complete", [typeof(CancelAutoComplete)], "pullrequests", ["select-pull-request:4821", "cancel-autocomplete"], ["!4821", "orders-api · "]),
        new("mark as draft", [typeof(MarkPullRequestAsDraft)], "pullrequests", ["select-pull-request:4821", "mark-draft"], ["!4821", "orders-api · "]),
        new("publish", [typeof(PublishPullRequest)], "pullrequests", ["select-draft", "publish"], ["Publish"]),
        new("reactivate pull request", [typeof(ReactivatePullRequest)], "pullrequests", ["filter:abandoned=yes", "select-pull-request:4779", "reactivate"], ["!4779", "into main"]),
        new("comment", [typeof(AddPullRequestComment)], "pullrequests", ["select-pull-request:4821", "tab:comments", "new-comment", "comment:Looks fine"], ["!4821", "orders-api · "]),
        new("reply", [typeof(ReplyToThread)], "pullrequests", ["select-pull-request:4821", "tab:comments", "reply", "comment:Done"], ["!4821", "orders-api · "]),
        new("edit a comment", [typeof(EditPullRequestComment)], "pullrequests", ["select-pull-request:4821", "tab:comments", "edit-comment:9:2", "comment:No, a lock"],
            ["Edit your comment on !4821?", "orders-api · ", "Azure DevOps shows that it was edited."]),
        new("edit the description", [typeof(EditPullRequestDescription)], "pullrequests", ["select-pull-request:4821", "edit-description", "comment:Shorter"],
            ["Edit the description of !4821?", "orders-api · ", "of 4,000 characters"]),
        new("line comment", [typeof(AddPullRequestLineComment)], "pullrequests", ["select-pull-request:4821", "open-file:src/Export/RetryBudget.cs", "line:2", "comment-on-line", "comment:Needed?"],
            ["!4821 · orders-api", "src/Export/RetryBudget.cs, line 2", "using System.Collections.Concurrent;"]),
        new("publish a draft", [typeof(PublishDrafts)], "pullrequests", ["select-pull-request:4821", "tab:comments", "new-comment", "comment:Invented draft", "save-draft", "publish-drafts"],
            ["!4821", "New comment on the pull request", "Invented draft", "Everyone who can see"]),
        new("thread of unknown status", [typeof(ThreadStatusChange)], "pullrequests", ["select-pull-request:4821"], ["!4821", "orders-api · "])
        {
            Ask = async shell =>
            {
                var (connection, pr) = Selected(shell);
                var thread = (await LoadPullRequestConversation.ThreadsAsync(connection, pr, CancellationToken.None)).Single(t => t.Id == 1);
                _ = shell.Services.Actions.RunAsync(ResolveThread.Create(connection, new ThreadSubject(pr, thread with { Status = ThreadStatus.Unknown }), null));
            },
        },
        new("flag as a new reviewer", [typeof(FlagPullRequest)], "pullrequests", ["select-pull-request:4821"], ["!4821", "optional reviewer"])
        {
            Ask = shell =>
            {
                var (connection, pr) = Selected(shell);
                _ = shell.Services.Actions.RunAsync(FlagPullRequest.Flag(connection, pr, Guid.NewGuid(), null));
                return Task.CompletedTask;
            },
        },
        new("re-queue", [typeof(RequeueCheck)], "pullrequests", ["select-pull-request:4809", "requeue-check:1"], ["!4809"]),
        new("make a check optional", [typeof(MakeCheckOptional)], "pullrequests", ["select-pull-request:4826"], ["Work item linking", "!4826"])
        {
            Ask = shell =>
            {
                var detail = (PullRequestDetailViewModel)((IPanePage)shell.CurrentPage!).SubjectContent!;
                _ = detail.Checks.MakeOptionalEntryCommand.ExecuteAsync(detail.Checks.Entries.Single(c => c.Row.Name == "Work item linking"));
                return Task.CompletedTask;
            },
        },
        new("approve a deployment", [typeof(ApproveDeployment), typeof(AnswerApproval)], "home", ["select-approval", "approve-deployment"], ["Deploy to ", " · "]),
        new("reject a deployment", [typeof(RejectDeployment)], "home", ["select-approval", "reject-deployment"], ["Deploy to ", " · "]),
        new("approve for someone else", [typeof(ApproveDeployment)], "deployments", ["select-other-approval", "approve-deployment"], ["your own name", " · "]),
        new("cancel a run", [typeof(CancelPipelineRun)], "home", ["select-running-run", "cancel-run"], [" · "]),
        new("rerun failed jobs", [typeof(RerunFailedJobs), typeof(RerunGuards)], "home", ["select-failed-run", "rerun-failed"], [" · "]),
        new("run new", [typeof(RunPipeline)], "pipelines", ["run-pipeline:41", "branch:feature/retry-policy", "variable:runIntegrationTests=true", "check"],
            ["feature/retry-policy", "runIntegrationTests = \"true\""]),
        new("edit a variable group", [typeof(EditVariableGroup), typeof(GroupEditing)], "pipelines",
            ["view:library", "select-group:4", "edit", "set:Region=south", "add:Invented.Name=15", "add-secret:Api.Key", "review"],
            ["Change shared?", "also in Web Shop", "A run that has started may not get them", "cannot be undone", "north", "south", "Invented.Name", "a secret, not shown", "changed only in the browser", "3 variables"]),
        new("tag a version", [typeof(DevOpsDeck.App.Features.Releases.TagVersion)], "releases", ["select-version:v2.9.0", "tag-version", "message:Invented message"],
            ["the tag v2.9.0 in orders-api", "\"Round order totals per line\" of main", "with the message \"Invented message\"", "Pipelines that start on a new tag will start", "10 commits since v2.8.0", "orders-api · Prod: runs v2.7.1"]),
        new("save a wiki page", [typeof(DevOpsDeck.App.Features.Wiki.WikiEditing)], "wiki",
            ["open-page:/How we work/On call/When an alert comes", "edit-wiki-page", "write:\\nInvented line", "save-wiki-page"],
            ["When an alert comes in Sample-Project.wiki", "Everyone who reads the wiki sees it at once.", "1 line added", "Invented line"]),
        new("discard a wiki text", [typeof(DevOpsDeck.App.Features.Wiki.WikiEditing)], "wiki",
            ["open-page:/How we work/On call/When an alert comes", "edit-wiki-page", "write:\\nInvented line", "close-wiki-editor", "discard-wiki-text"],
            ["When an alert comes", "deleted from this computer. It cannot be brought back. The wiki stays as it is."]),
        new("tag any commit", [typeof(DevOpsDeck.App.Features.GitTags.NewGitTag), typeof(DevOpsDeck.App.Features.GitTags.TagContext)], "home",
            ["palette:New tag", "palette-enter", "repository:docs-site", "name:docs-2026.12"],
            ["the tag docs-2026.12 in docs-site", "\"Say where the operations guide went\" of main", "without a message", "Pipelines that start on a new tag will start. docs-2026.11 started docs-site CI."]),
        new("deploy", [typeof(DeployToTarget)], "deployments", ["select-target:orders-api/Prod", "deploy", "mode:Hotfix", "check"], ["orders-api", "Prod", "Hotfix"]),
        new("deploy a branch", [typeof(DeployToTarget)], "deployments", ["select-target:orders-api/Test", "deploy", "mode:Trial", "branch:feature/export-retry", "check"],
            ["feature/export-retry @ 3f9c2ab", "Latest commit of feature/export-retry: Keep the budget per tenant (3f9c2ab) by Alex Example", "This commit is what is deployed.", "a branch has no version"]),
        new("redeploy", [typeof(RedeployTarget)], "deployments", ["select-target:orders-api/Prod", "redeploy"], ["orders-api", "Prod"]),
        new("roll back", [typeof(RollBackTarget)], "deployments", ["select-target:orders-api/Prod", "roll-back"], ["orders-api", "Prod"]),
        new("new user story", [typeof(NewStory)], "sprints",
            ["view:backlog", "new-story", "title:Export as CSV", "description:Invented description text", "acceptance:Invented acceptance text", "review"],
            ["Export as CSV", "Invented description text", "Invented acceptance text"]),
        new("move a story with its children", [typeof(MoveWorkItemToSprint)], "sprints", ["view:backlog", "select-work-item:4160", "move-to-sprint:Sprint 24"],
            ["Task 4161", "Bug 4163", "now in the backlog", "Sprint 24"]),
        new("close a work item", [typeof(ChangeWorkItemState)], "sprints", ["view:sprints", "select-work-item:4101", "state:Closed"], ["User Story 4101 · ", "Closed"]),
        new("assign from an unnamed person", [typeof(AssignWorkItemToMe)], "sprints", [], ["User Story 4101 · ", "Robin Sample"])
        {
            Ask = shell =>
            {
                var item = new WorkItemSnapshot(4101, 9, "User Story", "Export invoices as CSV", "New", Guid.NewGuid(), "Robin Sample", null, null, null, string.Empty, IsMine: false, HasAssignee: true);
                _ = shell.Services.Actions.RunAsync(AssignWorkItemToMe.Create(shell.Services.Connection.Primary!, item, "alex.example@example.test", null));
                return Task.CompletedTask;
            },
        },
        new("create a tag on a pull request", [typeof(TagPullRequest)], "pullrequests", ["select-pull-request:4821", "create-tag:exp"], ["“exp”", "!4821", "three days"]),
        new("create a tag on a work item", [typeof(ChangeWorkItemTags)], "sprints", ["view:sprints", "select-work-item:4101", "create-tag:exp"], ["“exp”", "User Story 4101", "three days"]),
        new("work item comment", [typeof(AddWorkItemComment)], "sprints", ["view:sprints", "select-work-item:4101", "tab:discussion", "new-comment", "comment:Noted"], ["User Story 4101 · "]),
        new("edit a work item comment", [typeof(EditWorkItemComment)], "sprints", ["view:sprints", "select-work-item:4101", "tab:discussion", "edit-comment:205", "comment:Noted"],
            ["Edit your comment on User Story 4101?", "Azure DevOps shows that it was edited."]),
        new("disconnect", [typeof(Disconnect)], "settings", ["disconnect"], ["fabrikam-sample · ", "token is removed"]),
        new("clear stored lists", [typeof(ClearCache)], "settings", ["clear-cache"], ["fabrikam-sample · ", "deleted from this computer"]),
        new("remove the notification registration", [typeof(RemoveNotificationRegistration)], "settings", [], ["notification", "Nothing is sent to Azure DevOps."])
        {
            Ask = shell =>
            {
                // Fixture mode registers nothing, so no page offers it; the request only calls the service when confirmed.
                var service = (DevOpsDeck.App.Shell.NotificationService)System.Runtime.CompilerServices.RuntimeHelpers
                    .GetUninitializedObject(typeof(DevOpsDeck.App.Shell.NotificationService));
                _ = shell.Services.Actions.RunAsync(RemoveNotificationRegistration.Create(service));
                return Task.CompletedTask;
            },
        },
        // The Plan view's dialogs, last: they share one draft, which each Cancel keeps.
        new("send the plan", [typeof(PlanBoard)], "sprints", ["view:plan", "plan-tick:4165", "plan-tick:4160", "plan-move", "plan-review"],
            ["Move 2 stories?", "To Sprint 25", "4165", "from the backlog", "There is no Undo"]),
        new("move a planned story now", [typeof(WorkItemDetailViewModel)], "sprints", ["view:backlog", "select-work-item:4165", "move-to-sprint:Sprint 24"],
            ["Sprint 24", "your plan"]),
        new("exit with an unsent plan", [typeof(MainWindowViewModel)], "sprints", [], ["2 stories", "exiting discards it"])
        {
            Ask = shell =>
            {
                _ = shell.AskBeforeExit(() => { });
                return Task.CompletedTask;
            },
        },
        new("discard the plan", [typeof(PlanBoard)], "sprints", ["view:plan"], ["2 stories", "Nothing was sent"])
        {
            Ask = shell =>
            {
                _ = ((SprintsViewModel)shell.CurrentPage!).Plan.DiscardAsync();
                return Task.CompletedTask;
            },
        },
        // Last: what it leaves typed is asked about by the exit above.
        new("edit a work item", [typeof(EditWorkItem)], "sprints",
            ["view:sprints", "scope:everyone", "select-work-item:4121", "edit", "title:Export to Excel", "state:Closed", "description:Invented description text", "review", "show"],
            ["Card vault client → Export to Excel", "Active → Closed", "Invented description text", "cannot be undone"]),

        // Last: the pane it opens beside takes the actions of any case after it.
        new("rerun one stage", [typeof(RerunStage)], "home", ["open-beside:pipelinerun:9210", "rerun-stage-failed:Smoke tests"],
            ["Smoke tests job 1", "May run after it", "Deploy to Prod", "→ v2.8.0"]),
    ];

    [Test]
    public async Task Every_dialog_says_it_in_plain_words_and_shows_the_request_only_with_technical_details_on()
    {
        var problems = await NavigationKeysTests.InWindow(async (window, shell, found) =>
        {
            var pipeline = shell.Services.Actions;
            foreach (var test in _cases)
            {
                pipeline.ShowTechnicalDetails = false;
                shell.NavigateTo(test.Page);
                await shell.WhenIdleAsync();
                await NavigationKeysTests.Settle(window);
                foreach (var action in test.Open)
                {
                    if (!shell.StartAction(action))
                    {
                        found.Add($"{test.Name}: '{action}' was not done");
                    }

                    await shell.WhenIdleAsync();
                    await NavigationKeysTests.Settle(window);
                }

                if (test.Ask is { } ask)
                {
                    await ask(shell);
                }

                for (var i = 0; i < 300 && !pipeline.IsConfirming; i++)
                {
                    await Task.Delay(10);
                    Dispatcher.UIThread.RunJobs();
                }

                await shell.WhenIdleAsync();
                await NavigationKeysTests.Settle(window);
                if (!pipeline.IsConfirming)
                {
                    found.Add($"{test.Name}: no dialog opened");
                    continue;
                }

                // A write names its scope (Settings > Token keeps what it was seen to do).
                var name = pipeline.Pending!.ScopeKey ?? pipeline.Pending.Name;
                if (!test.Covers.Intersect(_withoutScope).Any() && !_askOnly.Contains(test.Name) && DevOpsDeck.App.Shared.Connection.WriteScopes.For(name) is null)
                {
                    found.Add($"{test.Name}: '{name}' is not in WriteScopes");
                }

                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var plain = Texts(dialog);
                var all = string.Join('\n', plain);
                foreach (var fact in test.Facts.Where(f => !all.Contains(f, StringComparison.Ordinal)))
                {
                    found.Add($"{test.Name}: '{fact}' is not said:\n{all}\n");
                }

                foreach (var text in plain.Where(t => Technical().IsMatch(t)))
                {
                    found.Add($"{test.Name}: technical text with the setting off: {text}");
                }

                // The same open dialog, with the setting on: the request appears, and goes again.
                pipeline.ShowTechnicalDetails = true;
                await NavigationKeysTests.Settle(window);
                var request = pipeline.PendingDetails;
                if (pipeline.PendingShowsDetails && !string.IsNullOrEmpty(request) && !Texts(dialog).Contains(request))
                {
                    found.Add($"{test.Name}: the request is not shown with the setting on");
                }

                pipeline.ShowTechnicalDetails = false;
                await NavigationKeysTests.Settle(window);
                if (!string.IsNullOrEmpty(request) && Texts(dialog).Contains(request))
                {
                    found.Add($"{test.Name}: the request stays after the setting goes off");
                }

                pipeline.Cancel();
                await NavigationKeysTests.Settle(window);
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task With_several_projects_the_dialog_says_which_one_and_with_one_it_says_none()
    {
        var said = await HeadlessApp.RunAsync(async () =>
        {
            using var two = new TwoProjects();
            var texts = new List<string[]>();
            foreach (var isBoth in _offAndOn)
            {
                two.First.Session.Projects = isBoth ? [two.First, two.Second] : [two.Second];
                var pipeline = new ActionPipeline();
                var window = new Window { Width = 1000, Height = 900, Content = new ActionOverlay { DataContext = pipeline } };
                window.Show();
                var running = pipeline.RunAsync(ActionRequest.ForQuestion("Approve !6101?", "Your approval is sent.", "ledger", "Approve").On(two.Second));
                await NavigationKeysTests.Settle(window);
                texts.Add([.. Texts(window.GetVisualDescendants().OfType<ConfirmDialog>().Single()).Where(t => t.StartsWith("Project:", StringComparison.Ordinal))]);
                pipeline.Cancel();
                await running;
                window.Close();
            }

            return texts;
        });

        await Assert.That(said[0]).IsEmpty();
        await Assert.That(said[1]).IsEquivalentTo(["Project: Billing Engine"]);
    }

    [Test]
    public async Task An_offer_at_work_is_said_until_a_result_is_there()
    {
        var shown = await HeadlessApp.RunAsync(async () =>
        {
            var pipeline = new ActionPipeline();
            var overlay = new ActionOverlay { DataContext = pipeline };
            var window = new Window { Width = 1000, Height = 900, Content = overlay };
            window.Show();
            var doing = overlay.FindControl<Border>("Doing")!;
            List<bool> seen = [doing.IsVisible];
            pipeline.Pages.Doing = "Adding “Billing Engine”…";
            await NavigationKeysTests.Settle(window);
            seen.Add(doing.IsVisible && doing.Bounds.Width > 0 && doing.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == pipeline.Pages.Doing));
            pipeline.ReportSuccess("Copied 4821");
            await NavigationKeysTests.Settle(window);
            seen.Add(doing.IsVisible);
            window.Close();
            return seen;
        });

        await Assert.That(string.Join(", ", shown)).IsEqualTo("False, True, False");
    }

    [Test]
    public async Task Focus_tab_order_and_names_are_the_same_apart_from_the_request_block()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var walks = new Dictionary<bool, List<string>>();
            foreach (var technical in _offAndOn)
            {
                var pipeline = new ActionPipeline { ShowTechnicalDetails = technical };
                var window = new Window { Width = 1000, Height = 900, Content = new ActionOverlay { DataContext = pipeline } };
                window.Show();
                await NavigationKeysTests.Settle(window);
                var running = pipeline.RunAsync(ActionRequest.ForWriteWithComment(
                    "Approve Deploy to Prod?",
                    "Your approval completes it.",
                    comment => new WriteRequest("PATCH", new Uri("https://dev.azure.com/fabrikam-sample/x?api-version=7.1"), """[{"status":"approved"}]"""),
                    "web Deploy · release-1",
                    "Approve",
                    "Comment (optional)",
                    "Why",
                    (_, _) => Task.CompletedTask));
                await NavigationKeysTests.Settle(window);

                var walk = walks[technical] = [];
                for (var i = 0; i < 12; i++)
                {
                    var focused = window.FocusManager!.GetFocusedElement() as Control;
                    var name = focused is null ? "nothing"
                        : AutomationProperties.GetName(focused) ?? (focused as ContentControl)?.Content as string ?? (focused as TextBox)?.PlaceholderText
                            ?? (focused is SelectableTextBlock text && text.Text == pipeline.PendingDetails ? "request" : focused.GetType().Name);
                    walk.Add($"{focused?.GetType().Name} {name}");
                    window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                    await NavigationKeysTests.Settle(window);
                }

                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single();
                if (dialog.GetVisualDescendants().OfType<Control>().Any(c => AutomationProperties.GetName(c)?.Contains("dev.azure.com", StringComparison.Ordinal) == true))
                {
                    found.Add($"technical {technical}: an accessible name holds the address");
                }

                pipeline.Cancel();
                await running;
                window.Close();
            }

            if (walks[false][0] != "Button Approve")
            {
                found.Add($"the confirm button does not have the focus first: {walks[false][0]}");
            }

            if (walks[false].Any(w => w.EndsWith(" request", StringComparison.Ordinal)))
            {
                found.Add("the request takes focus with the setting off");
            }

            // With it on, the block may join the order; nothing else moves.
            var off = walks[false].Distinct().ToList();
            var on = walks[true].Distinct().Where(w => !w.EndsWith(" request", StringComparison.Ordinal)).ToList();
            if (!off.SequenceEqual(on))
            {
                found.Add($"the tab order differs: off {string.Join(" | ", off)} / on {string.Join(" | ", on)}");
            }

            return found;
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Every_type_that_builds_an_action_is_a_case_or_has_no_dialog()
    {
        var builders = AppSources.Assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t != typeof(ActionRequest) && t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(m => !m.Name.Contains('<', StringComparison.Ordinal)
                    && (m.ReturnType == typeof(ActionRequest) || m.ReturnType == typeof(Task<ActionRequest>))))
            .ToList();
        var listed = _cases.SelectMany(c => c.Covers).Concat(_withoutDialog).ToHashSet();

        await Assert.That(builders.Count).IsGreaterThan(30);
        await Assert.That(string.Join(", ", builders.Where(t => !listed.Contains(t)).Select(t => t.Name))).IsEqualTo(string.Empty);
    }

    private static (DevOpsDeck.App.Shared.Connection.ActiveConnection Connection, PullRequestSnapshot Pr) Selected(MainWindowViewModel shell)
    {
        var detail = (PullRequestDetailViewModel)((IPanePage)shell.CurrentPage!).SubjectContent!;
        return (shell.Services.Connection.Primary!, detail.Selected!.Snapshot!);
    }

    // Every string the dialog holds, shown or not: texts, typed values, tooltips and accessible names.
    private static List<string> Texts(ConfirmDialog dialog) =>
        dialog.GetVisualDescendants().OfType<Control>().SelectMany(c => new[]
        {
            c is TextBlock block ? block.Inlines is { Count: > 0 } inlines ? inlines.Text : block.Text : null,
            c is TextBox box ? box.Text : null,
            ToolTip.GetTip(c) as string,
            AutomationProperties.GetName(c),
            AutomationProperties.GetHelpText(c),
        }).Where(t => !string.IsNullOrEmpty(t)).Select(t => t!).ToList();

    // An address, a method, an API path, a JSON member, a content type or a GUID.
    [GeneratedRegex("""https?://|dev\.azure\.com|_apis|api-version|\b(GET|POST|PUT|PATCH|DELETE)\b|\{"|"\w+":|Content-Type|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-""")]
    private static partial Regex Technical();
}
