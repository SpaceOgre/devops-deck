using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull request actions, named once: <see cref="PullRequestDetailViewModel.StartAction"/>, the palette, the keys
/// (<see cref="PullRequestKeyboard"/>) and the detail pane's buttons read them. The order is the palette's.
/// </summary>
public static class PullRequestActions
{
    public static ActionDescriptor Approve { get; } = new("approve", "Pull request: approve", "Approve", "A") { Icon = "Icon.Check", Main = 1 };

    public static ActionDescriptor ApproveWithSuggestions { get; } =
        new("approve-suggestions", "Pull request: approve with suggestions", "Approve with suggestions", "S") { Icon = "Icon.Check" };

    public static ActionDescriptor WaitForAuthor { get; } = new("wait", "Pull request: wait for author", "Wait for author", "W") { Icon = "Icon.Waiting" };

    public static ActionDescriptor Reject { get; } = new("reject", "Pull request: reject", "Reject", "X") { Icon = "Icon.Failed" };

    public static ActionDescriptor ResetVote { get; } =
        new("reset", "Pull request: reset my vote", "Reset vote", "U") { ToolTipLabel = "Reset your vote", Icon = "Icon.Undo" };

    public static ActionDescriptor SetAutoComplete { get; } =
        new("autocomplete", "Pull request: set auto-complete", "Set auto-complete", "C") { Icon = "Icon.AutoComplete", Main = 3 };

    public static ActionDescriptor CancelAutoComplete { get; } =
        new("cancel-autocomplete", "Pull request: cancel auto-complete", "Cancel auto-complete", "Shift+C") { Icon = "Icon.AutoComplete" };

    public static ActionDescriptor Publish { get; } = new("publish", "Pull request: publish", "Publish", "P");

    public static ActionDescriptor MarkAsDraft { get; } =
        new("mark-draft", "Pull request: mark as draft", "Mark as draft", "D");

    /// <summary>Makes an abandoned pull request active again (<see cref="ReactivatePullRequest"/>): asks first, no key.</summary>
    public static ActionDescriptor Reactivate { get; } =
        new("reactivate", "Pull request: reactivate", "Reactivate", string.Empty) { ToolTipLabel = "Make it active again", Icon = "Icon.Refresh", Main = 1 };

    public static ActionDescriptor Open { get; } =
        new("open", "Pull request: open in browser", "Open in browser", "O") { ToolTipLabel = "Open in the browser", Icon = "Icon.External" };

    public static ActionDescriptor NewComment { get; } =
        new("new-comment", "Pull request: new comment", "New comment", "N") { ToolTipLabel = "Start a new thread on the pull request", Icon = "Icon.CommentAdd", Main = 2 };

    public static ActionDescriptor Reply { get; } =
        new("reply", "Pull request: reply in the selected thread", "Reply", "R") { ToolTipLabel = "Reply in this thread", Icon = "Icon.Comment" };

    /// <summary>
    /// Re-queue the check under the Overview's cursor (Q, free across the app); the palette lists one "re-queue" command
    /// per check that can run again instead (<c>requeue-check:&lt;n&gt;</c>, n its 1-based place among the checks).
    /// </summary>
    public static ActionDescriptor RequeueCheck { get; } =
        new("requeue-check", "Pull request: re-queue the check under the cursor", "Re-queue", "Q") { ToolTipLabel = "Queue this check again", Icon = "Icon.Refresh" };

    /// <summary>
    /// Likes a comment (<see cref="LikeComment"/>): a direct action, sent at once with Undo in the toast. Started from the
    /// comment's thumb or the palette (one entry per comment of the selected thread); <c>--action
    /// like-comment:&lt;thread&gt;:&lt;comment&gt;</c>. No key: a key needs a comment under a cursor, and the threads' cursor is
    /// on a thread.
    /// </summary>
    public static ActionDescriptor Like { get; } =
        new("like-comment", "Pull request: like a comment", "Like", string.Empty) { Kind = ActionKind.Direct, Icon = "Icon.Like" };

