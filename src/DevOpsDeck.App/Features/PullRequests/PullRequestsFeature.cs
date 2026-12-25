using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A page that shows pull requests with a selection (home, the Pull requests page). The palette reads the selection's
/// detail pane through <see cref="Shared.Panes.IPanePage.SubjectContent"/> and lists <see cref="PullRequestsFeature.SubjectCommands"/> for it.
/// </summary>
public interface IPullRequestPage
{
    /// <summary>The page's pull requests; null without a connection.</summary>
    PullRequestPanel? PullRequests { get; }
}

/// <summary>
/// Registers the "Pull requests" page (second on the rail) and the palette commands for the selected pull request.
/// The home page composes this slice's public contract: <see cref="PullRequestLists"/> (the two queries as sync
/// sources), <see cref="PullRequestRowViewModel"/> with <see cref="PullRequestRow"/>, and
/// <see cref="PullRequestDetailViewModel"/> with <see cref="PullRequestDetailView"/>.
/// </summary>
public static class PullRequestsFeature
{
    /// <summary>The page's key: <c>--view pullrequests</c>.</summary>
    public const string PageKey = "pullrequests";

    /// <summary>The kind of item a pull request is beside the selection (<see cref="Shared.Items.ItemRef"/>): id the pull request id.</summary>
    public const string ItemKind = "pullrequest";

