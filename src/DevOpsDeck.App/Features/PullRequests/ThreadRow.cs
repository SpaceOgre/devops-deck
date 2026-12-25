using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// One comment thread in the Comments tab: its status, where it is, its comments, and (while it is the selected thread)
/// the thread actions, which act on the selected thread (<see cref="PullRequestComments.SelectedThread"/>).
/// Updated in place on a reload (<see cref="Update"/>): a comment that did not change keeps its row, so its Markdown is
/// not drawn again, and the thread keeps whether it is expanded.
/// </summary>
public sealed partial class ThreadRow : ObservableObject
{
    /// <summary>A thread with more comments than this shows the first one, a line with the rest, and the last two.</summary>
    public const int CollapseAbove = 4;

    /// <summary>How many of the last comments a collapsed thread shows.</summary>
    public const int LastShown = 2;

    private readonly CommentRendering _rendering;
    private readonly EarlierRepliesRow _earlier;
    private readonly Dictionary<int, ThreadCommentRow> _comments = [];
    private DateTimeOffset _now;

    /// <param name="thread">The thread.</param>
    /// <param name="now">The time ages are counted to.</param>
    /// <param name="comments">How its comments render: images and links, as in the description.</param>
    /// <param name="reply">Reply, bound to the selected thread.</param>
    /// <param name="resolve">Resolve, bound to the selected thread.</param>
    /// <param name="reactivate">Reactivate, bound to the selected thread.</param>
    public ThreadRow(PullRequestThread thread, DateTimeOffset now, CommentRendering comments, BoundAction reply, BoundAction resolve, BoundAction reactivate)
    {
        ArgumentNullException.ThrowIfNull(thread);
        _rendering = comments ?? throw new ArgumentNullException(nameof(comments));
        _earlier = new EarlierRepliesRow(ToggleExpandedCommand);
        Reply = reply;
        Resolve = resolve;
        Reactivate = reactivate;
        Thread = thread;
        Update(thread, now);
    }

    [ObservableProperty]
    public partial PullRequestThread Thread { get; private set; }

    public int Id => Thread.Id;

    /// <summary>Its status in words: <c>Active</c>, <c>Resolved</c>, <c>Won't fix</c>.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>The file and line it is on (<c>src/Retry.cs, line 42</c>), or null on the pull request itself.</summary>
    public string? Location => Thread.Location;

    public bool IsUnresolved => Thread.IsUnresolved;

    /// <summary>
    /// What the thread shows, in order: every comment, or on a collapsed long thread the first, an
    /// <see cref="EarlierRepliesRow"/> and the last <see cref="LastShown"/>. Updated in place by key.
    /// </summary>
    public ObservableCollection<ThreadItem> Items { get; } = [];

    /// <summary>My draft replies to it, under its comments; they are no comments of it.</summary>
    public ObservableCollection<DraftRow> Drafts { get; } = [];

    /// <summary>Whether it has more than <see cref="CollapseAbove"/> comments, so it can be collapsed.</summary>
    public bool IsLong => Thread.Comments.Count > CollapseAbove;

    /// <summary>A long thread shows every comment (a click on "N earlier replies", or V); kept across reloads.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>Whether it is the selected thread: it is outlined and shows the thread actions.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Reply (R), on the selected thread.</summary>
    public BoundAction Reply { get; }

    /// <summary>Resolve (E), on the selected thread; shown on an unresolved thread.</summary>
    public BoundAction Resolve { get; }

    /// <summary>Reactivate (Shift+E), on the selected thread; shown on a resolved thread.</summary>
    public BoundAction Reactivate { get; }

    /// <summary>"Show in diff": opens the thread's file at the thread (the Comments tab; null where it is not offered).</summary>
    public ICommand? ShowInDiff { get; init; }

    /// <summary>"Open in editor": the thread's file in the linked folder (null where it is not offered).</summary>
    public ICommand? OpenInEditor { get; init; }

    public bool CanOpenInEditor => IsOnFile && OpenInEditor is not null;

    /// <summary>"Send to Claude...": the thread as a prompt (null where it is not offered).</summary>
    public ICommand? SendToClaude { get; init; }

    /// <summary>Whether the thread is on a file, so "Show in diff" can open it.</summary>
    public bool IsOnFile => Thread.FilePath is not null;

    /// <summary>Takes a reloaded copy of the thread: the rows of unchanged comments stay, changed ones update.</summary>
    public void Update(PullRequestThread thread, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(thread);
        if (thread.Id != Thread.Id)
        {
            throw new ArgumentException("A thread row only takes the same thread again.", nameof(thread));
        }

        _now = now;
        Thread = thread;
        StatusText = PullRequestRules.DescribeStatus(thread.Status);
        Status = PullRequestRules.ThreadStatusKind(thread.Status);
        OnPropertyChanged(nameof(Location));
        OnPropertyChanged(nameof(IsUnresolved));
        OnPropertyChanged(nameof(IsLong));
        ShowItems();
    }