    /// <summary>Removes your like from a comment (<see cref="RemoveCommentLike"/>), as <see cref="Like"/>: <c>remove-like:&lt;thread&gt;:&lt;comment&gt;</c>.</summary>
    public static ActionDescriptor RemoveLike { get; } =
        new("remove-like", "Pull request: remove your like from a comment", "Remove like", string.Empty) { Kind = ActionKind.Direct, Icon = "Icon.Like" };

    /// <summary>The prefix of <c>requeue-check:&lt;n&gt;</c>: the check at that 1-based place.</summary>
    public const string RequeueCheckPrefix = "requeue-check:";

    /// <summary>
    /// <c>comments-newest-first</c> and <c>comments-oldest-first</c>: the Comments tab's order, remembered for every pull
    /// request (the palette lists the one not chosen; no key: it is switched rarely).
    /// </summary>
    public const string CommentsNewestFirst = "comments-newest-first";

    /// <inheritdoc cref="CommentsNewestFirst"/>
    public const string CommentsOldestFirst = "comments-oldest-first";

    /// <summary>The Files tab's change set (its drop-down, the palette, <c>--action</c>): all of the pull request's changes.</summary>
    public const string ShowAllChanges = "all-changes";

    /// <inheritdoc cref="ShowAllChanges"/>
    public const string ShowSinceReview = "changes-since-review";

    /// <summary>Opens the Files tab's "All changes / Since my last review" drop-down (<c>--action</c>, for screenshots).</summary>
    public const string ShowChangeChoices = "changes-choices";

    public static ActionDescriptor ResolveThread { get; } =
        new("resolve-thread", "Pull request: resolve the selected thread", "Resolve", "E") { ToolTipLabel = "Resolve this thread", Kind = ActionKind.Direct, Icon = "Icon.Check" };

    public static ActionDescriptor ReactivateThread { get; } =
        new("reactivate-thread", "Pull request: reactivate the selected thread", "Reactivate", "Shift+E") { ToolTipLabel = "Reactivate this thread", Kind = ActionKind.Direct, Icon = "Icon.Refresh" };

    public static ActionDescriptor ExpandThread { get; } =
        new("expand-thread", "Pull request: show or hide the earlier replies of the selected thread", "Show all replies", "V")
        {
            ToolTipLabel = "Show or hide the earlier replies",
        };

    /// <summary>
    /// G: flags the pull request (Azure DevOps' reviewer flag, "I have started looking at this"; <see cref="FlagPullRequest"/>).
    /// Direct with Undo when I review it; when I do not, it asks first, as it adds me as an optional reviewer. G was free
    /// for every kind.
    /// </summary>
    public static ActionDescriptor Flag { get; } =
        new("flag", "Pull request: flag", "Flag", "G") { ToolTipLabel = "Flag it: you have started looking at it", Kind = ActionKind.Direct, Icon = "Icon.Flag" };

    /// <summary>Shift+G: removes my flag (only the flag: the reviewer entry stays). Direct with Undo.</summary>
    public static ActionDescriptor RemoveFlag { get; } =
        new("remove-flag", "Pull request: remove your flag", "Remove flag", "Shift+G") { ToolTipLabel = "Remove your flag", Kind = ActionKind.Direct, Icon = "Icon.Flag" };

    /// <summary>
    /// Shift+O: the file (in a diff at the cursor's line, a file row, or the selected thread's file) in the editor, from the
    /// folder linked to the repository. Sends nothing (see docs/agents/local-checkouts.md).
    /// </summary>
    public static ActionDescriptor OpenInEditor { get; } =
        new("open-in-editor", "Pull request file: open in editor", "Open in editor", "Shift+O") { ToolTipLabel = "Open the file in your editor", Icon = "Icon.Code" };

    public static ActionDescriptor OpenFolderInEditor { get; } =
        new("open-folder-in-editor", "Repository: open folder in editor", "Open folder in editor", string.Empty) { Icon = "Icon.Folder" };

    public static ActionDescriptor LinkFolder { get; } =
        new("link-folder", "Repository: link a folder", "Link a folder", string.Empty) { Icon = "Icon.Folder" };

    /// <summary>The <c>--action</c> names that open "Send to Claude" (they only show the dialog).</summary>
    public const string SendToClaude = "send-to-claude";