    /// <summary>Whether the page is left out for <paramref name="project"/>, because Azure DevOps refused the pull requests there.</summary>
    public static bool IsLeftOut(AppSettings settings, ProjectKey project) => AccessSettings.Of(settings, project).LeavesOut(AccessSettings.PageKey(PageKey), AccessArea.PullRequests);

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Pull requests",
            KindIcons.PullRequest,
            RailPlacement.Top,
            context => new PullRequestsViewModel(context.RequireConnection(), context.Services, context.Panes))
        {
            RequiresConnection = true,
            IsOfOneProject = true,
            ListsKinds = [ItemKind],
            Area = AccessArea.PullRequests,
            CreateForAll = context => PullRequestsViewModel.OfAll(context.Services, context.Panes),
        });
        shell.AddView<PullRequestsViewModel>(() => new PullRequestsView());
        shell.AddItemKind(new ItemKindDefinition(ItemKind, "pull request", OpenItem)
        {
            Keys = PullRequestKeyboard.Kind,
            Area = AccessArea.PullRequests,
            Address = Shared.Items.ItemAddressKind.PullRequest,
            Peek = PullRequestPeek.ReadAsync,
            PartAction = PartAction,
        });
        foreach (var feed in PullRequestNotifications.Feeds())
        {
            shell.AddNotificationKind(feed);
        }
        shell.AddView<PullRequestDetailViewModel>(() => new PullRequestDetailView());
        shell.AddView<PublishDraftsForm>(() => new PublishDraftsView());
        shell.AddView<AutoCompleteForm>(() => new AutoCompleteFormView());
        shell.AddPageCommands(PageKey, Commands);
        shell.AddSubjectCommands(SubjectCommands);
    }

    // A pasted address's part, once the tab has read the pull request: the file it names (its diff), else its Files tab.
    internal static string? PartAction(Shared.Items.ItemAddress address) =>
        address.File is { } file ? PullRequestActions.OpenFilePrefix + file
        : address.FilesSection ? PullRequestTabs.ActionPrefix + "files"
        : null;

    // "4821" or "!4821", while connected.
    private static PullRequestItemTab? OpenItem(FeatureContext context, string id) =>
        int.TryParse(id.TrimStart('!'), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            && context.Connection is { } connection
            ? new PullRequestItemTab(number, connection, context.Services, context.Navigator)
            : null;

    // The page's own commands, listed only while it is shown: its views (Mine, All active and the saved ones) and filters.
    private static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is PullRequestsViewModel page)
        {
            if (page.List.ShowsFoldControls)
            {
                yield return new PaletteCommand("Pull requests: expand all groups", () => page.List.ExpandAllGroupsCommand.Execute(null)) { IconKey = "Icon.ChevronDown" };
                yield return new PaletteCommand("Pull requests: collapse all groups", () => page.List.CollapseAllGroupsCommand.Execute(null)) { IconKey = "Icon.ChevronUp" };
            }

            var stored = context.Services.Settings.Current.PullRequestViewOptions.Views;
            foreach (var name in (string[])[PullRequestViews.MineName, PullRequestViews.AllActiveName, .. stored.Select(v => v.Name)])
            {
                yield return new PaletteCommand($"Pull requests: view {name}", () => page.StartAction(PullRequestsViewModel.ViewActionPrefix + name))
                {
                    Detail = "view",
                };
            }

            yield return new PaletteCommand("Pull requests: save view…", () => page.StartAction(PullRequestsViewModel.SaveViewAction)) { Detail = "view" };
            if (page.Views.IsSavedSelected)
            {
                yield return new PaletteCommand("Pull requests: rename view…", () => page.StartAction(PullRequestsViewModel.RenameViewAction)) { Detail = "view" };
                yield return new PaletteCommand("Pull requests: delete view…", () => page.StartAction(PullRequestsViewModel.DeleteViewAction)) { Detail = "view" };
            }

            yield return new PaletteCommand("Pull requests: filter by title or id", () => page.RequestFilterFocus()) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
            yield return page.List.Filter.FlaggedByMe
                ? new PaletteCommand("Pull requests: show all, not only the ones I flagged", () => page.StartAction(PullRequestsViewModel.FilterActionPrefix + "flagged=no"))
                {
                    Detail = "filter",
                    Keywords = "flag flagged",
                    IconKey = "Icon.Flag",
                }
                : new PaletteCommand("Pull requests: show only the ones I flagged", () => page.StartAction(PullRequestsViewModel.FilterActionPrefix + "flagged=yes"))
                {
                    Detail = "filter",
                    Keywords = "flag flagged",
                    IconKey = "Icon.Flag",
                };
            yield return page.List.Filter.Abandoned
                ? new PaletteCommand("Pull requests: hide the abandoned ones", () => page.StartAction(PullRequestsViewModel.FilterActionPrefix + "abandoned=no"))
                {
                    Detail = "filter",
                    Keywords = "abandoned closed",
                    IconKey = "Icon.Filter",
                }
                : new PaletteCommand("Pull requests: show the ones abandoned in the last 30 days", () => page.StartAction(PullRequestsViewModel.FilterActionPrefix + "abandoned=yes"))
                {
                    Detail = "filter",
                    Keywords = "abandoned closed",
                    IconKey = "Icon.Filter",
                };
            if (!page.List.Filter.IsEmpty)
            {
                yield return new PaletteCommand("Pull requests: clear filters", () => page.StartAction(PullRequestsViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
            }
        }

    }

    /// <summary>
    /// The commands on one pull request's detail pane (the page's selection, or a side pane tab's content): its actions,
    /// its tabs, a file diff's while one is open, and its linked work items to open beside. Each acts on that pane only.
    /// </summary>
    internal static IEnumerable<PaletteCommand> SubjectCommands(FeatureContext context, object content)
    {
        if (content is not PullRequestDetailViewModel { HasSelection: true } detail)
        {
            yield break;
        }

        // An abandoned pull request lists Reactivate and what sends nothing: every other write is refused there.
        // Elsewhere Reactivate is left out: "Pull request: reactivate" would read as the selected thread's.
        var abandoned = detail.IsAbandoned;
        foreach (var action in PullRequestActions.All.Where(a => !PullRequestComments.IsSentAtOnceOnThread(a.Name)
            && (abandoned ? PullRequestActions.OnAbandoned.Contains(a) : a != PullRequestActions.Reactivate) && (a != PullRequestActions.NewTag || detail.CanStart(a.Name))))
        {
            yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Shortcut = action.Shortcut, Detail = "selected" }
                .For(action, detail.CanStart(action.Name));
        }

        if (detail.Comments.Drafts is { HasDrafts: true } drafts)
        {
            foreach (var action in (ActionDescriptor[])[.. drafts.CanPublishAny ? [PullRequestActions.PublishDrafts] : Array.Empty<ActionDescriptor>(), PullRequestActions.ShowDrafts])
            {
                yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Detail = "selected", Keywords = "draft comment", IconKey = action.Icon };
            }
        }

        if (detail.TagEditing.CanEdit)
        {
            foreach (var chip in detail.TagEditing.Chips.Where(c => c.CanRemove))
            {
                var tag = chip.Name;
                yield return new PaletteCommand($"Pull request: remove tag {tag}", () => detail.StartAction($"{TagNames.RemoveAction}:{tag}")) { Detail = "tag" };
            }
        }

        // Resolve and Reactivate are sent at once, so their entries name the thread they act on (the selected one), and act
        // on that thread whatever tab shows.
        if (!abandoned && detail.Comments.SelectedThread is { } selectedThread && detail.Selected?.Snapshot is { } pr)
        {
            var (threadId, threadName) = (selectedThread.Id, selectedThread.Thread.Name);
            var (action, verb) = selectedThread.IsUnresolved ? (PullRequestActions.ResolveThread, "resolve") : (PullRequestActions.ReactivateThread, "reactivate");
            yield return new PaletteCommand($"Pull request: {verb} {threadName} (!{pr.Id})", () => detail.Comments.StartNamedThreadAction(action.Name, threadId))
            {
                Shortcut = action.Shortcut,
                Detail = "selected",
                IconKey = action.Icon,
            };
        }

        // Re-queue: one command per check that can run again, named by the check and carrying its evaluation id, so a
        // refresh between listing and Enter cannot make it ask about another check (Q re-queues the one under the cursor).
        foreach (var entry in detail.Checks.Entries.Where(e => e.CanRequeue && e.Row.EvaluationId is not null))
        {
            var (id, name) = (entry.Row.EvaluationId!.Value, entry.Row.Name);
            yield return new PaletteCommand($"Pull request: re-queue {name}", () => detail.Checks.Requeue(id, name))
            {
                Detail = "check",
                IconKey = PullRequestActions.RequeueCheck.Icon,
            };
        }

        // Like or remove your like, one entry per comment of the selected thread (sent at once, Undo in the toast).
        if (!abandoned && detail.Comments.SelectedThread?.Thread is { } thread)
        {
            foreach (var comment in thread.Comments)
            {
                var (threadId, commentId) = (thread.Id, comment.Id);
                var liked = detail.Comments.LikesIt(comment);
                var which = comment.Id == thread.Comments[0].Id ? "comment" : "reply";
                yield return liked
                    ? new PaletteCommand($"Pull request: remove your like from {comment.Author}'s {which}", () => detail.Comments.StartLike(threadId, commentId, like: false)) { Detail = "comment", IconKey = PullRequestActions.RemoveLike.Icon }
                    : new PaletteCommand($"Pull request: like {comment.Author}'s {which}", () => detail.Comments.StartLike(threadId, commentId, like: true)) { Detail = "comment", IconKey = PullRequestActions.Like.Icon };
            }
        }

        // Edit, one entry per own comment of the selected thread, and the description's.
        if (detail.Comments.SelectedThread?.Thread is { } own)
        {
            foreach (var comment in own.Comments.Where(detail.Comments.Editing.CanEdit))
            {
                var name = $"{PullRequestActions.EditComment.Name}:{own.Id.ToString(CultureInfo.InvariantCulture)}:{comment.Id.ToString(CultureInfo.InvariantCulture)}";
                yield return new PaletteCommand($"Pull request: edit your {(comment.Id == own.Comments[0].Id ? "comment" : "reply")} in {own.Name}…", () => detail.StartAction(name))
                {
                    Detail = TimeText.Age(comment.PublishedAt, DateTimeOffset.UtcNow),
                    IconKey = PullRequestActions.EditComment.Icon,
                    Keywords = "change text",
                };
            }
        }

        if (detail.Comments.Editing.DescriptionAction.CanRun)
        {
            var edit = PullRequestActions.EditDescription;
            yield return new PaletteCommand(edit.Title, () => detail.StartAction(edit.Name)) { Detail = "selected", IconKey = edit.Icon, Keywords = "change text" };
        }

        if (detail.ShowsCommentKeys)
        {
            yield return new PaletteCommand("Pull request: expand all comment threads", detail.Comments.ExpandAllThreads) { IconKey = "Icon.ChevronDown" };
            yield return new PaletteCommand("Pull request: collapse all comment threads", detail.Comments.CollapseAllThreads) { IconKey = "Icon.ChevronUp" };
        }

        // The Comments tab's order: the other one (it is remembered for every pull request).
        yield return detail.Comments.ThreadOrder == ThreadOrder.NewestFirst
            ? new PaletteCommand("Pull request: show the comments oldest first", () => detail.StartAction(PullRequestActions.CommentsOldestFirst)) { Detail = "comments" }
            : new PaletteCommand("Pull request: show the comments newest first", () => detail.StartAction(PullRequestActions.CommentsNewestFirst)) { Detail = "comments" };

        foreach (var tab in PullRequestTabs.All)
        {
            yield return new PaletteCommand($"Pull request: show {PullRequestTabs.Name(tab)}", () => detail.StartAction(PullRequestTabs.ActionName(tab)))
            {
                Shortcut = PullRequestTabs.Shortcut(tab),
                Detail = "tab",
            };
        }

        if (detail.IsDiffOpen && detail.FileDiff.HasFoldableThreads)
        {
            yield return new PaletteCommand("Pull request: expand all diff threads", detail.FileDiff.ExpandAllThreads) { IconKey = "Icon.ChevronDown" };
            yield return new PaletteCommand("Pull request: collapse all diff threads", detail.FileDiff.CollapseAllThreads) { IconKey = "Icon.ChevronUp" };
        }

        // A file's diff: its commands while one is open; next and previous file also from the Files tab.
        foreach (var action in PullRequestActions.DiffActions)
        {
            var fromFiles = action == PullRequestActions.NextFile || action == PullRequestActions.PreviousFile || action == PullRequestActions.NextUnresolvedFile;
            if ((detail.IsDiffOpen || (fromFiles && detail.IsFilesTab)) && !(abandoned && action == PullRequestActions.CommentOnLine))
            {
                var title = action == PullRequestActions.FullPageDiff && detail.IsFullPageDiff ? PullRequestActions.LeaveFullPageTitle : action.Title;
                yield return new PaletteCommand(title, () => detail.StartAction(action.Name)) { Shortcut = action.Shortcut, Detail = "file", IconKey = action.Icon };
            }
        }

        // "Send to Claude": opens the dialog; nothing is sent to Azure DevOps.
        if (detail.HasClaude)
        {
            var targets = new List<(string Title, string Name, string Detail)> { ("Pull request: send to Claude", PullRequestActions.SendToClaude, "selected") };
            if (detail.Comments.SelectedThread is not null)
            {
                targets.Add(("Pull request: send the comment thread to Claude", PullRequestActions.SendThreadToClaude, "thread"));
            }

            if (detail.IsDiffOpen || (detail.IsCommitsTab && detail.CommitDiff.FileDiff.File is not null))
            {
                targets.Add(("Pull request: send the selected lines to Claude", PullRequestActions.SendSelectionToClaude, "lines"));
            }

            foreach (var target in targets)
            {
                yield return new PaletteCommand(target.Title, () => detail.StartAction(target.Name))
                {
                    Detail = target.Detail,
                    IconKey = "Icon.Code",
                    Keywords = "claude ai prompt ask help",
                };
            }
        }

        // The linked folder (docs/agents/local-checkouts.md): nothing of these is sent to Azure DevOps.
        if (detail.HasEditor)
        {
            foreach (var action in (ActionDescriptor[])[PullRequestActions.OpenInEditor, PullRequestActions.OpenFolderInEditor, PullRequestActions.LinkFolder])
            {
                if (action == PullRequestActions.OpenInEditor && !detail.HasEditorFile)
                {
                    continue;
                }

                yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name))
                {
                    Shortcut = action.Shortcut,
                    Detail = action == PullRequestActions.OpenInEditor ? "file" : "selected",
                    IconKey = action.Icon,
                    Keywords = "local folder clone editor code",
                };
            }
        }

        // The file tree and viewed marks: on the Files tab and while a diff is open; the tree's column only beside a diff.
        if (detail.IsDiffOpen || detail.IsFilesTab)
        {
            foreach (var action in PullRequestActions.FileTreeActions)
            {
                if ((action == PullRequestActions.ExpandAllFiles || action == PullRequestActions.CollapseAllFiles) && !detail.FileTree.CanFoldAll)
                {
                    continue;
                }

                var besideOnly = action == PullRequestActions.ToggleFileTree || action == PullRequestActions.FocusFileTree;
                if ((besideOnly && !detail.IsDiffOpen) || (action == PullRequestActions.FocusFileTree && !detail.IsFileTreeBeside))
                {
                    continue;
                }

                yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Shortcut = action.Shortcut, Detail = "file", IconKey = action.Icon };
            }

            var hide = !detail.FileTree.HideViewed;
            yield return new PaletteCommand(
                hide ? "Pull request file: hide viewed files" : "Pull request file: show viewed files",
                () => detail.StartAction(PullRequestActions.HideViewedPrefix + (hide ? "on" : "off")))
            {
                Detail = "file",
                IconKey = "Icon.Eye",
            };

            // Which changes the Files tab shows; "since my last review" only when there is one to count from.
            yield return new PaletteCommand("Pull request file: show all changes", () => detail.StartAction(PullRequestActions.ShowAllChanges))
            {
                Detail = "file",
                IconKey = "Icon.File",
            };
            if (detail.ChangeSets[1].IsEnabled)
            {
                yield return new PaletteCommand("Pull request file: show changes since my last review", () => detail.StartAction(PullRequestActions.ShowSinceReview))
                {
                    Detail = "file",
                    IconKey = "Icon.Eye",
                };
            }
        }

        // One commit's changes: on the Commits tab the commit under the cursor; while one is open, its diff's and tree's
        // commands (no comments, threads or viewed marks there).
        if (detail.IsCommitOpen)
        {
            foreach (var action in PullRequestActions.CommitDiffActions)
            {
                if ((action == PullRequestActions.ExpandAllFiles || action == PullRequestActions.CollapseAllFiles) && !detail.CommitDiff.FileTree.CanFoldAll)
                {
                    continue;
                }

                var diffOnly = action != PullRequestActions.NextFile && action != PullRequestActions.PreviousFile && action != PullRequestActions.CloseDiff
                    && action != PullRequestActions.ExpandAllFiles && action != PullRequestActions.CollapseAllFiles;
                if ((diffOnly && !detail.IsCommitDiffOpen) || (action == PullRequestActions.FocusFileTree && !detail.IsFileTreeBeside))
                {
                    continue;
                }

                var title = action == PullRequestActions.ExpandAllFiles ? "Pull request: expand all commit folders"
                    : action == PullRequestActions.CollapseAllFiles ? "Pull request: collapse all commit folders"
                    : action.Title;
                yield return new PaletteCommand(title, () => detail.StartAction(action.Name)) { Shortcut = action.Shortcut, Detail = "commit", IconKey = action.Icon };
            }

            foreach (var action in (ActionDescriptor[])[PullRequestActions.CloseCommit, PullRequestActions.OpenCommitInBrowser])
            {
                yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Shortcut = action.Shortcut, Detail = "commit", IconKey = action.Icon };
            }
        }
        else if (detail.IsCommitsTab && detail.CommitCursor.Current is not null)
        {
            foreach (var action in (ActionDescriptor[])[PullRequestActions.ShowCommit, PullRequestActions.OpenCommitInBrowser])
            {
                yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Shortcut = action.Shortcut, Detail = "commit", IconKey = action.Icon };
            }
        }

        if (!detail.IsDiffOpen && !detail.IsCommitOpen && detail.Comments.SelectedThread?.Thread.FilePath is not null)
        {
            var show = PullRequestActions.ShowInDiff;
            yield return new PaletteCommand(show.Title, () => detail.StartAction(show.Name)) { Detail = "thread", IconKey = "Icon.Comment" };
        }

        // The linked work items the Overview lists (its links), each opened beside as a click on it would.
        foreach (var item in detail.OverviewCursor.Items.Select(i => i.Value).OfType<LinkedWorkItem>())
        {
            var link = item.RefIn(detail.Comments.Connection);
            yield return new PaletteCommand($"Pull request: open {item.Snapshot.Name} beside", () => context.Navigator.OpenBeside(link))
            {
                Detail = item.Title,
                IconKey = KindIcons.WorkItem,
            };
        }
    }
}
