using System.Reflection;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>
/// Direct actions (<see cref="ActionKind.Direct"/>): sent at once through the pipeline, with Undo in the toast. It is
/// allowed only for a write the same person undoes in one step that affects nothing else. What
/// skips the dialog is a request's kind, set only by <see cref="ActionRequest"/>'s builders (no <c>with</c> can change it,
/// so <c>ForDirectWrite(…) with { Kind = Confirmed }</c> does not compile); the pipeline refuses a direct request whose name
/// is not in the one compiled list, <see cref="DirectActions.Names"/>; and this class checks that list, the descriptors
/// and every direct request the source builds against one expected set.
/// </summary>
public partial class DirectActionsTests
{
    private static readonly string[] _expected =
    [
        "add-reaction", "add-tag", "assign-to-me", "flag", "like-comment", "make-priority", "move-bottom", "move-down", "move-to-sprint", "move-to-state",
        "move-top", "move-up", "next-state", "reactivate-thread", "remove-flag", "remove-like", "remove-priority", "remove-reaction", "remove-tag", "resolve-thread",
        "restore-assignee", "restore-order",
    ];

    // The names without a descriptor: Undo of Assign to me, a move to a state the palette names (state:<name>), and the
    // Backlog view's places (keys, the palette and a drag, no button) with their Undo.
    private static readonly string[] _withoutDescriptor =
        ["add-tag", "move-bottom", "move-down", "move-to-state", "move-top", "move-up", "remove-tag", "restore-assignee", "restore-order"];
    private static readonly Uri _uri = new("https://dev.azure.com/contoso-test/Sample%20Project/_apis/x");

    // Every ActionDescriptor the app declares: a slice's static properties and the lists that hold them.
    private static IEnumerable<ActionDescriptor> AllDescriptors()
    {
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        foreach (var type in AppSources.Assemblies.SelectMany(a => a.GetTypes()).Where(t => !t.ContainsGenericParameters))
        {
            foreach (var property in type.GetProperties(flags).Where(p => p.GetIndexParameters().Length == 0))
            {
                var value = property.PropertyType == typeof(ActionDescriptor) || typeof(IEnumerable<ActionDescriptor>).IsAssignableFrom(property.PropertyType)
                    ? property.GetValue(null)
                    : null;
                switch (value)
                {
                    case ActionDescriptor one:
                        yield return one;
                        break;
                    case IEnumerable<ActionDescriptor> many:
                        foreach (var item in many)
                        {
                            yield return item;
                        }

                        break;
                }
            }
        }
    }

    [GeneratedRegex(@"ForDirectWrite\(\s*(?<name>[^,]+?)\s*,", RegexOptions.ExplicitCapture)]
    private static partial Regex DirectWriteCall();