    public const string SendThreadToClaude = "send-thread-to-claude";

    public const string SendSelectionToClaude = "send-selection-to-claude";

    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Pull request", "the pull request's id");

    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Pull request", "the pull request's");

    /// <summary>Every action, in the palette's order.</summary>
    /// <summary>Opens the tag picker; what it adds is sent by <c>add-tag</c> and <c>create-tag</c>.</summary>
    public static ActionDescriptor Tags { get; } =
        new("tags", "Pull request: add a tag…", "Tag", "Shift+T") { ToolTipLabel = "Add a tag", Kind = ActionKind.Local };

    /// <summary>New tag…, on a completed one: the dialog on its merge commit and target branch (<see cref="TagMergeCommit"/>).</summary>
    public static ActionDescriptor NewTag { get; } = NewGitTag.On("Pull request", "the commit it was merged as");

    public static IReadOnlyList<ActionDescriptor> All { get; } =
        [Reactivate, Publish, Approve, ApproveWithSuggestions, WaitForAuthor, Reject, ResetVote, Flag, RemoveFlag, SetAutoComplete, CancelAutoComplete, MarkAsDraft, Tags,
            NewComment, Reply, ResolveThread, ReactivateThread, ExpandThread, NewTag, Open, CopyId, CopyLink];

    /// <summary>The actions of <see cref="All"/> an abandoned pull request takes: Reactivate and what sends nothing.</summary>
    public static IReadOnlyList<ActionDescriptor> OnAbandoned { get; } = [Reactivate, ExpandThread, Open, CopyId, CopyLink];

    /// <summary>Publishes the drafts on the pull request that can go now; always asks. In the palette and More while there are any.</summary>
    public static ActionDescriptor PublishDrafts { get; } =
        new(PullRequests.PublishDrafts.Name, "Pull request: publish my drafts", "Publish my drafts", string.Empty) { Icon = "Icon.Draft" };

    /// <summary>The Comments tab at the first draft.</summary>
    public static ActionDescriptor ShowDrafts { get; } =
        new("show-drafts", "Pull request: show my drafts", "Show my drafts", string.Empty) { Icon = "Icon.Draft" };

    /// <summary>F7 in an open file diff: the next change.</summary>
    public static ActionDescriptor NextChange { get; } = new("next-change", "Pull request file: next change", "Next change", "F7") { Icon = "Icon.ChevronDown" };

    /// <summary>Shift+F7: the previous change.</summary>
    public static ActionDescriptor PreviousChange { get; } =
        new("previous-change", "Pull request file: previous change", "Previous change", "Shift+F7") { Icon = "Icon.ChevronUp" };

    /// <summary>F8: the next file's diff (from the file list, the file after the cursor).</summary>
    public static ActionDescriptor NextFile { get; } = new("next-file", "Pull request file: next file", "Next file", "F8");

    /// <summary>Shift+F8: the previous file's diff.</summary>
    public static ActionDescriptor PreviousFile { get; } =
        new("previous-file", "Pull request file: previous file", "Previous file", "Shift+F8");

    /// <summary>Back to the file list (Esc in the detail pane, or the back button).</summary>
    public static ActionDescriptor CloseDiff { get; } =
        new("close-diff", "Pull request file: back to the files", "Files", "Esc") { ToolTipLabel = "Back to the changed files", Icon = "Icon.Back" };

    /// <summary>Z while a file's diff is open: the diff takes the app's content area, and Z again (or Esc) leaves it.</summary>
    public static ActionDescriptor FullPageDiff { get; } =
        new("full-page-diff", "Pull request file: full-page diff", "Full-page diff", "Z")
        {
            ToolTipLabel = "Give the diff the whole content area, or leave full page",
            Icon = "Icon.FullPage",
        };

    /// <summary>The palette's title of <see cref="FullPageDiff"/> while the diff has the full page.</summary>
    public const string LeaveFullPageTitle = "Pull request file: leave full-page diff";

    /// <summary>Unified or side by side (no key: the button, the palette, <c>diff-mode:</c>).</summary>
    public static ActionDescriptor ToggleDiffMode { get; } =
        new("toggle-diff-mode", "Pull request file: switch between unified and side by side", "Side by side", string.Empty) { Icon = "Icon.Columns" };

