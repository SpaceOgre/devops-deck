using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The reactions of the comments a work item's pane shows: what each row offers, and giving or taking back one through the
/// pipeline, one after the other when several are pressed quickly. Nothing is pressable on another project's item, or once
/// Azure DevOps refused a change to a work item with this token; F5 gives one more try.
/// </summary>
public sealed class WorkItemReactions(WorkItemDetailViewModel pane, IWorkItemDetailHost lists, ActionPipeline actions) : IDisposable
{
    /// <summary><c>--action add-reaction:&lt;comment&gt;:&lt;kind&gt;</c>.</summary>
    public const string AddPrefix = "add-reaction:";

    /// <summary><c>--action remove-reaction:&lt;comment&gt;:&lt;kind&gt;</c>.</summary>
    public const string RemovePrefix = "remove-reaction:";

    /// <summary><c>--action reactions:&lt;comment&gt;</c> opens the face's box; nothing is sent.</summary>
    public const string OpenPrefix = "reactions:";

    private readonly HashSet<(int Item, int Comment, ReactionKind Kind)> _pending = [];
    private TokenAccess? _access;
    private ActiveConnection? _readFor;
    private bool _isRefused;
    private DateTimeOffset _since = DateTimeOffset.MinValue;

    // The items whose comments this pane has shown, and where it hears what another pane had accepted.
    private readonly Dictionary<int, WorkItemRowViewModel> _shown = [];
    private AcceptedReactions? _accepted;

    // What the reaction sent last was called, for the label of its Undo once a later one keeps it.
    private string _sentLast = string.Empty;

    /// <summary>Completes once every reaction pressed has been sent, or was not.</summary>
    public Task Sending { get; private set; } = Task.CompletedTask;

    /// <summary>Completes once what the app saw the token refused is read.</summary>
    public Task AccessRead { get; private set; } = Task.CompletedTask;

    // A deleted comment is not listed here, so only the item's and the token's side are asked.
    private bool CanReact => pane.HasSelection && !_isRefused && CommentReactions.Check(isDeleted: false, pane.OtherProjectNote).CanRun;

    /// <summary>Shows <paramref name="comment"/>'s reactions on its row.</summary>
    internal void Show(WorkItemCommentRow row, WorkItemCommentSnapshot comment)
    {
        Watch();
        if (pane.Selected is { } item)
        {
            _shown[item.Id] = item;
            Listen();
        }

        var id = row.Id;
        row.ShowReactions(
            comment.Reactions,
            CanReact,
            kind => new RelayCommand(() => Toggle(id, kind)),
            kind => new RelayCommand(() =>
            {
                row.IsPickerOpen = false;
                Toggle(id, kind);
            }));
    }

    /// <summary>Gives the signed-in user's <paramref name="kind"/> on a shown comment, or takes it back when they have it.</summary>
    public bool Toggle(int comment, ReactionKind kind) => Start(comment, kind, give: null);

    private bool Start(int comment, ReactionKind kind, bool? give)
    {
        if (pane.Selected is not { Snapshot: { } item } row
            || pane.Comments.FirstOrDefault(c => c.Id == comment) is not { Snapshot: { } shown }
            || !CanReact)
        {
            return false;
        }

        var mine = CommentReactions.IsMine(shown.Reactions, kind);
        var wanted = give ?? !mine;
        var key = (item.Id, comment, kind);
        if (wanted == mine || _pending.Contains(key))
        {
            return false;
        }

        // Another action is open or being sent: not sent, and said. Behind reactions of this pane it waits its turn.
        if (actions.IsBusy && _pending.Count == 0)
        {
            actions.ReportBusy();
            return false;
        }

        pane.Selection.Claim();
        var connection = lists.Connection;
        var subject = new ReactionSubject(item, comment, shown.Author.Name, kind);
        var accepted = AcceptedReactions.For(connection.Http);
        Action<bool> applied = on =>
        {
            Apply(row, comment, kind, on);
            accepted.Publish(this, item.Id, comment, kind, on);
        };
        var refresh = () => pane.ReadDiscussionAgain(row);
        var request = (wanted
            ? AddCommentReaction.Create(connection, subject, applied, refresh)
            : RemoveCommentReaction.Create(connection, subject, applied, refresh)) with
        {
            Connection = connection,
        };
        _pending.Add(key);
        Sending = SendAsync(Sending, request, connection, key, CommentReactions.Name(kind), actions.Era);
        return true;
    }