    [RelayCommand]
    public void ToggleExpanded() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => ShowItems();

    private void ShowItems()
    {
        var comments = Thread.Comments;
        foreach (var gone in _comments.Keys.Where(id => !comments.Any(c => c.Id == id)).ToList())
        {
            _comments.Remove(gone);
        }

        var rows = comments.Select((c, i) =>
        {
            if (_comments.TryGetValue(c.Id, out var row))
            {
                row.Update(c, _now);
            }
            else
            {
                row = new ThreadCommentRow(c, _now, _rendering, Thread.Id);
                _comments[c.Id] = row;
            }

            row.IsReply = i > 0;

            return row;
        }).ToList();

        List<ThreadItem> shown;
        if (rows.Count > CollapseAbove && !IsExpanded)
        {
            _earlier.Count = rows.Count - 1 - LastShown;
            shown = [rows[0], _earlier, .. rows.Skip(rows.Count - LastShown)];
        }
        else
        {
            shown = [.. rows];
        }

        KeyedListDiffer.Apply(Items, shown, item => item.Key, item => item.Key, item => item, (_, _) => { });
    }
}

/// <summary>An item of a thread's list: a comment, or the line that stands for a collapsed thread's earlier replies.</summary>
public abstract class ThreadItem : ObservableObject
{
    /// <summary>Its key in the thread: the comment id (1 and up), or 0 for the earlier-replies line.</summary>
    public abstract int Key { get; }
}

/// <summary>The line in a collapsed thread: <c>3 earlier replies</c>; a click shows them.</summary>
public sealed partial class EarlierRepliesRow(ICommand expand) : ThreadItem
{
    public override int Key => 0;

    /// <summary>Shows every comment of the thread.</summary>
    public ICommand Expand { get; } = expand;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    public partial int Count { get; set; }

    public string Text => Count == 1 ? "1 earlier reply" : $"{Count.ToString(CultureInfo.InvariantCulture)} earlier replies";
}

/// <summary>How comments render: the description's image loader and link command, so the same rules hold.</summary>
/// <param name="Images">Loads images (token only to the organisation's host); null: placeholders.</param>
/// <param name="OpenLink">Opens a clicked http(s) link.</param>
/// <param name="Mentions">What the mentions name.</param>
/// <param name="OpenMention">Opens a clicked mention (beside).</param>
/// <param name="OpenMentionInBrowser">Opens a Ctrl+clicked mention in the browser.</param>
/// <param name="ToggleLike">Likes a comment, or removes the like.</param>
/// <param name="Me">Who is signed in.</param>
/// <param name="Edit">Edits a comment (its row).</param>
/// <param name="CanEdit">Whether a comment can be edited.</param>
public sealed record CommentRendering(
    IMarkdownImages? Images,
    ICommand OpenLink,
    IMarkdownMentions? Mentions = null,
    ICommand? OpenMention = null,
    ICommand? OpenMentionInBrowser = null,
    ICommand? ToggleLike = null,
    Func<Guid?>? Me = null,
    ICommand? Edit = null,
    Func<ThreadComment, bool>? CanEdit = null);

/// <summary>One comment as the thread shows it: author, age and the text (Markdown). Updated in place.</summary>
public sealed partial class ThreadCommentRow : ThreadItem
{
    public ThreadCommentRow(ThreadComment comment, DateTimeOffset now, CommentRendering rendering, int threadId = 0)
    {
        ThreadId = threadId;
        ToggleLike = rendering?.ToggleLike;
        _me = rendering?.Me;
        (_edit, _canEdit) = (rendering?.Edit, rendering?.CanEdit);
        ArgumentNullException.ThrowIfNull(comment);
        Images = rendering?.Images;
        OpenLink = rendering?.OpenLink;
        Mentions = rendering?.Mentions;
        OpenMention = rendering?.OpenMention;
        OpenMentionInBrowser = rendering?.OpenMentionInBrowser;
        Id = comment.Id;
        Update(comment, now);
    }

    public int Id { get; }

    /// <summary>The thread it is in (what a like is sent to, with <see cref="Id"/>).</summary>
    public int ThreadId { get; }

    public override int Key => Id;

    private readonly Func<Guid?>? _me;
    private readonly ICommand? _edit;
    private readonly Func<ThreadComment, bool>? _canEdit;