    /// <summary>Shift+W: every line of the file, kept for the next file (Shift+W was free for every kind).</summary>
    public static ActionDescriptor ToggleWholeFile { get; } =
        new("toggle-whole-file", "Pull request file: show the whole file or only the changes", "Whole file", "Shift+W")
        {
            ToolTipLabel = "Show every line of the file",
        };

    /// <summary>Ctrl+F in a diff: the find box (the diff view's key, as the job log's, and the page's on the Pull requests page).</summary>
    public static ActionDescriptor FindInFile { get; } =
        new("find-in-file", "Pull request file: find in the file", "Find", "Ctrl+F") { ToolTipLabel = "Find in the file", Icon = "Icon.Search" };

    /// <summary>F3 in a diff: the next found place (the diff view's key: a kind key would take F3 from the job log on home).</summary>
    public static ActionDescriptor FindNext { get; } = new("find-next", "Pull request file: next match", "Next match", "F3") { Icon = "Icon.Search" };

    /// <summary>Shift+F3 in a diff: the previous found place.</summary>
    public static ActionDescriptor FindPrevious { get; } = new("find-previous", "Pull request file: previous match", "Previous match", "Shift+F3") { Icon = "Icon.Search" };

    /// <summary>Ctrl+Shift+Down: the highlighted word's next place (Visual Studio's key for the next highlighted reference).</summary>
    public static ActionDescriptor NextWord { get; } =
        new("next-word", "Pull request file: next place of the highlighted word", "Next place of the word", "Ctrl+Shift+Down");

    /// <summary>Ctrl+Shift+Up: the highlighted word's previous place.</summary>
    public static ActionDescriptor PreviousWord { get; } =
        new("previous-word", "Pull request file: previous place of the highlighted word", "Previous place of the word", "Ctrl+Shift+Up");

    /// <summary>Shows every unchanged line.</summary>
    public static ActionDescriptor ExpandAll { get; } =
        new("expand-all", "Pull request file: show all unchanged lines", "Show all lines", string.Empty);

    public static ActionDescriptor CopyPath { get; } =
        new("copy-path", "Pull request file: copy path", "Copy path", string.Empty) { ToolTipLabel = "Copy the file's path", Icon = "Icon.Copy" };

    /// <summary>O while a diff is open.</summary>
    public static ActionDescriptor OpenFileInBrowser { get; } =
        new("open-file-in-browser", "Pull request file: open in browser", "Open in browser", "O") { ToolTipLabel = "Open the file's diff in the browser", Icon = "Icon.External" };

    /// <summary>
    /// N while a diff is open: a new thread on the line under the cursor, or on the text selected in the diff (a range).
    /// The "+" in a line's gutter starts it too.
    /// </summary>
    public static ActionDescriptor CommentOnLine { get; } =
        new("comment-on-line", "Pull request file: comment on the current line", "Comment on line", "N")
        {
            ToolTipLabel = "Start a new thread on this line (or on the text selected)",
            Icon = "Icon.CommentAdd",
        };

    /// <summary>Hides or shows the resolved threads in the diff (shown folded to one line by default).</summary>
    public static ActionDescriptor ToggleResolvedInDiff { get; } =
        new("toggle-resolved", "Pull request file: hide or show resolved threads", "Hide resolved", string.Empty);

    /// <summary>
    /// Opens the diff of the next file (after the one open, or the first) with an unresolved thread, at that thread.
    /// </summary>
    public static ActionDescriptor NextUnresolvedFile { get; } =
        new("next-unresolved-file", "Pull request: next unresolved thread in the files", "Next unresolved", string.Empty);

    /// <summary>The selected thread in its file's diff (the Comments tab's "Show in diff").</summary>
    public static ActionDescriptor ShowInDiff { get; } =
        new("show-in-diff", "Pull request: show the selected thread in its file's diff", "Show in diff", string.Empty)
        {
            ToolTipLabel = "Open the file's diff at this thread",
        };

