using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Changed files as a tree with one file's diff, and the actions that work on them (keys, palette, <c>--action</c>). The
/// pull request pane has two: the Files tab's and the open commit's. What differs between them is the abstract members; an
/// action that both have is here once.
/// </summary>
internal abstract class DiffFiles(PullRequestDetailViewModel pane, ActionPipeline actions, ITextClipboard clipboard, SettingsStore settings) : IFileDiffHost
{
    protected PullRequestDetailViewModel Pane { get; } = pane;

    public abstract FileTreeViewModel Tree { get; }

    public abstract FileDiffViewModel Diff { get; }

    /// <summary>The file to open once the files are read (<c>--action open-file:…</c> before that), or null.</summary>
    public string? Pending { get; set; }

    /// <summary>Whether there is something to list files of (a pull request is selected).</summary>
    protected abstract bool HasFiles { get; }

    /// <summary>Whether the files are read.</summary>
    protected abstract bool IsRead { get; }

    /// <summary>Whether a file's diff shows.</summary>
    protected abstract bool IsOpen { get; }

    /// <summary>
    /// How F8 ends. On the Files tab the last file again when only the list shows, and nothing with a diff of a file the
    /// list does not show (filtered out). In a commit nothing past the last file, and the first file from a filtered one.
    /// </summary>
    protected abstract bool StaysAtEnds { get; }

    /// <summary>
    /// Makes the list visible, before something in it changes or opens; <paramref name="again"/> also when it is already
    /// (an open diff closes and the files are read).
    /// </summary>
    protected abstract void ShowList(bool again = false);

    protected abstract void Open(FileRow file);

    /// <summary>Esc's step back; false when there is none.</summary>
    protected abstract bool GoBack();

    /// <summary>The action <paramref name="name"/>, when it is one that every place with files and a diff has; else null.</summary>
    public bool? StartAction(string name)
    {
        if (After(name, PullRequestActions.OpenFilePrefix) is { } which)
        {
            return OpenNamed(which);
        }

        if (DiffFindActions.Handles(name))
        {
            return IsOpen && DiffFindActions.Start(Diff, name);
        }

        if (After(name, PullRequestActions.DiffModePrefix) is { } mode)
        {
            DiffMode? wanted = mode.ToLowerInvariant() switch
            {
                "unified" => DiffMode.Unified,
                "side-by-side" => DiffMode.SideBySide,
                _ => null,
            };
            if (wanted is not { } chosen)
            {
                return false;
            }

            Diff.SetMode(chosen);
            return true;
        }

        if (After(name, PullRequestActions.LinePrefix) is { } line)
        {
            return GoToLine(line);
        }

        if (After(name, PullRequestActions.FilesFilterPrefix) is { } filter)
        {
            return HasFiles && OnList(() => Tree.FilterText = filter.Length == 0 ? null : filter);
        }

        if (PullRequestActions.NextFile.Is(name) || PullRequestActions.PreviousFile.Is(name))
        {
            return OpenNext(PullRequestActions.NextFile.Is(name) ? 1 : -1);
        }

        if (PullRequestActions.CloseDiff.Is(name))
        {
            return GoBack();
        }

        if (PullRequestActions.Open.Is(name))
        {
            return IsOpen ? Do(() => _ = Diff.OpenInBrowserAsync()) : null;
        }

        return StartTreeAction(name) ?? StartOpenDiffAction(name);
    }

    private bool? StartTreeAction(string name)
    {
        if (!HasFiles)
        {
            return null;
        }

        return PullRequestActions.ExpandAllFiles.Is(name) ? OnList(Tree.ExpandAll)
            : PullRequestActions.CollapseAllFiles.Is(name) ? OnList(Tree.CollapseAll)
            : PullRequestActions.ToggleFileTree.Is(name) ? IsOpen && Pane.ToggleFileTree()
            : PullRequestActions.FocusFileTree.Is(name) ? Pane.SwitchFileTreeFocus()
            : null;
    }

    // Only with a diff shown: on the list they would switch (and save) what nobody can see.
    private bool? StartOpenDiffAction(string name)
    {
        Func<bool>? action =
            PullRequestActions.NextChange.Is(name) ? () => Diff.GoToChange(1)
            : PullRequestActions.PreviousChange.Is(name) ? () => Diff.GoToChange(-1)
            : PullRequestActions.ToggleDiffMode.Is(name) ? () => Do(Diff.ToggleMode)
            : PullRequestActions.ToggleWholeFile.Is(name) ? () => Do(Diff.ToggleWholeFile)
            : PullRequestActions.ExpandAll.Is(name) ? () => Do(Diff.ExpandAll)
            : PullRequestActions.CopyPath.Is(name) ? () => Do(() => _ = Diff.CopyPathAsync())
            : PullRequestActions.OpenFileInBrowser.Is(name) ? () => Do(() => _ = Diff.OpenInBrowserAsync())
            : null;
        return action is null ? null : IsOpen && action();
    }