    /// <summary>The comment as last shown: what Like and Remove like act on.</summary>
    public ThreadComment? Comment { get; private set; }

    /// <summary>
    /// Likes it, or removes the signed-in user's like (the parameter is this row); sent at once, Undo in the notice. Null
    /// where comments cannot be liked.
    /// </summary>
    public ICommand? ToggleLike { get; }

    /// <summary>Edits it (the parameter is this row); null when it is not the signed-in person's, or nothing can be sent.</summary>
    [ObservableProperty]
    public partial ICommand? Edit { get; private set; }

    /// <summary>How many people liked it; 0 shows no thumb (until the comment is hovered or focused).</summary>
    [ObservableProperty]
    public partial int LikeCount { get; private set; }

    /// <summary>The signed-in user is among those who liked it: the thumb is marked.</summary>
    [ObservableProperty]
    public partial bool IsLikedByMe { get; private set; }

    /// <summary>The thumb's tooltip: who liked it, by name, and what a click does.</summary>
    [ObservableProperty]
    public partial string LikesToolTip { get; private set; } = string.Empty;

    /// <summary>Loads the comment's images, as the description's.</summary>
    public IMarkdownImages? Images { get; }

    /// <summary>A clicked link, as in the description.</summary>
    public ICommand? OpenLink { get; }

    /// <summary>What the comment's mentions name, as in the description.</summary>
    public IMarkdownMentions? Mentions { get; }

    /// <summary>A clicked mention, as in the description.</summary>
    public ICommand? OpenMention { get; }

    /// <summary>A Ctrl+clicked mention, as in the description.</summary>
    public ICommand? OpenMentionInBrowser { get; }

    [ObservableProperty]
    public partial string Author { get; private set; } = string.Empty;

    /// <summary>Who wrote it, for their avatar.</summary>
    [ObservableProperty]
    public partial PersonKey? AuthorPerson { get; private set; }

    /// <summary>How long ago it was written: <c>2h</c>.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    /// <summary>When, for the age's tooltip.</summary>
    [ObservableProperty]
    public partial string? PublishedAt { get; private set; }

    /// <summary>A reply: any comment after the thread's first (drawn indented on a rule).</summary>
    [ObservableProperty]
    public partial bool IsReply { get; set; }

    /// <summary>The text (Markdown); set again only when it changed, so its view is not rebuilt.</summary>
    [ObservableProperty]
    public partial string Content { get; private set; } = string.Empty;

    public void Update(ThreadComment comment, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(comment);
        Author = comment.Author;
        AuthorPerson = new PersonKey(comment.AuthorId, comment.Author, Descriptor: comment.AuthorDescriptor);
        Age = TimeText.Age(comment.PublishedAt, now);
        PublishedAt = comment.PublishedAt?.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        Content = comment.Content;
        Comment = comment;
        Edit = _canEdit?.Invoke(comment) == true ? _edit : null;
        var me = _me?.Invoke();
        LikeCount = comment.Likes.Count;
        IsLikedByMe = PullRequestRules.IsLikedBy(comment.Likes, me);
        var who = PullRequestRules.LikesText(comment.Likes, me);
        var click = IsLikedByMe ? "Click to remove your like." : "Click to like it.";
        LikesToolTip = who is null ? $"No likes yet. {click}" : $"{who}. {click}";
    }
}

/// <summary>One commit row: short id, first line of the message, author and age.</summary>
public sealed partial class CommitRow(PullRequestCommit commit, DateTimeOffset now) : ObservableObject
{
    /// <summary>The full id (40 hex digits), what Copy commit id copies.</summary>
    public string Id { get; } = commit?.Id ?? throw new ArgumentNullException(nameof(commit));

    public string ShortId { get; } = commit.ShortId;

    /// <summary>The commit (what opening its diff reads).</summary>
    public PullRequestCommit Commit { get; } = commit;

    /// <summary>Opens the commit's changes in the pane (a click on the row; the parameter is the row).</summary>
    public ICommand? Open { get; init; }

    /// <summary>Opens the commit's page in the browser (the row's button and menu; the parameter is the row).</summary>
    public ICommand? OpenInBrowser { get; init; }

    /// <summary>Copies the full id (the row's menu).</summary>
    public ICommand? CopyId { get; init; }

    /// <summary>The pane's link cursor is on it (j/k on the Commits tab).</summary>
    [ObservableProperty]
    public partial bool IsCursor { get; set; }

    public string Message { get; } = commit.Message;

    public string Author { get; } = commit.Author;

    public string Age { get; } = TimeText.Age(commit.Date, now);

    /// <summary>The full id and the message's first line.</summary>
    public string ToolTip { get; } = $"{commit.Id}: {commit.Message}";
}