    /// <summary>The file diff's actions, for the palette while a diff is open (next and previous file also from the file list).</summary>
    public static IReadOnlyList<ActionDescriptor> DiffActions { get; } =
        [CommentOnLine, NextChange, PreviousChange, NextFile, PreviousFile, NextUnresolvedFile, FullPageDiff, ToggleResolvedInDiff, ToggleDiffMode, ToggleWholeFile, FindInFile, FindNext, FindPrevious,
            NextWord, PreviousWord, ExpandAll, CopyPath,
            OpenFileInBrowser, CloseDiff];

    /// <summary>B while a diff is open: hides the file tree beside it for a full-width diff, or shows it.</summary>
    public static ActionDescriptor ToggleFileTree { get; } =
        new("toggle-file-tree", "Pull request file: show or hide the file tree beside the diff", "File tree", "B")
        {
            ToolTipLabel = "Show or hide the file tree beside the diff",
            Icon = "Icon.Sidebar",
        };

    /// <summary>F while a diff is open with the tree beside it: the keys go to the tree, or back to the diff.</summary>
    public static ActionDescriptor FocusFileTree { get; } =
        new("focus-file-tree", "Pull request file: move the keys between the file tree and the diff", "Focus the file tree", "F") { Icon = "Icon.Sidebar" };

    /// <summary>Expands every folder of the file tree.</summary>
    public static ActionDescriptor ExpandAllFiles { get; } =
        new("expand-all-files", "Pull request: expand all file folders", "Expand all", string.Empty) { ToolTipLabel = "Expand every folder", Icon = "Icon.ChevronDown" };

    /// <summary>Collapses every folder of the file tree (the open file's stay open).</summary>
    public static ActionDescriptor CollapseAllFiles { get; } =
        new("collapse-all-files", "Pull request: collapse all file folders", "Collapse all", string.Empty) { ToolTipLabel = "Collapse every folder", Icon = "Icon.ChevronUp" };

    /// <summary>Shift+V: marks the open file (or the tree's cursor's file or folder) viewed, or not.</summary>
    public static ActionDescriptor ToggleViewed { get; } =
        new("toggle-viewed", "Pull request file: mark as viewed or not viewed", "Viewed", "Shift+V") { ToolTipLabel = "Mark the file as viewed", Icon = "Icon.Eye" };

    /// <summary>Opens the next file (after the one open or under the cursor, round) that is not viewed.</summary>
    public static ActionDescriptor NextUnviewedFile { get; } =
        new("next-unviewed-file", "Pull request file: next file not viewed", "Next not viewed", string.Empty);

    /// <summary>The file tree's actions (the palette lists them while a diff is open or the Files tab is shown).</summary>
    public static IReadOnlyList<ActionDescriptor> FileTreeActions { get; } =
        [ToggleViewed, NextUnviewedFile, ToggleFileTree, FocusFileTree, ExpandAllFiles, CollapseAllFiles];

    /// <summary><c>--action files-filter:&lt;text&gt;</c>: filters the file tree (empty: clears it).</summary>
    public const string FilesFilterPrefix = "files-filter:";

    /// <summary><c>--action hide-viewed:on</c> or <c>hide-viewed:off</c>: the tree's Hide viewed.</summary>
    public const string HideViewedPrefix = "hide-viewed:";

    /// <summary><c>--action line:&lt;n&gt;</c> or <c>line:left:&lt;n&gt;</c>: puts the diff's line cursor on a line of the new (or original) side.</summary>
    public const string LinePrefix = "line:";

    /// <summary><c>--action open-file:&lt;path or number&gt;</c>: opens a file's diff (a path from the root, or its place in the Files tab from 1).</summary>
    public const string OpenFilePrefix = "open-file:";

    /// <summary><c>--action find:&lt;text&gt;</c>: opens a diff's find box with the text (screenshots, tests).</summary>
    public const string FindPrefix = "find:";

    /// <summary><c>--action find-case:on</c> or <c>find-case:off</c>: the find box's match case.</summary>
    public const string FindCasePrefix = "find-case:";

    /// <summary><c>--action word:&lt;identifier&gt;</c>: highlights a word in a diff, as a click in it does (empty: none).</summary>
    public const string WordPrefix = "word:";

