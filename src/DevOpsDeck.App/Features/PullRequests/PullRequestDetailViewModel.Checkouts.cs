using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Opening the pull request's files in the editor, from the local folder linked to its repository (see
/// docs/agents/local-checkouts.md): the line under a diff's header, Shift+O, the Files tab's rows, a thread on a file.
/// Nothing is sent to Azure DevOps and no branch is changed.
/// </summary>
public sealed partial class PullRequestDetailViewModel
{
    // Until the folder of an "open in editor" is resolved (and a link asked for, when there is none): AllLoaded waits.
    private Task _editorResolving = Task.CompletedTask;
    private readonly SelectionLoad _fileCheckout = new();
    private readonly SelectionLoad _commitCheckout = new();
    private (Checkout Checkout, LocalFile? File)? _fileLocal;
    private (Checkout Checkout, LocalFile? File)? _commitLocal;
    private readonly HashSet<string> _opening = new(StringComparer.Ordinal);
    private string? _readBranch;

    /// <summary>What <c>open-in-editor</c> or <c>open-folder-in-editor</c> last started; ends with its dialog (tests).</summary>
    internal Task EditorStarted { get; private set; } = Task.CompletedTask;

    /// <summary>The local folders and the editor; null: the pane offers none of it.</summary>
    public LocalCheckouts? Local
    {
        get;
        init
        {
            field = value;
            if (value is null)
            {
                return;
            }

            value.Service.LinksChanged += OnLinksChanged;
            value.Refocused += OnRefocused;
            FileDiff.HasEditor = true;
            CommitDiff.FileDiff.HasEditor = true;
            FileDiff.PropertyChanged += OnDiffForCheckout;
            CommitDiff.FileDiff.PropertyChanged += OnDiffForCheckout;
        }
    }

    public bool HasEditor => Local is not null;

    /// <summary>Whether the footer names Shift+O: while a file's diff is open.</summary>
    public bool ShowsEditorKey => HasEditor && IsAnyDiffShown;

    /// <summary>Whether <c>open-in-editor</c> has a file to open: a diff's, the Files tab's cursor's, the selected thread's.</summary>
    public bool HasEditorFile => HasEditor && (IsDiffOpen
        || (IsCommitsTab && CommitDiff.FileDiff.File is not null)
        || (IsFilesTab && FileTree.Current is FileRow)
        || (IsCommentsTab && Comments.SelectedThread is { IsOnFile: true }));

    /// <summary>A file row's editor button: the file, without a line.</summary>
    [RelayCommand]
    public Task OpenFileInEditorAsync(FileRow? file) => file is null ? Task.CompletedTask : OpenInEditorAsync(file.File, null);

    /// <summary>The editor button of a file row in a commit's tree.</summary>
    [RelayCommand]
    public Task OpenCommitFileInEditorAsync(FileRow? file) =>
        file is null ? Task.CompletedTask : OpenInEditorAsync(file.File, null, ofCommit: true);

    /// <summary>A thread's "Open in editor": its file, at its last line when it is on the pull request's side.</summary>
    [RelayCommand]
    public Task OpenThreadInEditorAsync(ThreadRow? thread)
    {
        if (thread?.Thread.FilePath is not { } path)
        {
            return Task.CompletedTask;
        }

        var file = ShownFiles().FirstOrDefault(f => DiffThreads.IsOn(thread.Thread, f.File))?.File
            ?? new ChangedFile(path, FileChangeKind.Edited, null);
        // The anchor is the tracked place when Azure DevOps tracked it; else it may be another iteration's line.
        var note = DiffThreads.OtherIteration(thread.Thread, LatestIteration) != 0 ? " The line may have moved." : string.Empty;
        return OpenInEditorAsync(file, thread.Thread.Anchor is { Side: DiffSide.Right } anchor ? anchor.EndLine : null, note: note);
    }

