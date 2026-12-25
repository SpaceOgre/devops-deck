using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One row of the file tree (<see cref="FileTreeViewModel"/>): a folder or a file, indented by its depth.</summary>
public abstract partial class FileTreeRow : ObservableObject
{
    /// <summary>The row's key (<see cref="FileTreeEntry.Key"/>).</summary>
    public abstract string Key { get; }

    /// <summary>How deep the row is: 0 for what sits in the repository's root.</summary>
    [ObservableProperty]
    public partial int Depth { get; set; }

    /// <summary>Whether the tree's cursor is on the row (j/k while the tree has the keys; Enter opens it).</summary>
    [ObservableProperty]
    public partial bool IsCursor { get; set; }
}

/// <summary>
/// A folder of the file tree: a chevron, its name (a compacted chain: <c>services/orders/src</c>), the files under it
/// (<c>3/12</c> once some are viewed) and the unresolved threads under it, so a collapsed folder still says whether it
/// needs attention. Its check box marks every file it shows viewed, or none.
/// </summary>
public sealed partial class FileFolderRow : FileTreeRow
{
    private readonly Action<FileFolderRow> _toggle;
    private readonly Action<FileFolderRow> _toggleViewed;

    public FileFolderRow(FileTreeFolder folder, Action<FileFolderRow> toggle, Action<FileFolderRow> toggleViewed)
    {
        Folder = folder ?? throw new ArgumentNullException(nameof(folder));
        _toggle = toggle ?? throw new ArgumentNullException(nameof(toggle));
        _toggleViewed = toggleViewed ?? throw new ArgumentNullException(nameof(toggleViewed));
        Depth = folder.Depth;
    }

    /// <summary>The folder (replaced when the tree is built again from the same paths).</summary>
    public FileTreeFolder Folder { get; internal set; }

    public override string Key => FileTree.FolderKey(Folder.Path);

    public string Name => Folder.Name;

    /// <summary>The folder's whole path, for its tooltip.</summary>
    public string ToolTip => Folder.Path;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandToolTip))]
    public partial bool IsExpanded { get; set; }

    public string ExpandToolTip => IsExpanded ? "Collapse the folder (Left)" : "Expand the folder (Right)";

    /// <summary>What is under the folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(CountToolTip), nameof(HasComments), nameof(CommentsText), nameof(CommentsToolTip), nameof(ViewedState), nameof(ViewedToolTip))]
    public partial FileTreeTotals Totals { get; set; }

    /// <summary><c>12</c>, or <c>3/12</c> once some of them are viewed.</summary>
    public string CountText => Totals.Viewed > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Totals.Viewed}/{Totals.Files}")
        : Totals.Files.ToString(CultureInfo.InvariantCulture);

    public string CountToolTip => Totals.Viewed > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Totals.Viewed} of {Totals.Files} files viewed")
        : Totals.Files == 1 ? "1 file" : string.Create(CultureInfo.InvariantCulture, $"{Totals.Files} files");

    public bool HasComments => Totals.Unresolved > 0;

    public string CommentsText => Totals.Unresolved.ToString(CultureInfo.InvariantCulture);

    public string CommentsToolTip => Totals.Unresolved == 1 ? "1 unresolved thread in this folder" : $"{CommentsText} unresolved threads in this folder";

    /// <summary>The check box: every file viewed, some (null), none.</summary>
    public bool? ViewedState => Totals.Viewed == 0 ? false : Totals.Viewed >= Totals.Files ? true : null;

    public string ViewedToolTip => ViewedState == true ? "Mark the files in this folder as not viewed" : "Mark the files in this folder as viewed";

    [RelayCommand]
    private void Toggle() => _toggle(this);

    [RelayCommand]
    private void ToggleViewed() => _toggleViewed(this);
}