    /// <summary><c>--action diff-mode:unified</c> or <c>diff-mode:side-by-side</c>.</summary>
    public const string DiffModePrefix = "diff-mode:";

    /// <summary>
    /// <c>--action open-commit:&lt;id or number&gt;</c>: opens a commit's changes in the pane (at least 4 hex digits of its
    /// id, or its place on the Commits tab from 1); waits for the commits when they are not read yet.
    /// </summary>
    public const string OpenCommitPrefix = "open-commit:";

    /// <summary>Shows the changes of the commit under the Commits tab's cursor (Enter on it, a click).</summary>
    public static ActionDescriptor ShowCommit { get; } =
        new("show-commit", "Pull request commit: show its changes", "Show changes", "Enter") { ToolTipLabel = "Show the commit's changes in the pane" };

    /// <summary>Back from a commit's changes to the Commits tab, the commit still under the cursor.</summary>
    public static ActionDescriptor CloseCommit { get; } =
        new("close-commit", "Pull request commit: back to the commits", "Commits", "Esc") { ToolTipLabel = "Back to the commits", Icon = "Icon.Back" };

    /// <summary>Opens the open commit's page (or the one under the cursor) in the browser.</summary>
    public static ActionDescriptor OpenCommitInBrowser { get; } =
        new("open-commit-in-browser", "Pull request commit: open in browser", "Open in browser", "Shift+Enter") { ToolTipLabel = "Open the commit in the browser", Icon = "Icon.External" };

    /// <summary>
    /// What a commit's diff offers of the file diff's and the tree's actions (the palette while a commit is open): no
    /// comments, threads or viewed marks, which belong to the pull request's iterations.
    /// </summary>
    public static IReadOnlyList<ActionDescriptor> CommitDiffActions { get; } =
        [NextChange, PreviousChange, NextFile, PreviousFile, ToggleDiffMode, ToggleWholeFile, FindInFile, FindNext, FindPrevious, NextWord,
            PreviousWord, ExpandAll, CopyPath, OpenFileInBrowser, CloseDiff,
            ToggleFileTree, FocusFileTree, ExpandAllFiles, CollapseAllFiles];

    /// <summary>
    /// Edits a comment the signed-in person wrote (the pencil on it): <c>edit-comment:&lt;thread&gt;:&lt;comment&gt;</c>, or without them
    /// the newest own one of the selected thread.
    /// </summary>
    public static ActionDescriptor EditComment { get; } = new("edit-comment", "Pull request: edit your comment…", "Edit", string.Empty) { ToolTipLabel = "Edit your comment", Icon = "Icon.Draft" };

    /// <summary>Edits the description (the pencil beside it).</summary>
    public static ActionDescriptor EditDescription { get; } = new("edit-description", "Pull request: edit the description…", "Edit", string.Empty) { ToolTipLabel = "Edit the description", Icon = "Icon.Draft" };

    /// <summary>The actions on the selected comment thread (a second subject, besides the pull request).</summary>
    public static IReadOnlyList<ActionDescriptor> ThreadActions { get; } = [Reply, ResolveThread, ReactivateThread];

    /// <summary>The actions of the Comments tab with a dialog: started from another tab, they show the Comments tab first.</summary>
    public static IReadOnlyList<ActionDescriptor> CommentActions { get; } = [NewComment, Reply, ResolveThread, ReactivateThread];

    /// <summary><c>--action</c> and key name: selects the next comment thread shown (Shift+J).</summary>
    public const string NextThread = "next-thread";

    /// <summary><c>--action</c> and key name: selects the previous comment thread shown (Shift+K).</summary>
    public const string PreviousThread = "previous-thread";

    /// <summary>The action that gives <paramref name="vote"/>.</summary>
    public static ActionDescriptor ForVote(PullRequestVote vote) => vote switch
    {
        PullRequestVote.Approve => Approve,
        PullRequestVote.ApproveWithSuggestions => ApproveWithSuggestions,
        PullRequestVote.WaitForAuthor => WaitForAuthor,
        PullRequestVote.Reject => Reject,
        PullRequestVote.Reset => ResetVote,
    };
}