    private async Task SendAsync(Task before, ActionRequest request, ActiveConnection connection, (int, int, ReactionKind) key, string name, int era)
    {
        try
        {
            var queued = !before.IsCompleted;
            if (queued)
            {
                await before;
            }

            if (actions.Era != era)
            {
                actions.ReportFailure("The connection or profile changed, so a reaction was not sent.");
                return;
            }

            // Pressed while another was on its way: what that one said, a failure and its Undo, stays in the notice.
            var earlier = queued ? actions.LastResult : null;
            var undos = queued ? actions.PendingUndos : [];
            var previous = _sentLast;
            _sentLast = name;
            await actions.RunAsync(request.On(connection));
            actions.KeepFailure(earlier);
            if (undos.Count > 0)
            {
                actions.KeepUndos([.. undos.Select(u => u.Label == "Undo" ? u with { Label = $"Undo {previous}" } : u)], $"Undo {name}");
            }
        }
        finally
        {
            _pending.Remove(key);
        }
    }

    // After Azure DevOps accepted: the comment shows it at once, and a read started before cannot land after it.
    private void Apply(WorkItemRowViewModel row, int comment, ReactionKind kind, bool mine)
    {
        if (row.PaneData is not { Discussion: { } discussion } data)
        {
            return;
        }

        if (ReferenceEquals(row, pane.Selected))
        {
            pane.Discussion.Stop();
        }

        data.Discussion = discussion with
        {
            Comments = [.. discussion.Comments.Select(c => c.Id != comment ? c : c with { Reactions = CommentReactions.With(c.Reactions, kind, mine) })],
        };
        pane.ShowPaneData(row, keepCursor: true);
    }

    private void Listen()
    {
        var accepted = AcceptedReactions.For(lists.Connection.Http);
        if (ReferenceEquals(_accepted, accepted))
        {
            return;
        }

        _accepted?.Accepted -= OnAccepted;
        _accepted = accepted;
        _accepted.Accepted += OnAccepted;
    }

    // Another pane had it accepted. A read on its way here may have started before that, so it is asked again.
    private void OnAccepted(object from, int item, int comment, ReactionKind kind, bool mine)
    {
        if (ReferenceEquals(from, this) || !_shown.TryGetValue(item, out var row))
        {
            return;
        }

        var reading = ReferenceEquals(row, pane.Selected) && pane.Discussion.IsLoading;
        Apply(row, comment, kind, mine);
        if (reading)
        {
            pane.ReadDiscussionAgain(row);
        }
    }

    /// <summary>Starts by <c>--action</c>; null for another name.</summary>
    internal bool? StartAction(string name)
    {
        if (name.StartsWith(OpenPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (CanReact && int.TryParse(name.AsSpan(OpenPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && pane.Comments.FirstOrDefault(c => c.Id == id) is { } found)
            {
                pane.SelectedTab = WorkItemTab.Discussion;
                found.IsPickerOpen = true;
                return true;
            }

            return false;
        }

        foreach (var (prefix, give) in new[] { (AddPrefix, true), (RemovePrefix, false) })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return name[prefix.Length..].Split(':') is [var c, var k]
                    && int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var comment)
                    && CommentReactions.Parse(k) is { } kind
                    && Start(comment, kind, give);
            }
        }

        return null;
    }

    /// <summary>F5: what was refused until now no longer counts.</summary>
    internal void TryAgain()
    {
        if (_access is null)
        {
            return;
        }

        _since = pane.Services?.Time.GetUtcNow() ?? DateTimeOffset.UtcNow;
        AccessRead = ReadAccessAsync();
    }

    public void Dispose()
    {
        _accepted?.Accepted -= OnAccepted;

        if (_access is not null)
        {
            _access.Changed -= OnAccessChanged;
        }
    }

    // Once there is a token record to watch, and again after the connection changed.
    private void Watch()
    {
        if (pane.Services?.Access is not { } access)
        {
            return;
        }

        if (_access is null)
        {
            _access = access;
            access.Changed += OnAccessChanged;
        }

        if (!ReferenceEquals(_readFor, lists.Connection))
        {
            _readFor = lists.Connection;
            AccessRead = ReadAccessAsync();
        }
    }

    private void OnAccessChanged(object? sender, EventArgs e) => AccessRead = ReadAccessAsync();

    private async Task ReadAccessAsync()
    {
        if (_access is not { } access)
        {
            return;
        }

        var writes = await access.ReadWritesAsync(lists.Connection);
        var refused = writes.Any(w => w.Refused && w.At > _since && w.Scope == TokenScopes.WorkItems.Scope);
        if (refused != _isRefused)
        {
            _isRefused = refused;
            pane.ShowDiscussionAgain();
        }
    }
}