/// <summary>
/// One changed file: what happened to it (a letter, as git shows it, A, M, D or R, with the word in its tooltip), its
/// name, where it came from when renamed, and its unresolved comment threads. A click on the name opens its diff in the
/// app (the browser button beside it, in the browser); a click on the comment count shows its threads in the Comments tab.
/// Its check box marks it viewed (muted, kept in place); a file a later push changed says so.
/// </summary>
public sealed partial class FileRow : FileTreeRow
{
    /// <summary>The row's "open in editor"; null: no button.</summary>
    public ICommand? OpenInEditor { get; init; }

    public FileRow(ChangedFile file, ICommand open, ICommand showComments)
    {
        File = file ?? throw new ArgumentNullException(nameof(file));
        Open = open;
        ShowComments = showComments;
    }

    public ChangedFile File { get; }

    public override string Key => FileTree.FileKey(File.Path);

    public string Path => File.Path;

    public string Name => File.Name;

    /// <summary>The file's kind, for its icon (<see cref="FileType"/>).</summary>
    public FileKind TypeKind => FileType.Of(Name).Kind;

    /// <summary>The type in words, the icon's tooltip and accessible name.</summary>
    public string TypeName => FileType.Of(Name).Name;

    /// <summary>A, M, D or R.</summary>
    public string KindLetter => FileKindText.Letter(File.Kind);

    /// <summary>
    /// The letter's colour, from the status tones (so the contrast test covers it): added green, deleted red, edited
    /// blue, renamed amber, the colours a diff view tells them apart by.
    /// </summary>
    public BadgeTone KindTone => FileKindText.Tone(File.Kind);

    /// <summary>What happened, in words: <c>Added</c>, <c>Edited</c>, <c>Deleted</c>, <c>Renamed</c>.</summary>
    public string KindText => FileKindText.Name(File.Kind);

    /// <summary>On a renamed file, where it came from: <c>from src/Old.cs</c>; else null.</summary>
    public string? RenamedFrom => File.OriginalPath is { } original ? $"from {original.TrimStart('/')}" : null;

    /// <summary>The full path and what happened to it.</summary>
    public string ToolTip => FileKindText.ToolTip(File);

    /// <summary>Opens the file's diff in the app.</summary>
    public ICommand Open { get; }

    /// <summary>Opens the file's diff in the browser.</summary>
    public ICommand? OpenInBrowser { get; init; }

    /// <summary>Shows the file's threads in the Comments tab.</summary>
    public ICommand ShowComments { get; }

    /// <summary>Marks the file viewed, or not (its check box).</summary>
    public ICommand? ToggleViewed { get; init; }

    /// <summary>Unresolved threads on the file, from the threads already loaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasComments), nameof(CommentsText), nameof(CommentsToolTip))]
    public partial int UnresolvedThreads { get; set; }

    public bool HasComments => UnresolvedThreads > 0;

    public string CommentsText => UnresolvedThreads.ToString(CultureInfo.InvariantCulture);

    public string CommentsToolTip => UnresolvedThreads == 1
        ? "1 unresolved thread on this file: show it in Comments"
        : $"{CommentsText} unresolved threads on this file: show them in Comments";

    /// <summary>Whether the file is marked viewed (and how it is now).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewed), nameof(IsChangedSinceViewed), nameof(ViewedToolTip))]
    public partial FileViewedState Viewed { get; set; }

    /// <summary>Viewed and unchanged since: the row is muted.</summary>
    public bool IsViewed => Viewed == FileViewedState.Viewed;

    /// <summary>Marked viewed, then changed by a later push: counts as not viewed, and says so.</summary>
    public bool IsChangedSinceViewed => Viewed == FileViewedState.ChangedSinceViewed;

    public string ViewedToolTip => Viewed switch
    {
        FileViewedState.Viewed => "Viewed: mark it as not viewed (Shift+V)",
        FileViewedState.ChangedSinceViewed => "Changed since you marked it viewed: mark it viewed again (Shift+V)",
        FileViewedState.NotViewed => "Mark the file as viewed (Shift+V)",
    };

    /// <summary>Whether this is the file whose diff is open (beside the tree).</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }
}
