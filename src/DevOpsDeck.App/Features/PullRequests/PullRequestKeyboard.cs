using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull request keys, for a page that shows a <see cref="PullRequestPanel"/> (with <c>ListKeyboard</c>, which
/// moves the selection with j/k and the arrows): O opens in the browser, and A, S, W, X, U, C, Shift+C, P
/// (publish) and D (mark as draft) start the actions; Shift+T opens the tag picker; G flags it and Shift+G removes the flag (G was free for every kind). The comment keys: N a new comment, Shift+J / Shift+K select the
/// next / previous thread (j/k keep moving across the page's rows), and on the selected thread R replies, E resolves,
/// Shift+E reactivates and V shows or hides the earlier replies of a long thread. 1 to 4 show the pane's tabs (Overview,
/// Comments, Files, Commits); no other kind of row uses the digits, so they never clash on home. In a file's diff F7 and
/// Shift+F7 go to the next / previous change and F8 and Shift+F8 to the next / previous file (F8 from the Files tab opens
/// the file after the cursor); O then opens the file in the browser. F7 and F8 were free on every page. The file tree:
/// Shift+V marks the open file (or the tree's cursor's file or folder) viewed, B shows or hides the tree beside a diff, F
/// moves the keys between that tree and the diff; B, F and Shift+V were free for every kind (no kind maps them, and Ctrl+B,
/// Ctrl+F stay the router's and the page's). Z (also free for every kind) gives an open file diff the full page, and
/// leaves it. Shift+O opens the file (the diff's, at the cursor's line; a file row's; the selected thread's) in the editor.
/// </summary>
public static class PullRequestKeyboard
{
    /// <summary>The kind's keys for the router (<see cref="PaneKeys"/>): Enter is the router's (focus the detail pane).</summary>
    public static KeyKind Kind { get; } = new("pull request", ActionFor)
    {
        // Q acts on the check under the detail pane's cursor: never from the list, where that cursor is not highlighted.
        ListNotice = action => action == PullRequestActions.RequeueCheck.Name
            ? "Q re-queues the check under the detail pane's cursor: Enter or l goes there, then j/k to the check."
            : null,
    };

    /// <summary>The Pull requests page's keys now: the selected pull request, the one kind of row it shows.</summary>
    public static PaneKeyMap MapFor(PullRequestsViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var subject = page.SubjectName;
        return new PaneKeyMap(subject, subject is null ? null : Kind, [Kind]);
    }

    /// <summary>The action a key starts, or null: the names <see cref="PullRequestDetailViewModel.StartAction"/> takes.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.A, KeyModifiers.None) => PullRequestActions.Approve.Name,
        (Key.S, KeyModifiers.None) => PullRequestActions.ApproveWithSuggestions.Name,
        (Key.W, KeyModifiers.None) => PullRequestActions.WaitForAuthor.Name,
        (Key.X, KeyModifiers.None) => PullRequestActions.Reject.Name,
        (Key.U, KeyModifiers.None) => PullRequestActions.ResetVote.Name,
        (Key.G, KeyModifiers.None) => PullRequestActions.Flag.Name,
        (Key.G, KeyModifiers.Shift) => PullRequestActions.RemoveFlag.Name,
        (Key.C, KeyModifiers.None) => PullRequestActions.SetAutoComplete.Name,
        (Key.C, KeyModifiers.Shift) => PullRequestActions.CancelAutoComplete.Name,
        (Key.P, KeyModifiers.None) => PullRequestActions.Publish.Name,
        (Key.D, KeyModifiers.None) => PullRequestActions.MarkAsDraft.Name,
        (Key.T, KeyModifiers.Shift) => PullRequestActions.Tags.Name,
        (Key.N, KeyModifiers.None) => PullRequestActions.NewComment.Name,
        (Key.R, KeyModifiers.None) => PullRequestActions.Reply.Name,
        (Key.E, KeyModifiers.None) => PullRequestActions.ResolveThread.Name,
        (Key.E, KeyModifiers.Shift) => PullRequestActions.ReactivateThread.Name,
        (Key.J, KeyModifiers.Shift) => PullRequestActions.NextThread,
        (Key.K, KeyModifiers.Shift) => PullRequestActions.PreviousThread,
        (Key.V, KeyModifiers.None) => PullRequestActions.ExpandThread.Name,
        (Key.D1 or Key.NumPad1, KeyModifiers.None) => PullRequestTabs.ActionName(PullRequestTab.Overview),
        (Key.D2 or Key.NumPad2, KeyModifiers.None) => PullRequestTabs.ActionName(PullRequestTab.Comments),
        (Key.D3 or Key.NumPad3, KeyModifiers.None) => PullRequestTabs.ActionName(PullRequestTab.Files),
        (Key.D4 or Key.NumPad4, KeyModifiers.None) => PullRequestTabs.ActionName(PullRequestTab.Commits),
        (Key.O, KeyModifiers.None) => PullRequestActions.Open.Name,
        (Key.O, KeyModifiers.Shift) => PullRequestActions.OpenInEditor.Name,
        (Key.Q, KeyModifiers.None) => PullRequestActions.RequeueCheck.Name,
        (Key.F7, KeyModifiers.None) => PullRequestActions.NextChange.Name,
        (Key.F7, KeyModifiers.Shift) => PullRequestActions.PreviousChange.Name,
        (Key.F8, KeyModifiers.None) => PullRequestActions.NextFile.Name,
        (Key.F8, KeyModifiers.Shift) => PullRequestActions.PreviousFile.Name,
        (Key.V, KeyModifiers.Shift) => PullRequestActions.ToggleViewed.Name,
        (Key.W, KeyModifiers.Shift) => PullRequestActions.ToggleWholeFile.Name,
        (Key.Down, KeyModifiers.Control | KeyModifiers.Shift) => PullRequestActions.NextWord.Name,
        (Key.Up, KeyModifiers.Control | KeyModifiers.Shift) => PullRequestActions.PreviousWord.Name,
        (Key.B, KeyModifiers.None) => PullRequestActions.ToggleFileTree.Name,
        (Key.F, KeyModifiers.None) => PullRequestActions.FocusFileTree.Name,
        (Key.Z, KeyModifiers.None) => PullRequestActions.FullPageDiff.Name,
        _ => null,
    };
}
