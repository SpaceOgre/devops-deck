using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// Rule 11 of <c>docs/agents/code-health.md</c>: a switch over an enum of ours names every member, so that the compiler
/// asks about a new one. All of <c>src/</c> is read, the phone app too.
/// </summary>
public sealed class SwitchTests
{
    // Enums that hold what Azure DevOps sends are left out: a value the app does not know belongs in the arm for the rest.
    private const string ServerValues = "src/DevOpsDeck.AzureDevOps/Dtos/";

    // The switches that had an arm for the rest when the rule was written, per file. The list only shrinks.
    private static readonly Dictionary<string, int> _withRest = new(StringComparer.Ordinal)
    {
        ["src/DevOpsDeck.Android/Controls/CodeList.cs"] = 2,
        ["src/DevOpsDeck.Android/MainActivity.cs"] = 2,
        ["src/DevOpsDeck.Android/Screens/CodeView.cs"] = 1,
        ["src/DevOpsDeck.Android/Screens/ConnectView.cs"] = 3,
        ["src/DevOpsDeck.Android/Screens/FolderView.cs"] = 2,
        ["src/DevOpsDeck.Android/Screens/ListWords.cs"] = 1,
        ["src/DevOpsDeck.Android/Screens/MyListView.cs"] = 5,
        ["src/DevOpsDeck.Android/Screens/PipelinesView.cs"] = 1,
        ["src/DevOpsDeck.Android/Screens/PullRequestView.cs"] = 3,
        ["src/DevOpsDeck.Android/Screens/RunView.cs"] = 1,
        ["src/DevOpsDeck.Android/Screens/SprintsView.cs"] = 2,
        ["src/DevOpsDeck.Android/Screens/WikiViews.cs"] = 1,
        ["src/DevOpsDeck.Android/Screens/WorkItemView.cs"] = 1,
        ["src/DevOpsDeck.Android/Shell.cs"] = 2,
        ["src/DevOpsDeck.App/App.axaml.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Connect/ConnectView.axaml.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Connect/ConnectViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Deployments/DeploymentActionRules.cs"] = 1,
        ["src/DevOpsDeck.App/Features/GitTags/TagCommitPicker.cs"] = 1,
        ["src/DevOpsDeck.App/Features/MergeQueue/MergeQueueDetailViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/ApprovalPanel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/ApprovalRowViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/CancelPipelineRun.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/PipelineListRules.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/PipelineRowViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/PipelineRunDetailView.axaml.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/PipelineRunFilter.cs"] = 4,
        ["src/DevOpsDeck.App/Features/Pipelines/PipelineRunFilterBar.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Pipelines/RerunFailedJobs.cs"] = 2,
        ["src/DevOpsDeck.App/Features/PullRequests/CheckLinks.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/DiffThreadLayout.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/DraftRow.cs"] = 3,
        ["src/DevOpsDeck.App/Features/PullRequests/DraftRules.cs"] = 2,
        ["src/DevOpsDeck.App/Features/PullRequests/FileDiffViewModel.cs"] = 2,
        ["src/DevOpsDeck.App/Features/PullRequests/FileKindText.cs"] = 3,
        ["src/DevOpsDeck.App/Features/PullRequests/FileRow.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/KeptPullRequest.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/LikeComment.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestActions.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestDetailView.axaml.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestDetailViewModel.cs"] = 3,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestFilterBar.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestFilterRules.cs"] = 3,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestLists.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestPeek.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestViews.cs"] = 5,
        ["src/DevOpsDeck.App/Features/PullRequests/ReactivatePullRequest.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/RequeueCheck.cs"] = 3,
        ["src/DevOpsDeck.App/Features/PullRequests/ThreadStatusChange.cs"] = 2,
        ["src/DevOpsDeck.App/Features/PullRequests/VotePullRequest.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Releases/ReleaseRowViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/ChangeTheme.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/LocalFoldersViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/ProfileEditor/DeployModeForm.cs"] = 2,
        ["src/DevOpsDeck.App/Features/Settings/ProfileEditor/EnvironmentReferences.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/ProfileEditor/MergeQueueReadings.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/ProfileEditor/MergeQueueTextField.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/ProfileEditor/ProfileEditorViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/ProfileEditor/ProfileSections.cs"] = 3,
        ["src/DevOpsDeck.App/Features/Settings/SettingsViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Settings/TokenTabViewModel.cs"] = 2,
        ["src/DevOpsDeck.App/Features/Settings/UpdatesViewModel.cs"] = 5,
        ["src/DevOpsDeck.App/Features/Sprints/NewStoryRules.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Sprints/PlanRules.cs"] = 1,
        ["src/DevOpsDeck.App/Features/Wiki/WikiPageViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Features/WorkItems/EditReview.cs"] = 1,
        ["src/DevOpsDeck.App/Features/WorkItems/EditedText.cs"] = 1,
        ["src/DevOpsDeck.App/Features/WorkItems/MarkdownBlocks.cs"] = 2,
        ["src/DevOpsDeck.App/Features/WorkItems/WorkItemEnvironmentsPane.cs"] = 9,
        ["src/DevOpsDeck.App/Features/WorkItems/WorkItemEnvironmentsRule.cs"] = 3,
        ["src/DevOpsDeck.App/Features/WorkItems/WorkItemPullRequests.cs"] = 2,
        ["src/DevOpsDeck.App/Features/WorkItems/WorkItemTextLinks.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Actions/ActionForm.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Checkouts/CheckoutService.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Checkouts/CheckoutText.cs"] = 2,
        ["src/DevOpsDeck.App/Shared/Checkouts/LinkFolderViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Claude/ClaudeLink.cs"] = 4,
        ["src/DevOpsDeck.App/Shared/Claude/ClaudeSettings.cs"] = 2,
        ["src/DevOpsDeck.App/Shared/Claude/ClaudeTemplates.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Claude/SendToClaudeViewModel.cs"] = 5,
        ["src/DevOpsDeck.App/Shared/Connection/AddLinkedProject.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Connection/TokenAccess.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/ActionRowLayout.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/Controls/AttentionBox.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/Controls/DiffMarkStrip.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/Controls/DiffView.cs"] = 9,
        ["src/DevOpsDeck.App/Shared/Design/Controls/FileIcon.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/Controls/LogLines.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/Controls/LogView.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/Markdown/CodeColours.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Design/ThemeChoice.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Drafts/ConnectionDrafts.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Logging/FileAppLog.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Notifications/IToastPlatform.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Notifications/NotificationKind.cs"] = 5,
        ["src/DevOpsDeck.App/Shared/Notifications/Windows/WindowsNotificationRegistrar.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Panes/PaneFocus.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Panes/PaneFooterHints.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Panes/PaneKeys.cs"] = 4,
        ["src/DevOpsDeck.App/Shared/Panes/PaneLayout.cs"] = 1,
        ["src/DevOpsDeck.App/Shared/Settings/NotificationSettings.cs"] = 2,
        ["src/DevOpsDeck.App/Shared/Updates/UpdateService.cs"] = 2,
        ["src/DevOpsDeck.App/Shell/MainWindow.axaml.cs"] = 1,
        ["src/DevOpsDeck.App/Shell/MainWindowViewModel.cs"] = 1,
        ["src/DevOpsDeck.App/Shell/PaletteItems.cs"] = 4,
        ["src/DevOpsDeck.App/Shell/PaletteSearch.cs"] = 1,
        ["src/DevOpsDeck.App/Shell/ThemeController.cs"] = 1,
        ["src/DevOpsDeck.App/Shell/UpdateStart.cs"] = 1,
        ["src/DevOpsDeck.AzureDevOps/AdoHttp.cs"] = 5,
        ["src/DevOpsDeck.AzureDevOps/AdoOrganization.cs"] = 1,
        ["src/DevOpsDeck.AzureDevOps/Clients/WikiClient.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Deployments/DeployGuards.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Deployments/DeploymentCard.cs"] = 2,
        ["src/DevOpsDeck.Core/Features/Deployments/DeploymentPresenter.cs"] = 10,
        ["src/DevOpsDeck.Core/Features/Deployments/DeploymentRules.cs"] = 5,
        ["src/DevOpsDeck.Core/Features/GitTags/CommitBuild.cs"] = 2,
        ["src/DevOpsDeck.Core/Features/Pipelines/ApprovalRules.cs"] = 5,
        ["src/DevOpsDeck.Core/Features/Pipelines/ApprovalTargetRow.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Pipelines/PipelineRunRules.Approvers.cs"] = 2,
        ["src/DevOpsDeck.Core/Features/Pipelines/PipelineRunRules.Jobs.cs"] = 4,
        ["src/DevOpsDeck.Core/Features/Pipelines/PipelineRunRules.Stages.cs"] = 7,
        ["src/DevOpsDeck.Core/Features/Pipelines/PipelineRunRules.cs"] = 5,
        ["src/DevOpsDeck.Core/Features/Pipelines/ProjectPipelineRunRules.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Pipelines/RunFailure.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/DiffThreadAnchor.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/DiffThreads.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/LoadPullRequests.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/MergeQueueState.cs"] = 4,
        ["src/DevOpsDeck.Core/Features/PullRequests/MergeStrategyRules.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/PostedStatuses.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/PullRequestAttention.cs"] = 2,
        ["src/DevOpsDeck.Core/Features/PullRequests/PullRequestMentions.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/PullRequests/PullRequestPresenter.cs"] = 4,
        ["src/DevOpsDeck.Core/Features/PullRequests/PullRequestRules.cs"] = 5,
        ["src/DevOpsDeck.Core/Features/Releases/EnvironmentLine.cs"] = 4,
        ["src/DevOpsDeck.Core/Features/Releases/LineReleases.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Releases/ReleaseAttempts.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Releases/ReleaseAttention.cs"] = 3,
        ["src/DevOpsDeck.Core/Features/Releases/ReleaseGroups.cs"] = 2,
        ["src/DevOpsDeck.Core/Features/Releases/ReleaseSprints.cs"] = 3,
        ["src/DevOpsDeck.Core/Features/Releases/ReleaseWords.cs"] = 3,
        ["src/DevOpsDeck.Core/Features/Sprints/Sprint.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Sprints/SprintFilter.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/Sprints/SprintPhaseRules.cs"] = 1,
        ["src/DevOpsDeck.Core/Features/WorkItems/WorkItemRules.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/Connection/ConnectionErrors.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/Design/Diff/DiffText.cs"] = 2,
        ["src/DevOpsDeck.Core/Shared/Design/Diff/LineMerge.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/Design/Diff/TextChanges.cs"] = 2,
        ["src/DevOpsDeck.Core/Shared/Items/ItemAddress.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/People/TeamMembers.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/Profiles/MergeQueueText.cs"] = 2,
        ["src/DevOpsDeck.Phone/Code/CodePlace.cs"] = 1,
        ["src/DevOpsDeck.Phone/Connection/PhoneSession.cs"] = 3,
        ["src/DevOpsDeck.Phone/Connection/TokenCheckPage.cs"] = 1,
        ["src/DevOpsDeck.Phone/Connection/TokenReport.cs"] = 3,
        ["src/DevOpsDeck.Phone/Links/LinkScreens.cs"] = 1,
        ["src/DevOpsDeck.Phone/Lists/MyWork.cs"] = 2,
        ["src/DevOpsDeck.Phone/Lists/PhoneLists.cs"] = 1,
        ["src/DevOpsDeck.Phone/Load.cs"] = 1,
        ["src/DevOpsDeck.Phone/Navigation.cs"] = 2,
        ["src/DevOpsDeck.Phone/PhoneApp.cs"] = 3,
        ["src/DevOpsDeck.Phone/Pipelines/ApprovalPage.cs"] = 2,
        ["src/DevOpsDeck.Phone/PullRequests/FileRows.cs"] = 1,
        ["src/DevOpsDeck.Phone/Trouble.cs"] = 1,
        ["src/DevOpsDeck.Phone/WorkItems/WorkItemPage.cs"] = 2,
        ["src/DevOpsDeck.Phone/Writing/CommentPage.cs"] = 1,
        ["src/DevOpsDeck.Phone/Writing/SendStep.cs"] = 3,
    };

    [Test]
    public async Task A_switch_over_an_enum_of_ours_names_every_member()
    {
        var sources = AppSources.Files("src", ".cs").ToList();
        var enums = sources.Where(f => !f.Path.StartsWith(ServerValues, StringComparison.Ordinal))
            .SelectMany(f => SourceSwitches.Enums(f.Text))
            .GroupBy(e => e.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.SelectMany(e => e.Members).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var found = sources.Select(f => (f.Path, Count: SourceSwitches.CountWithRest(f.Text, enums)))
            .Where(f => f.Count > 0)
            .ToDictionary(f => f.Path, f => f.Count, StringComparer.Ordinal);

        var wrong = found.Where(f => f.Value > _withRest.GetValueOrDefault(f.Key))
            .Select(f => $"[\"{f.Key}\"] = {f.Value}, // a switch has an arm for the rest: name every member")
            .Concat(_withRest.Where(k => found.GetValueOrDefault(k.Key) < k.Value)
                .Select(k => $"[\"{k.Key}\"] = {found.GetValueOrDefault(k.Key)}, // shrunk: lower it, or take it off the list"));
        await Assert.That(string.Join('\n', wrong.Order(StringComparer.Ordinal))).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task The_switches_with_an_arm_for_the_rest_are_found()
    {
        const string Source = """"
            enum Kind { One, [Some] Two = 4, Three }
            var a = kind switch { Kind.One => 1, _ => 0 };
            var b = kind switch { Kind.One => 1, Kind.Two => 2, Kind.Three => 3 };
            var c = (kind, flag) switch { (Kind.One, true) => 1, (_, _) => 0 };
            var d = kind switch { Kind.One => 1, var other => 0 };
            var e = kind switch { Kind.One when flag => 1, _ when flag => 2, Kind.One => 3, Kind.Two => 4, Kind.Three => 5 };
            var f = number switch { 1 => Kind.One, _ => Kind.Two };
            var g = $"{kind switch { Kind.One => "x", _ => "y" }} {{not code}}";
            // kind switch { Kind.One => 1, _ => 0 };
            var h = "kind switch { Kind.One => 1, _ => 0 }";
            switch (kind) { case Kind.One: break; default: break; }
            switch (kind) { case Kind.One: break; default: throw new Exception(); }
            switch (kind) { case Kind.One: break; }
            """";
        var enums = SourceSwitches.Enums(Source).ToDictionary(e => e.Name, e => e.Members.ToHashSet());

        await Assert.That(enums["Kind"]).IsEquivalentTo(["One", "Two", "Three"]);

        // a, c, d, g and the first statement.
        await Assert.That(SourceSwitches.CountWithRest(Source, enums)).IsEqualTo(5);
    }
}