    /// <summary>The files were read: opens the one asked for before that.</summary>
    public void OpenPending()
    {
        if (Pending is { } pending)
        {
            Pending = null;
            OpenNamed(pending);
        }
    }

    /// <summary>Opens a file by its number from 1 or its path; false when there is none. Not read yet: once it is.</summary>
    public bool OpenNamed(string which)
    {
        if (!HasFiles || which.Length == 0)
        {
            return false;
        }

        if (!IsRead)
        {
            Pending = which;
            ShowList(again: true);
            return true;
        }

        var files = Tree.FileRows;
        var file = int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= files.Count
            ? files[number - 1]
            : files.FirstOrDefault(f => string.Equals(f.Path.TrimStart('/'), which.TrimStart('/'), StringComparison.OrdinalIgnoreCase));
        return file is not null && ShowAndOpen(file);
    }

    /// <summary>The file <paramref name="delta"/> places on from the open one; false at either end, or when it is not listed.</summary>
    public bool MoveFile(int delta)
    {
        var files = Tree.FileRows;
        var at = PlaceOfOpen(files);
        var next = at + delta;
        if (at < 0 || next < 0 || next >= files.Count)
        {
            return false;
        }

        Open(files[next]);
        return true;
    }

    /// <summary>The place of <paramref name="file"/> in the list, or -1.</summary>
    public int PlaceOf(FileRow? file) => Place(Tree.FileRows, row => ReferenceEquals(row, file));

    // F8 and Shift+F8: from the open file, else from the cursor (none: the first, or the last).
    private bool OpenNext(int delta)
    {
        if (IsOpen && StaysAtEnds)
        {
            return MoveFile(delta);
        }

        var files = Tree.FileRows;
        if (!HasFiles || files.Count == 0)
        {
            return false;
        }

        var at = IsOpen && Diff.File is not null ? PlaceOfOpen(files) : PlaceOf(Tree.Current as FileRow);
        var next = at < 0 ? (delta > 0 ? 0 : files.Count - 1) : at + delta;
        if (StaysAtEnds)
        {
            next = Math.Clamp(next, 0, files.Count - 1);
        }

        return next >= 0 && next < files.Count && ShowAndOpen(files[next]);
    }

    private bool ShowAndOpen(FileRow file)
    {
        ShowList();
        Open(file);
        return true;
    }

    // line:12, line:left:12: the cursor in the open diff.
    private bool GoToLine(string which)
    {
        const string left = "left:";
        var isLeft = which.StartsWith(left, StringComparison.OrdinalIgnoreCase);
        return IsOpen
            && int.TryParse(isLeft ? which[left.Length..] : which, NumberStyles.None, CultureInfo.InvariantCulture, out var line)
            && Diff.GoToLine(isLeft ? DiffSide.Left : DiffSide.Right, line);
    }

    private bool OnList(Action change)
    {
        if (!IsOpen)
        {
            ShowList();
        }

        return Do(change);
    }

    private static bool Do(Action action)
    {
        action();
        return true;
    }

    private int PlaceOfOpen(IReadOnlyList<FileRow> files) => Diff.File is { } open ? Place(files, row => row.File == open) : -1;

    private static int Place(IReadOnlyList<FileRow> files, Predicate<FileRow> isIt)
    {
        for (var i = 0; i < files.Count; i++)
        {
            if (isIt(files[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static string? After(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : null;

    // What a diff asks of the pane that is the same in both places. IFileDiffHost.Fetched stays empty: a diff or commit
    // read says nothing about the state of the pull request, so its time stays.
    public Task CopyPathAsync(ChangedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var path = file.Path.TrimStart('/');
        return actions.RunAsync(ActionRequest.Copy($"the path {path}", path, $"Copied {path}", clipboard.SetTextAsync));
    }

    public void SaveMode(DiffMode mode)
    {
        settings.Update(s => s with { Diff = s.DiffOptions with { Mode = mode } });
        Pane.UpdateTreeColumn();
    }

    public void SaveWholeFile(bool wholeFile) => settings.Update(s => s with { Diff = s.DiffOptions with { WholeFile = wholeFile } });

    public void ToggleFileTree() => Pane.ToggleFileTree();

    public void CloseDiff()
    {
        if (IsOpen)
        {
            GoBack();
        }
    }

    public abstract Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken);

    public abstract Task OpenInBrowserAsync(ChangedFile file);

    public abstract Task OpenInEditorAsync(ChangedFile file);

    public abstract void SendSelectionToClaude(ChangedFile file);

    public virtual void ToggleViewed(ChangedFile file)
    {
    }

    public virtual void SelectThread(ThreadRow thread)
    {
    }

    public virtual void CommentOnLine()
    {
    }

    public virtual void Shown()
    {
    }
}