    [Test]
    public async Task The_compiled_list_is_exactly_the_decided_actions()
    {
        await Assert.That(DirectActions.Names.Order(StringComparer.Ordinal)).IsEquivalentTo(_expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Every_direct_descriptor_is_in_the_list_and_every_name_in_the_list_has_one()
    {
        var direct = AllDescriptors().Where(d => d.Kind == ActionKind.Direct).Select(d => d.Name).Distinct().Order(StringComparer.Ordinal);

        await Assert.That(direct).IsEquivalentTo(_expected.Except(_withoutDescriptor), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(new[] { "add-tag", "remove-tag", WorkItemActions.MoveToState, WorkItemActions.RestoreAssignee, "move-bottom", "move-down", "move-top", "move-up", "restore-order" }.Order(StringComparer.Ordinal))
            .IsEquivalentTo(_withoutDescriptor, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Every_direct_request_built_in_the_source_is_found_and_names_one_of_the_list()
    {
        var files = AppSources.Folders()
            .SelectMany(root => Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Select(f => (File: Path.GetRelativePath(root, f).Replace('\\', '/'), Text: File.ReadAllText(f))))
            .ToList();

        // Every call of ForDirectWrite outside its own definition, by the expression that names it.
        var calls = files
            .Where(f => f.File != "Shared/Actions/ActionRequest.cs")
            .SelectMany(f => DirectWriteCall().Matches(f.Text).Select(m => (f.File, Name: m.Groups["name"].Value)))
            .OrderBy(c => c.File, StringComparer.Ordinal)
            .ToList();
        await Assert.That(calls).IsEquivalentTo(
            [
                ("Features/MergeQueue/MakePriority.cs", "MergeQueueActions.MakePriority.Name"),
                ("Features/MergeQueue/RemovePriority.cs", "MergeQueueActions.RemovePriority.Name"),
                ("Features/PullRequests/FlagPullRequest.cs", "flagged ? PullRequestActions.Flag.Name : PullRequestActions.RemoveFlag.Name"),
                ("Features/PullRequests/LikeComment.cs", "PullRequestActions.Like.Name"),
                ("Features/PullRequests/RemoveCommentLike.cs", "PullRequestActions.RemoveLike.Name"),
            ("Features/PullRequests/TagPullRequest.cs", "TagNames.AddAction"),
            ("Features/PullRequests/TagPullRequest.cs", "TagNames.RemoveAction"),
                ("Features/PullRequests/ThreadStatusChange.cs", "name"),
                ("Features/PullRequests/ThreadStatusChange.cs", "name"),
                ("Features/Sprints/ReorderBacklogStory.cs", "change.Action"),
                ("Features/WorkItems/AddCommentReaction.cs", "give ? WorkItemActions.AddReaction.Name : WorkItemActions.RemoveReaction.Name"),
                ("Features/WorkItems/AssignWorkItemToMe.cs", "WorkItemActions.AssignToMe.Name"),
                ("Features/WorkItems/AssignWorkItemToMe.cs", "WorkItemActions.RestoreAssignee"),
                ("Features/WorkItems/ChangeWorkItemState.cs", "name"),
            ("Features/WorkItems/ChangeWorkItemTags.cs", "TagNames.AddAction"),
            ("Features/WorkItems/ChangeWorkItemTags.cs", "TagNames.RemoveAction"),
                ("Features/WorkItems/MoveWorkItemToSprint.cs", "WorkItemActions.MoveToSprint.Name"),
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // The two that pass a variable: it is one of the action's own names.
        await Assert.That(files.Single(f => f.File == "Features/PullRequests/ThreadStatusChange.cs").Text).Contains(
            "var name = to is ThreadStatus.Active or ThreadStatus.Pending ? PullRequestActions.ReactivateThread.Name : PullRequestActions.ResolveThread.Name;");
        await Assert.That(files.Single(f => f.File == "Features/Sprints/ReorderBacklogStory.cs").Text).Contains("public string Action { get; set; } = ReorderBacklogStory.Up;");
        await Assert.That(files.Single(f => f.File == "Features/WorkItems/WorkItemDetailViewModel.cs").Text).Contains("_lists.RefreshNow, WorkItemActions.NextState.Name)");
        await Assert.That(files.Single(f => f.File == "Features/WorkItems/WorkItemDetailViewModel.cs").Text).Contains("_lists.RefreshNow, WorkItemActions.MoveToState)");

        // ActionKind.Direct is named only where the kind is checked and built, and by the descriptors.
        var named = files.Where(f => f.Text.Contains("ActionKind.Direct", StringComparison.Ordinal)).Select(f => f.File).Order(StringComparer.Ordinal);
        await Assert.That(named).IsEquivalentTo(
            [
                "Features/MergeQueue/MergeQueueActions.cs",
                "Features/PullRequests/LikeComment.cs",
                "Features/PullRequests/PullRequestActions.cs",
                "Features/WorkItems/WorkItemActions.cs",
                "Shared/Actions/ActionPipeline.cs",
                "Shared/Actions/ActionRequest.cs",
                "Shared/Actions/BoundActions.cs",
                "Shared/Actions/DirectActions.cs",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private static ActionRequest Direct(string name, Action sent, Func<ActionRequest> undo) =>
        ActionRequest.ForDirectWrite(name, name, new WriteRequest("POST", _uri, string.Empty), "subject", _ => { sent(); return Task.CompletedTask; }, undo);

    [Test]
    public async Task A_direct_request_needs_a_listed_name_and_the_pipeline_refuses_one_renamed_out_of_the_list()
    {
        var pipeline = new ActionPipeline();
        var sent = 0;

        await Assert.That(() => Direct("approve", () => sent++, () => null!)).Throws<ArgumentException>();
        await Assert.That(() => Direct(null!, () => sent++, () => null!)).Throws<ArgumentException>();
        var renamed = Direct("like-comment", () => sent++, () => null!) with { Name = "approve" };
        var nameless = Direct("like-comment", () => sent++, () => null!) with { Name = null };

        await Assert.That(() => pipeline.RunAsync(renamed)).Throws<ArgumentException>();
        await Assert.That(() => pipeline.RunAsync(nameless)).Throws<ArgumentException>();
        await Assert.That(sent).IsEqualTo(0);
    }

    [Test]
    public async Task The_dialog_follows_the_kind_alone()
    {
        var write = ActionRequest.ForWrite("Approve?", "Approves.", new WriteRequest("PUT", _uri, "{}"), "s", "Approve", _ => Task.CompletedTask);
        var direct = Direct("like-comment", () => { }, () => null!);
        var copy = ActionRequest.Copy("the id", "1", "Copied 1", _ => Task.FromResult(true));
        var open = ActionRequest.OpenInBrowser("!1", "the pull request's", _uri, _ => Task.FromResult(true));

        await Assert.That((write.Kind, write.RequiresConfirmation)).IsEqualTo((ActionKind.Confirmed, true));
        await Assert.That((direct.Kind, direct.RequiresConfirmation)).IsEqualTo((ActionKind.Direct, false));
        await Assert.That((copy.Kind, copy.RequiresConfirmation)).IsEqualTo((ActionKind.Local, false));
        await Assert.That((open.Kind, open.RequiresConfirmation)).IsEqualTo((ActionKind.Local, false));

        // A with that changes what it does keeps its kind: a confirmed write stays confirmed, whatever else is changed.
        await Assert.That((write with { Name = "like-comment", Undo = () => direct }).RequiresConfirmation).IsTrue();
    }

    [Test]
    public async Task Only_a_direct_request_has_an_undo()
    {
        var pipeline = new ActionPipeline();
        var sent = 0;
        var confirmedWithUndo = ActionRequest.ForWrite("Approve?", "Approves.", new WriteRequest("PUT", _uri, "{}"), "s", "Approve", _ => { sent++; return Task.CompletedTask; })
            with
        { Undo = () => null! };

        await Assert.That(() => pipeline.RunAsync(confirmedWithUndo)).Throws<ArgumentException>();
        await Assert.That(sent).IsEqualTo(0);
    }

    [Test]
    public async Task A_direct_action_sends_exactly_one_request_without_a_dialog_and_offers_undo()
    {
        var pipeline = new ActionPipeline();
        var (liked, unliked, refreshed, asked) = (0, 0, 0, 0);
        pipeline.PropertyChanged += (_, e) => asked += e.PropertyName == nameof(ActionPipeline.IsConfirming) && pipeline.IsConfirming ? 1 : 0;
        ActionRequest Like() => Direct("like-comment", () => liked++, Unlike) with { Refresh = () => refreshed++ };
        ActionRequest Unlike() => Direct("remove-like", () => unliked++, Like);

        await Assert.That(await pipeline.RunAsync(Like())).IsEqualTo(ActionOutcome.Sent);

        await Assert.That((liked, unliked, refreshed, asked)).IsEqualTo((1, 0, 1, 0));
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("like-comment");
        await Assert.That(pipeline.LastResult.FollowUp!.Label).IsEqualTo("Undo");
        await Assert.That(pipeline.PendingUndo).IsNotNull();

        // Undo sends the opposite, through the pipeline, and offers its own undo.
        pipeline.RunFollowUp();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That((liked, unliked, asked)).IsEqualTo((1, 1, 0));
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("remove-like");
        await Assert.That(pipeline.PendingUndo).IsNotNull();
    }

    [Test]
    public async Task The_log_names_a_direct_action_by_its_fixed_name_only()
    {
        var log = new MemoryLog();
        var pipeline = new ActionPipeline { Log = log };
        var like = ActionRequest.ForDirectWrite("like-comment", "Liked Ivo Sample's comment (!4821).", new WriteRequest("POST", _uri, string.Empty), "orders-api · Secret title", _ => Task.CompletedTask, () => null!);
        var failing = ActionRequest.ForDirectWrite("remove-like", "Removed your like from Ivo Sample's comment (!4821).", new WriteRequest("DELETE", _uri, string.Empty), "orders-api · Secret title", _ => throw new ActionFailedException("No."), () => null!);

        await pipeline.RunAsync(like);
        await pipeline.RunAsync(failing);

        await Assert.That(log.Lines).IsEquivalentTo(["Info action: like-comment: sent.", "Warning action: remove-like: failed: see the toast"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_failed_direct_action_offers_no_undo()
    {
        var pipeline = new ActionPipeline();
        var failing = ActionRequest.ForDirectWrite("like-comment", "like", new WriteRequest("POST", _uri, string.Empty), "subject", _ => throw new ActionFailedException("No."), () => throw new InvalidOperationException());

        await Assert.That(await pipeline.RunAsync(failing)).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("No.");
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Already_done_is_said_in_its_words_without_undo_and_still_refreshes()
    {
        var pipeline = new ActionPipeline();
        var refreshed = 0;
        var already = ActionRequest.ForDirectWrite("like-comment", "Liked it.", new WriteRequest("POST", _uri, string.Empty), "subject", _ => throw new ActionAlreadyDoneException("You already like it."), () => throw new InvalidOperationException())
            with
        { Refresh = () => refreshed++ };

        await Assert.That(await pipeline.RunAsync(already)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult).IsEqualTo(new ActionResult(true, "You already like it."));
        await Assert.That(pipeline.PendingUndo).IsNull();
        await Assert.That(refreshed).IsEqualTo(1);
    }

    [Test]
    public async Task A_connection_change_forgets_the_undo_and_one_still_held_is_refused()
    {
        var pipeline = new ActionPipeline();
        var (liked, unliked) = (0, 0);
        ActionRequest Like() => Direct("like-comment", () => liked++, Unlike);
        ActionRequest Unlike() => Direct("remove-like", () => unliked++, Like);
        await pipeline.RunAsync(Like());
        var held = pipeline.PendingUndo!;

        pipeline.ForgetUndo();
        await Assert.That(pipeline.HasResult).IsFalse();
        await Assert.That(pipeline.PendingUndo).IsNull();

        held.Run();
        await Assert.That(unliked).IsEqualTo(0);
        await Assert.That(pipeline.LastResult).IsEqualTo(new ActionResult(false, "Undo is no longer possible: the connection or profile changed since."));
    }

    [Test]
    public async Task A_connection_change_leaves_a_result_without_undo_alone()
    {
        var pipeline = new ActionPipeline();
        pipeline.ReportSuccess("Applied the profile.");

        pipeline.ForgetUndo();

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Applied the profile.");
    }

    // A discarded draft's Undo, which later notices keep.
    private static void Discard(ActionPipeline pipeline, string name)
    {
        var gone = true;
        pipeline.ReportSuccess("Draft discarded.", pipeline.Kept.Add("Draft discarded.", $"discard “{name}”", () => gone, () => gone = false));
    }

    private static string Labels(ActionPipeline pipeline) => string.Join("|", pipeline.PendingUndos.Select(u => u.Label));

    [Test]
    public async Task A_failure_kept_over_a_cancelled_action_stands_alone_with_the_undo_that_stays()
    {
        var pipeline = new ActionPipeline();
        Discard(pipeline, "A");
        pipeline.ReportFailure("The first move was refused.");
        var earlier = pipeline.LastResult;
        var asked = pipeline.RunAsync(ActionRequest.ForWrite("Place it?", "It gets a place.", new WriteRequest("POST", _uri, string.Empty), "subject", "Place", _ => Task.CompletedTask));
        pipeline.Cancel();
        await asked;
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Draft discarded.");

        pipeline.KeepFailure(earlier);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("The first move was refused.");
        await Assert.That(pipeline.LastResult!.Succeeded).IsFalse();
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo discard “A”");
    }

    [Test]
    public async Task Undo_of_a_discard_leaves_a_direct_writes_undo_under_its_own_words()
    {
        var pipeline = new ActionPipeline();
        var unliked = 0;
        ActionRequest Like() => Direct("like-comment", () => { }, Unlike);
        ActionRequest Unlike() => Direct("remove-like", () => unliked++, Like);
        Discard(pipeline, "A");
        Discard(pipeline, "B");
        await pipeline.RunAsync(Like());
        var liked = pipeline.LastResult!.Message;
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo|Undo discard “B”|Undo discard “A”");

        pipeline.RunUndo(pipeline.PendingUndos[1]);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(liked);
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo|Undo discard “A”");
        pipeline.RunUndo(pipeline.PendingUndos[1]);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(liked);
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo");

        pipeline.RunFollowUp();
        await pipeline.LastRun;
        await Assert.That(unliked).IsEqualTo(1);
    }

    [Test]
    public async Task A_connection_change_takes_only_the_refused_undos_and_leaves_the_message()
    {
        var pipeline = new ActionPipeline();
        Discard(pipeline, "A");
        pipeline.ReportFailure("The vote was refused.");
        pipeline.ForgetUndo();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("The vote was refused.");
        await Assert.That(pipeline.LastResult.Succeeded).IsFalse();
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo discard “A”");

        ActionRequest Like() => Direct("like-comment", () => { }, Like);
        await pipeline.RunAsync(Like());
        var liked = pipeline.LastResult!.Message;
        pipeline.ForgetUndo();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(liked);
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo discard “A”");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_batchs_not_sent_notice_comes_back_after_a_cancelled_action_or_a_question_beside_a_discards_undo(bool question)
    {
        var pipeline = new ActionPipeline();
        Discard(pipeline, "A");
        var between = pipeline.RunAsync(ActionRequest.ForWrite("Approve?", "Approves.", new WriteRequest("PUT", _uri, "{}"), "subject", "Approve", _ => Task.CompletedTask) with { IsQuestion = question });
        ActionRequest Add() => Direct("add-tag", () => { }, Add);
        await pipeline.RunEachAsync([("Export", Add()), ("Experiment", Add())]);
        const string NotSent = "Another action was open. Not sent: Export, Experiment.";
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(NotSent);

        // Another notice takes its place and its button is pressed: nothing is shown when the open action ends.
        pipeline.ReportSuccess("Kept the profile draft.", new ActionFollowUp("Discard", () => { }));
        pipeline.RunFollowUp();
        await Assert.That(pipeline.LastResult).IsNull();

        if (question)
        {
            pipeline.Confirm();
        }
        else
        {
            pipeline.Cancel();
        }

        await between;
        await Wait.UntilAsync(() => pipeline.LastResult?.Message == NotSent);
        await Assert.That(pipeline.LastResult!.Succeeded).IsFalse();
        await Assert.That(Labels(pipeline)).IsEqualTo("Undo discard “A”");
    }

    [Test]
    public async Task A_confirmed_action_still_sends_nothing_before_confirm_and_nothing_after_cancel()
    {
        var pipeline = new ActionPipeline();
        var sent = 0;
        var confirmed = ActionRequest.ForWrite("Approve?", "Approves.", new WriteRequest("PUT", _uri, "{}"), "subject", "Approve", _ => { sent++; return Task.CompletedTask; });

        var running = pipeline.RunAsync(confirmed);
        await Assert.That(pipeline.IsConfirming).IsTrue();
        await Assert.That(sent).IsEqualTo(0);
        pipeline.Cancel();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(sent).IsEqualTo(0);
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Busy_is_said_and_keeps_the_earlier_undo()
    {
        var pipeline = new ActionPipeline();
        var (liked, unliked) = (0, 0);
        ActionRequest Like() => Direct("like-comment", () => liked++, Unlike);
        ActionRequest Unlike() => Direct("remove-like", () => unliked++, Like);
        await pipeline.RunAsync(Like());
        var undo = pipeline.PendingUndo!;

        // A dialog opens; the palette's "Undo: …" (which holds the Undo it listed) is run meanwhile.
        var confirmed = ActionRequest.ForWrite("Approve?", "Approves.", new WriteRequest("PUT", _uri, "{}"), "s", "Approve", _ => Task.CompletedTask);
        var open = pipeline.RunAsync(confirmed);
        pipeline.RunUndo(undo);

        await Assert.That(unliked).IsEqualTo(0);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(ActionPipeline.FinishTheOpenActionFirst);
        await Assert.That(pipeline.PendingUndo).IsSameReferenceAs(undo);

        // Another direct action meanwhile: refused, said, and the Undo stays.
        await Assert.That(await pipeline.RunAsync(Like())).IsEqualTo(ActionOutcome.Busy);
        await Assert.That(liked).IsEqualTo(1);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(ActionPipeline.FinishTheOpenActionFirst);
        await Assert.That(pipeline.PendingUndo).IsSameReferenceAs(undo);

        // The dialog done, the toast's Undo runs.
        pipeline.Cancel();
        await open;
        pipeline.RunFollowUp();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(unliked).IsEqualTo(1);
    }

    [Test]
    public async Task A_direct_write_s_details_are_the_request_as_sent()
    {
        var request = Direct("like-comment", () => { }, () => null!);

        await Assert.That(request.Details).IsEqualTo($"POST {_uri.AbsoluteUri}\n(no body)");
        await Assert.That(request.Subject).IsEqualTo("subject");
        await Assert.That(request.Name).IsEqualTo("like-comment");
    }

    [Test]
    [Arguments("like-comment:9:1", false, true)]
    [Arguments("remove-like:2:1", false, true)]
    [Arguments("LIKE-COMMENT", false, true)]
    [Arguments("like-comment:9:1", true, false)]
    [Arguments("state:Active", false, true)]
    [Arguments("state:Active", true, false)]
    [Arguments("next-state", false, true)]
    [Arguments("assign-to-me", false, true)]
    [Arguments("resolve-thread", false, true)]
    [Arguments("make-priority", false, true)]
    [Arguments("flag", false, true)]
    [Arguments("remove-flag", false, true)]
    [Arguments("move-to-sprint:Sprint 24", false, true)]
    [Arguments("move-to-sprint:backlog", true, false)]
    [Arguments("move-up", false, true)]
    [Arguments("move-bottom", false, true)]
    [Arguments("move-top", true, false)]
    [Arguments("drop-line:4160", false, false)]
    [Arguments("approve", false, false)]
    [Arguments("reply", false, false)]
    [Arguments("tab:comments", false, false)]
    public async Task An_action_argument_starting_a_direct_action_is_refused_outside_fixture_mode(string name, bool fixtureMode, bool refused)
    {
        var why = DevOpsDeck.App.Shell.AppArguments.RefusedAction(name, fixtureMode);

        await Assert.That(why is not null).IsEqualTo(refused);
        if (why is not null)
        {
            await Assert.That(why).IsEqualTo($"--action: '{name}' is sent without a dialog, so it runs only in fixture mode (--fixtures); nothing was sent.");
        }
    }
}
