using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// One commit's changes in the pane (the Commits tab's Enter or click): the commit's files as a tree, then a file's diff
/// with the tree beside it while the pane has room, as the Files tab and its diff. Esc goes from the diff to the commit's
/// files and from there to the Commits tab, the commit still under the cursor. A refresh never closes it (the commit does
/// not change); another pull request does, and coming back shows the Commits tab (the commit is not reopened).
/// </summary>
public sealed partial class PullRequestDetailViewModel
{
    // The open commit's tree: its rows' commands (no viewed box, no comment count).
    private static readonly IRelayCommand _noComments = new RelayCommand<FileRow?>(_ => { });

    private readonly OpenCommitFiles _commitFiles;

    // The commit to open once the commits are read (--action open-commit:… before the Commits tab loaded).
    private string? _pendingCommit;

    /// <summary>One commit's changes, shown in place of the tabs while <see cref="IsCommitOpen"/>.</summary>
    public CommitDiffViewModel CommitDiff { get; private set; } = null!;

    /// <summary>A commit's changes take the pane (its files, or a file's diff).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaneLinks), nameof(IsTabsShown), nameof(ShowsCommentKeys), nameof(ShowsNewCommentKey), nameof(IsFileTreeBeside),
        nameof(IsDiffAreaShown), nameof(IsCommitListShown), nameof(ShownFileTree), nameof(ShownFileDiff), nameof(IsCommitListKeys),
        nameof(ShowsFullPrHeader), nameof(IsFilesAreaShown), nameof(ShowsOverviewBody), nameof(ShowsCommentsBody), nameof(ShowsCommitsBody))]
    public partial bool IsCommitOpen { get; private set; }

    /// <summary>A file of the open commit shows its diff (Esc: back to the commit's files).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaneLinks), nameof(IsFileTreeBeside), nameof(IsDiffGridShown), nameof(IsCommitListShown),
        nameof(IsAnyDiffShown), nameof(ShowsEditorKey), nameof(IsCommitListKeys), nameof(IsFileTreeShown), nameof(IsFilesAreaShown), nameof(ShowsEscToFiles))]
    public partial bool IsCommitDiffOpen { get; private set; }

    /// <summary>A pull request file's diff or a commit's: the pane shows the diff area.</summary>
    public bool IsDiffAreaShown => HasSelection && (IsDiffOpen || IsCommitOpen);

    /// <summary>A file's diff shows (the pull request's or a commit's), with the tree beside it while there is room.</summary>
    public bool IsDiffGridShown => IsDiffOpen || IsCommitDiffOpen;

    /// <summary>The footer names a diff's keys (F7, F8, B): a pull request file's or a commit's.</summary>
    public bool IsAnyDiffShown => IsDiffOpen || IsCommitDiffOpen;

    /// <summary>The open commit's files take the pane (no file's diff yet).</summary>
    public bool IsCommitListShown => IsCommitOpen && !IsCommitDiffOpen;

    /// <summary>The footer names Esc commits (on the commit's files).</summary>
    public bool IsCommitListKeys => IsCommitListShown;

    /// <summary>The tree beside the diff: the open commit's, else the pull request's.</summary>
    public FileTreeViewModel ShownFileTree => IsCommitOpen ? CommitDiff.FileTree : FileTree;

    /// <summary>The diff shown: the open commit's, else the pull request's.</summary>
    public FileDiffViewModel ShownFileDiff => IsCommitOpen ? CommitDiff.FileDiff : FileDiff;

    // The keys' links while a commit is open: its diff (or the tree beside it, when it has the keys), else its files.
    private IPaneLinks CommitLinks => IsCommitDiffOpen
        ? (IsFileTreeFocused && TreeColumn.Shown ? CommitDiff.FileTree : CommitDiff.FileDiff)
        : CommitDiff.FileTree;

    private CommitDiffViewModel CreateCommitDiff(DiffMode mode)
    {
        FileTreeViewModel? tree = null;
        tree = new FileTreeViewModel(
            f => new FileRow(f, OpenCommitFileCommand, _noComments)
            {
                OpenInBrowser = OpenCommitFileInBrowserCommand,
                OpenInEditor = HasEditor ? OpenCommitFileInEditorCommand : null,
            },
            (_, _) => { },
            row => OpenCommitFileInBrowserAsync(row.File))
        {
            MarksViewed = false,

            // Esc on the commit's files (nothing to clear): back to the Commits tab. Beside its diff with the keys: back to
            // the diff.
            Back = () =>
            {
                if (IsCommitDiffOpen)
                {
                    if (!IsFileTreeFocused)
                    {
                        return false;
                    }

                    IsFileTreeFocused = false;
                    return true;
                }

                CloseCommit();
                return true;
            },
        };
        tree.BackRequested += (_, _) =>
        {
            if (IsCommitDiffOpen)
            {
                FileTreeFocusRequested?.Invoke(this, false);
            }
        };
        var diff = new FileDiffViewModel(_commitFiles, mode)
        {
            CommentsOffReason = CommitDiffViewModel.CommentsOffText,
            MarksViewed = false,
            BackText = "Back to the commit's files",
            BackToolTip = "Back to the commit's files (Esc)",
            OpenInBrowserToolTip = "Open the file in the commit's page in the browser (O)",
        };
        return new CommitDiffViewModel(tree, diff);
    }

    /// <summary>
    /// Opens <paramref name="commit"/>'s changes in the pane: its files (read once, kept while it stays the open commit:
    /// opening it again reads nothing), the first one under the cursor. Shows the Commits tab first when another shows.
    /// </summary>
    public void OpenCommitDiff(CommitRow? commit)
    {
        if (commit is null || Selected?.Snapshot is not { } pr)
        {
            return;
        }

        if (!IsCommitsTab || IsDiffOpen)
        {
            ShowTab(PullRequestTab.Commits);
        }

        CommitCursor.MoveTo(commit);

        // As opening a file's diff does: the pull request is now the user's pick, also one the page had chosen by itself, so
        // a refresh that moves it does not give its place to the list's first row, which would close the commit.
        ((IRowSelection)Selection).SelectRow(Selected);
        var same = CommitDiff.Commit?.Id == commit.Id && (CommitDiff.Loaded is not null || CommitDiff.Files.IsLoading);
        if (!same)
        {
            CloseCommitFile();
            CommitDiff.FileDiff.Forget();
            CommitDiff.FileTree.Clear();
            CommitDiff.SetLoaded(null);
            CommitDiff.SetCommit(commit.Commit, pr.Id, _lists.Now);
            CommitDiff.Files.Stop();

            // The client puts only a 40 hex digit id in an address: another one is refused here, with the error line.
            if (!GitClient.IsObjectId(commit.Id))
            {
                CommitDiff.SetRefused($"Could not load the commit's changes: \"{commit.ShortId}\" is not a 40 hex digit commit id.");
            }
            else
            {
                CommitDiff.SetRefused(null);
                StartCommitFiles(pr, commit.Commit);
            }
        }

        IsCommitOpen = true;
    }

    // Reads the open commit's changes.
    private void StartCommitFiles(PullRequestSnapshot pr, PullRequestCommit commit)
    {
        var connection = _lists.Connection;
        var pullRequestId = pr.Id;
        CommitDiff.Files.Start(
            ct => LoadCommitFiles.LoadAsync(connection, pr, commit.Id, ct),
            files =>
            {
                // Applied while the same pull request (by id: a refresh may re-create its row) shows this commit.
                if (Selected is { } row && row.Id == pullRequestId && CommitDiff.Commit?.Id == commit.Id)
                {
                    ApplyCommitFiles(files);
                }
            },
            "Could not load the commit's changes");
    }

    // F5 on an open commit: its changes, or its open file's diff, read again only where that read failed (a commit's
    // changes and files do not change).
    private void RetryCommit(long since)
    {
        if (!IsCommitOpen || CommitDiff.Commit is not { } commit || Selected?.Snapshot is not { } pr || CommitDiff.Refused is not null)
        {
            return;
        }

        if (CommitDiff.Files.Failed && !CommitDiff.Files.StartedSince(since))
        {
            StartCommitFiles(pr, commit);
        }
        else if (IsCommitDiffOpen)
        {
            CommitDiff.FileDiff.RetryIfFailed(since);
        }
    }

    /// <summary>Back to the Commits tab (Esc on the commit's files, the back button): the commit stays under the cursor.</summary>
    [RelayCommand]
    public void CloseCommit()
    {
        if (!IsCommitOpen)
        {
            return;
        }

        CloseCommitFile();
        IsCommitOpen = false;
    }

    /// <summary>A file of the open commit clicked (or Enter on it): its diff, with the tree beside it while there is room.</summary>
    [RelayCommand]
    public void OpenCommitFile(FileRow? file)
    {
        var files = CommitDiff.FileTree.FileRows;
        var index = _commitFiles.PlaceOf(file);
        if (index < 0 || !IsCommitOpen)
        {
            return;
        }

        // The mode may have been switched in the pull request's own diff since.
        CommitDiff.FileDiff.SetMode(_settings.Current.DiffOptions.Mode);
        CommitDiff.FileDiff.ApplyWholeFile(_settings.Current.DiffOptions.WholeFile);
        CommitDiff.FileDiff.Show(file!.File, index, files.Count);
        IsCommitDiffOpen = true;
        CommitDiff.FileTree.SetOpen(file.Path);
        CommitDiff.FileTree.PutCursor(file);
    }

    /// <summary>A file's browser button in the commit's tree: the commit's page in the browser at that file.</summary>
    [RelayCommand]
    public Task OpenCommitFileInBrowser(FileRow? file) => file is null ? Task.CompletedTask : OpenCommitFileInBrowserAsync(file.File);

    /// <summary>The open commit's page in the browser (its header's button, Shift+Enter on the Commits tab).</summary>
    [RelayCommand]
    public Task OpenShownCommitInBrowserAsync() =>
        CommitDiff.Commit is { } commit ? OpenCommitIdInBrowserAsync(commit.Id, commit.ShortId) : Task.CompletedTask;

    /// <summary>Copies the open commit's full id (its header's button).</summary>
    [RelayCommand]
    public Task CopyShownCommitIdAsync() =>
        CommitDiff.Commit is not { } commit
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.Copy($"the commit id {commit.ShortId}", commit.Id, $"Copied {commit.Id}", _clipboard.SetTextAsync));

    // Leaves the commit's file diff for its files (Esc in the diff, the back button).
    private void CloseCommitFile()
    {
        if (IsCommitDiffOpen)
        {
            IsCommitDiffOpen = false;
            IsFileTreeFocused = false;
            CommitDiff.FileDiff.Load.Stop();
            CommitDiff.FileTree.SetOpen(null);
        }
    }

    // Another pull request: the commit and what was read of it go.
    private void ForgetCommit()
    {
        CloseCommit();
        _pendingCommit = null;
        _commitFiles.Pending = null;
        CommitDiff.Files.Stop();
        CommitDiff.FileDiff.Forget();
        CommitDiff.FileTree.Clear();
        CommitDiff.SetLoaded(null);
        CommitDiff.SetCommit(null, 0, _lists.Now);
        CommitDiff.SetRefused(null);
    }

    private void ApplyCommitFiles(CommitFiles files)
    {
        CommitDiff.SetLoaded(files);
        CommitDiff.FileTree.Show(files.Files.Shown, null);

        // The cursor on the first row shown: the first file a row shows, else the first row (a folder).
        var tree = CommitDiff.FileTree;
        if ((tree.Rows.FirstOrDefault(r => r is FileRow) ?? tree.Rows.FirstOrDefault()) is { } first)
        {
            tree.PutCursor(first);
        }

        _commitFiles.OpenPending();
    }

    private Task OpenCommitFileInBrowserAsync(ChangedFile file) =>
        CommitDiff.Commit is not { } commit || Selected?.Snapshot is not { } pr || OpenInBrowser.CommitUrl(_lists.Connection, pr, commit.Id) is not { } url
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.OpenInBrowser(
                file.Path.TrimStart('/'), $"commit {commit.ShortId}'s page at the file, the", new Uri($"{url.AbsoluteUri}?path={Uri.EscapeDataString(file.Path)}"), _launcher.OpenAsync));

    private Task OpenCommitIdInBrowserAsync(string id, string shortId) =>
        Selected?.Snapshot is not { } pr || OpenInBrowser.CommitUrl(_lists.Connection, pr, id) is not { } url
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.OpenInBrowser(shortId, "the commit's", url, _launcher.OpenAsync));

    // open-commit:<id or number>: a commit of the Commits tab by at least 4 hex digits of its id, or its place from 1.
    private bool OpenCommitNamed(string which)
    {
        if (!HasSelection || which.Length == 0)
        {
            return false;
        }

        if (Selected?.Commits is null)
        {
            // The commits are not read yet: open it once they are.
            _pendingCommit = which;
            ShowTab(PullRequestTab.Commits);
            return true;
        }

        var rows = CommitRows;
        var commit = int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= rows.Count && which.Length <= 3
            ? rows[number - 1]
            : which.Length >= 4 ? rows.FirstOrDefault(r => r.Id.StartsWith(which, StringComparison.OrdinalIgnoreCase)) : null;
        if (commit is null)
        {
            return false;
        }

        OpenCommitDiff(commit);
        return true;
    }

    // The commits were shown: a commit asked for before they were read opens now.
    private void OpenPendingCommit()
    {
        if (_pendingCommit is { } pending && Selected?.Commits is not null)
        {
            _pendingCommit = null;
            _ = OpenCommitNamed(pending);
        }
    }

    // The actions while a commit is open (keys, palette, --action): its diff's and tree's; comments, threads and viewed
    // marks are off (they belong to the pull request's iterations). Null: not a commit action (the pull request's own
    // actions, the tabs).
    private bool? StartCommitAction(string name)
    {
        if (name.StartsWith(PullRequestActions.OpenCommitPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return OpenCommitNamed(name[PullRequestActions.OpenCommitPrefix.Length..]);
        }

        if (PullRequestActions.ShowCommit.Is(name))
        {
            if (!IsCommitsTab || IsCommitOpen || CommitCursor.Current?.Value is not CommitRow current)
            {
                return false;
            }

            OpenCommitDiff(current);
            return true;
        }

        if (PullRequestActions.OpenCommitInBrowser.Is(name))
        {
            if (IsCommitOpen)
            {
                return Started(OpenShownCommitInBrowserAsync());
            }

            return IsCommitsTab && CommitCursor.Current?.Value is CommitRow row && Started(OpenCommitInBrowserAsync(row));
        }

        if (!IsCommitOpen || !HasSelection)
        {
            return null;
        }

        if (PullRequestActions.CloseCommit.Is(name))
        {
            CloseCommit();
            return true;
        }

        if (_commitFiles.StartAction(name) is { } common)
        {
            return common;
        }

        if (PullRequestActions.Open.Is(name))
        {
            // O on the commit's files: the commit (with a file's diff open it is the file).
            return Started(OpenShownCommitInBrowserAsync());
        }

        // Comments, threads and viewed marks belong to the pull request's iterations: off on one commit.
        if (PullRequestActions.NewComment.Is(name) || PullRequestActions.CommentOnLine.Is(name) || PullRequestActions.ExpandThread.Is(name)
            || PullRequestActions.ThreadActions.Any(a => a.Is(name))
            || string.Equals(name, PullRequestActions.NextThread, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, PullRequestActions.PreviousThread, StringComparison.OrdinalIgnoreCase)
            || PullRequestActions.ToggleViewed.Is(name) || PullRequestActions.NextUnviewedFile.Is(name) || PullRequestActions.ShowInDiff.Is(name)
            || PullRequestActions.ToggleResolvedInDiff.Is(name) || PullRequestActions.NextUnresolvedFile.Is(name)
            || name.StartsWith(PullRequestActions.HideViewedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    // The open commit's files and the diff of one of them: the files' sides at the commit and its first parent; no threads,
    // no comments, no viewed marks.
    private sealed class OpenCommitFiles(PullRequestDetailViewModel owner) : DiffFiles(owner, owner._actions, owner._clipboard, owner._settings)
    {
        public override FileTreeViewModel Tree => Pane.CommitDiff.FileTree;

        public override FileDiffViewModel Diff => Pane.CommitDiff.FileDiff;

        protected override bool HasFiles => Pane.HasSelection;

        protected override bool IsRead => Pane.CommitDiff.Loaded is not null;

        protected override bool IsOpen => Pane.IsCommitDiffOpen;

        protected override bool StaysAtEnds => false;

        protected override void ShowList(bool again = false)
        {
            // An open commit always shows its files.
        }

        protected override void Open(FileRow file) => Pane.OpenCommitFile(file);

        protected override bool GoBack()
        {
            if (Pane.IsCommitDiffOpen)
            {
                Pane.CloseCommitFile();
            }
            else
            {
                Pane.CloseCommit();
            }

            return true;
        }

        public override Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken) =>
            Pane.Selected?.Snapshot is { } pr && Pane.CommitDiff.Loaded is { } loaded
                ? LoadFileDiff.LoadAsync(Pane._lists.Connection, pr, file, loaded.Files.Versions, cancellationToken)
                : Task.FromCanceled<LoadedFileDiff>(new CancellationToken(canceled: true));

        public override Task OpenInBrowserAsync(ChangedFile file) => Pane.OpenCommitFileInBrowserAsync(file);

        public override Task OpenInEditorAsync(ChangedFile file) => Pane.OpenInEditorAsync(file, Pane.CommitDiff.FileDiff.EditorLine, ofCommit: true);

        public override void SendSelectionToClaude(ChangedFile file) => Pane.SendSelectionToClaude(file, Pane.CommitDiff.FileDiff, Pane.CommitDiff.ShortId);
    }
}