    // open-in-editor, open-folder-in-editor and link-folder; null for another name.
    private bool? StartEditorAction(string name)
    {
        if (name.Equals(PullRequestActions.OpenInEditor.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (!HasEditor || !HasSelection)
            {
                return false;
            }

            if (IsDiffOpen && FileDiff.File is { } shown)
            {
                EditorStarted = OpenInEditorAsync(shown, FileDiff.EditorLine);
            }
            else if (IsCommitsTab && CommitDiff.FileDiff.File is { } committed)
            {
                EditorStarted = OpenInEditorAsync(committed, CommitDiff.FileDiff.EditorLine, ofCommit: true);
            }
            else if (IsFilesTab && FileTree.Current is FileRow row)
            {
                EditorStarted = OpenFileInEditorAsync(row);
            }
            else if (IsCommentsTab && Comments.SelectedThread is { IsOnFile: true } thread)
            {
                EditorStarted = OpenThreadInEditorAsync(thread);
            }
            else
            {
                return false;
            }

            return true;
        }

        if (name.Equals(PullRequestActions.OpenFolderInEditor.Name, StringComparison.OrdinalIgnoreCase))
        {
            return HasEditor && HasSelection && Started(EditorStarted = OpenFolderInEditorAsync());
        }

        if (name.Equals(PullRequestActions.LinkFolder.Name, StringComparison.OrdinalIgnoreCase))
        {
            return Local is { Prompt.IsOpen: false } local && Repository() is { } repository && Started(local.AskForFolderAsync(repository, thenOpens: false, LinkFolderMode.Add));
        }

        return null;
    }

    private RepositoryRef? Repository() => Selected?.Snapshot is { } pr
        ? RepositoryRef.Of(_lists.Connection, pr.RepositoryId, pr.Repository, pr.RepositoryWebUrl)
        : null;

    // The folder for the selected pull request, asking for a link when there is none that can be used; null: none.
    private async Task<Checkout?> FolderAsync()
    {
        if (Local is not { } local || Selected?.Snapshot is not { } pr || Repository() is not { } repository)
        {
            return null;
        }

        // A fork's branch is not in this repository's clone: a local branch of the same name is another one.
        var branch = pr.IsFromFork ? null : pr.SourceBranch;
        var resolving = local.Service.ResolveAsync(repository, branch, fresh: true);
        _editorResolving = resolving;
        var checkout = await resolving;
        if (checkout.State != CheckoutState.Found)
        {
            if (!await local.AskForFolderAsync(repository, thenOpens: true))
            {
                return null;
            }

            checkout = await local.Service.ResolveAsync(repository, branch, fresh: true);
        }

        if (checkout.State == CheckoutState.Found)
        {
            return checkout;
        }

        _actions.ReportFailure(checkout.Folder is { } folder
            ? CheckoutText.Problem(folder, checkout.Problem)
            : $"No folder is linked to {repository.Name}.");
        return null;
    }

    // A second open of a file while one is starting is ignored; a failure is said, never left on the task.
    private async Task OpenOnceAsync(string key, string what, Func<Task> open)
    {
        if (!_opening.Add(key))
        {
            return;
        }

        try
        {
            await open();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _actions.ReportFailure($"{what} could not be opened.");
        }
        finally
        {
            _opening.Remove(key);
        }
    }

    private Task OpenInEditorAsync(ChangedFile file, int? line, bool ofCommit = false, string note = "") =>
        OpenOnceAsync(file.Path, file.Name, () => OpenFileAsync(file, line, ofCommit, note));

    private async Task OpenFileAsync(ChangedFile file, int? line, bool ofCommit, string note)
    {
        if (Local is not { } local || Selected?.Snapshot is not { } pr || await FolderAsync() is not { Folder: { } folder } checkout)
        {
            return;
        }

        var (found, renamedTo) = await LocateAsync(folder, file, ofCommit);
        ShowRead(file, ofCommit, checkout, found);
        var name = file.Name;
        var elsewhere = checkout.OnBranch ? string.Empty
            : pr.IsFromFork ? " This pull request's branch is in a fork."
            : checkout.Branch is { } branch ? $" {folder} is on {branch}, not {pr.SourceBranch}."
            : $" {folder} is not on {pr.SourceBranch}.";
        switch (found.State)
        {
            case LocalFileState.Refused:
                _actions.ReportFailure($"{name} was not opened: its path cannot be used in a local folder.");
                return;
            case LocalFileState.Folder:
                _actions.ReportFailure($"{name} is a folder in {folder}, not a file.");
                return;
            case LocalFileState.Missing when file.Kind == FileChangeKind.Deleted:
                _actions.ReportFailure($"{name} is deleted in this pull request and is not in {folder}.");
                return;
            case LocalFileState.Missing:
                _actions.ReportFailure($"{name} is not in {folder}.{elsewhere}");
                return;
            case LocalFileState.Unknown when found.FullPath is null:
                _actions.ReportFailure($"Could not read {name} in {folder}.");
                return;
        }

        var renamed = renamedTo is null ? string.Empty : $" {name} is {renamedTo} now.";
        var differs = found.State != LocalFileState.Differs ? string.Empty
            : ofCommit ? " It differs from this commit's version."
            : " It differs from the pull request's version.";
        await LaunchAsync(new EditorTarget(found.FullPath!, folder, line), renamedTo ?? name, renamed + elsewhere + differs + note);
    }

    // The file in the folder. A commit's file that the pull request renamed later is looked for under its new name.
    private async Task<(LocalFile File, string? RenamedTo)> LocateAsync(string folder, ChangedFile file, bool ofCommit)
    {
        var now = ofCommit
            ? Selected?.Files?.Shown.FirstOrDefault(f => f.OriginalPath == file.Path && f.Kind != FileChangeKind.Deleted)
            : null;
        var (found, renamed) = await Local!.Service.FileOrRenamedAsync(folder, file.Path, now?.Path, file.ObjectId);
        return (found, renamed ? now!.Name : null);
    }

    // What the open just read is what the line under that diff says too.
    private void ShowRead(ChangedFile file, bool ofCommit, Checkout checkout, LocalFile found)
    {
        var diff = ofCommit ? CommitDiff.FileDiff : FileDiff;
        if (diff.File?.Path == file.Path)
        {
            (ofCommit ? _commitCheckout : _fileCheckout).Stop();
            SetLocal(ofCommit, (checkout, found));
        }
    }

    private Task OpenFolderInEditorAsync() => OpenOnceAsync(string.Empty, "The folder", async () =>
    {
        if (await FolderAsync() is { Folder: { } folder })
        {
            await LaunchAsync(new EditorTarget(folder, folder), folder, string.Empty);
        }
    });

    private async Task LaunchAsync(EditorTarget target, string what, string warning)
    {
        var choice = Local!.Service.Settings.Editor ?? EditorChoice.Default;
        var result = await Local.Editor.OpenAsync(choice, target);
        if (!result.Started)
        {
            _actions.ReportFailure(result.Problem ?? $"{what} could not be opened.");
            return;
        }

        var where = choice.Kind == EditorKind.VsCode ? "VS Code" : "your editor";
        _actions.ReportSuccess($"Opening {what} in {where}.{warning}");
    }

    // The line under the diff's header: read when a file is shown, composed again when the cursor moves.
    private void ReadCheckout(FileDiffViewModel diff, bool again = false)
    {
        var commit = ReferenceEquals(diff, CommitDiff.FileDiff);
        var load = commit ? _commitCheckout : _fileCheckout;
        // Read again, what it says stays until the new answer.
        if (!again)
        {
            SetLocal(commit, null);
        }

        if (Local is not { } local || diff.File is not { } file || Selected?.Snapshot is not { } pr || Repository() is not { } repository)
        {
            load.Stop();
            SetLocal(commit, null);
            return;
        }

        _readBranch = pr.SourceBranch;
        load.Start(
            async _ =>
            {
                var checkout = await local.Service.ResolveAsync(repository, pr.IsFromFork ? null : pr.SourceBranch, fresh: again);
                var found = checkout is { State: CheckoutState.Found, Folder: { } folder }
                    ? (await LocateAsync(folder, file, commit)).File
                    : null;
                return (checkout, found);
            },
            read => SetLocal(commit, read),
            "Could not read the local folder");
    }

    private void SetLocal(bool commit, (Checkout, LocalFile?)? read)
    {
        if (commit)
        {
            _commitLocal = read;
        }
        else
        {
            _fileLocal = read;
        }

        ComposeLocalLine(commit);
    }

    private void ComposeLocalLine(bool commit)
    {
        var diff = commit ? CommitDiff.FileDiff : FileDiff;
        var read = commit ? _commitLocal : _fileLocal;
        diff.LocalLine = read is { } local
            ? CheckoutText.Line(
                local.Checkout, local.File, Selected?.Snapshot?.SourceBranch, diff.EditorLine, commit, Selected?.Snapshot?.IsFromFork == true)
            : null;
    }

    private void OnDiffForCheckout(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not FileDiffViewModel diff)
        {
            return;
        }

        if (e.PropertyName == nameof(FileDiffViewModel.File))
        {
            ReadCheckout(diff);
        }
        else if (e.PropertyName is nameof(FileDiffViewModel.CursorRow) or nameof(FileDiffViewModel.Layout))
        {
            ComposeLocalLine(ReferenceEquals(diff, CommitDiff.FileDiff));
        }
    }

    private void OnLinksChanged(object? sender, EventArgs e)
    {
        ReadCheckout(FileDiff);
        ReadCheckout(CommitDiff.FileDiff);
    }

    // F5, the window back in front (a branch is usually switched in another program), a moved source branch.
    private void RereadCheckouts()
    {
        if (IsDiffOpen)
        {
            ReadCheckout(FileDiff, again: true);
        }

        if (IsCommitDiffOpen)
        {
            ReadCheckout(CommitDiff.FileDiff, again: true);
        }
    }

    private void OnRefocused(object? sender, EventArgs e) => RereadCheckouts();

    private void RereadCheckoutsIfBranchMoved()
    {
        if (Selected?.Snapshot is { } pr && _readBranch is not null && pr.SourceBranch != _readBranch)
        {
            RereadCheckouts();
        }
    }

    private void DisposeCheckouts()
    {
        if (Local is { } local)
        {
            local.Service.LinksChanged -= OnLinksChanged;
            local.Refocused -= OnRefocused;
        }

        _fileCheckout.Dispose();
        _commitCheckout.Dispose();
    }
}
