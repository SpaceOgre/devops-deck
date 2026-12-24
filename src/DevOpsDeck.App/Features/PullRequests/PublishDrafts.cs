using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A draft in the publish dialog: what it becomes, its whole text, and whether it goes along.</summary>
public sealed partial class DraftChoice : ObservableObject
{
    private readonly Action _changed;

    internal DraftChoice(CommentDraft draft, string where, WriteRequest request, Func<CancellationToken, Task<SentComment?>> send, string sentText, bool onFile, int? line, Action changed)
    {
        Draft = draft;
        Line = line;
        Where = where;
        Request = request;
        Send = send;
        SentText = sentText;
        OnFile = onFile;
        _changed = changed;
    }

    public CommentDraft Draft { get; }

    /// <summary><c>New comment on src/RetryBudget.cs, line 42</c>.</summary>
    public string Where { get; }

    public string Text => Draft.Text;

    /// <summary>What was said the last time it was sent, or null.</summary>
    public string? Refusal => DraftRules.Said(Draft);

    [ObservableProperty]
    public partial bool IsTicked { get; set; } = true;

    internal WriteRequest Request { get; }

    internal Func<CancellationToken, Task<SentComment?>> Send { get; }

    internal string SentText { get; }

    internal bool OnFile { get; }

    internal int? Line { get; }

    partial void OnIsTickedChanged(bool value) => _changed();
}

/// <summary>How publishing several ended when not all of them were taken.</summary>
/// <param name="Title"><c>2 published, 1 is still a draft</c>.</param>
/// <param name="Reason">Why, in words.</param>
/// <param name="DraftId">The draft it stopped at.</param>
public sealed record PublishResult(string Title, string Reason, Guid DraftId);

/// <summary>
/// The publish dialog's choices, and the sending: one after another in the order shown. Each is marked on disk before its
/// request goes out (<see cref="ConnectionDrafts.BeginSending"/>) and is gone only when Azure DevOps took it. An unclear
/// answer stops the rest and is never sent again by the app. The threads are read once before the first: a comment that is
/// there already can then never be taken for one sent now.
/// </summary>
public sealed class PublishDraftsForm : ActionForm
{
    private readonly ConnectionDrafts _store;
    private readonly ActiveConnection _connection;
    private readonly PullRequestSnapshot _pr;
    private readonly Action<PublishResult?> _ended;

    internal PublishDraftsForm(ActiveConnection connection, PullRequestSnapshot pr, ConnectionDrafts store, IReadOnlyList<DraftRow> drafts, IReadOnlyList<string> leftOut, bool onFile, Action<PublishResult?> ended)
    {
        _store = store;
        _connection = connection;
        _pr = pr;
        _ended = ended;
        LeftOut = leftOut;
        Choices = [.. drafts.Select(d => PublishDrafts.Choice(connection, pr, d, onFile, Changed))];
    }

    public IReadOnlyList<DraftChoice> Choices { get; }

    /// <summary>With one draft there is nothing to choose.</summary>
    public bool HasChoice => Choices.Count > 1;

    /// <summary>The drafts that are not in the list, and why.</summary>
    public IReadOnlyList<string> LeftOut { get; }

    public bool HasLeftOut => LeftOut.Count > 0;

    private IEnumerable<DraftChoice> Ticked => Choices.Where(c => c.IsTicked);

    public override IReadOnlyList<WriteRequest> Requests => [.. Ticked.Select(c => c.Request)];

    public override string Subject => _pr.About;

    public override string? Problem => Ticked.Any() ? null : "Tick at least one draft to publish.";

    public override string? ConfirmText => HasChoice ? $"Publish {Ticked.Count().ToString(CultureInfo.InvariantCulture)}" : null;

    private void Changed() => ChoicesChanged();

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        using var publishing = _store.Publishing(_pr.RepositoryId, _pr.Id);
        var chosen = Ticked.ToList();
        var (published, discarded) = (0, 0);
        var failures = new List<Failure>();
        _ended(null);
        var (me, threads) = await ReadThreadsAsync(cancellationToken);
        var answered = new List<(string Text, SentComment? Became)>();
        foreach (var choice in chosen)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_store.Find(choice.Draft.Id) is not { } now)
            {
                // Discarded while the others were sent.
                discarded++;
                continue;
            }

            Failure failure;
            try
            {
                if (Mark(choice, now, threads, me, answered) is { } found)
                {
                    failures.Add(found);
                    continue;
                }

                try
                {
                    Took(await choice.Send(cancellationToken));
                    continue;
                }
                catch (AdoApiException ex) when (ex.WriteWasAccepted)
                {
                    // Azure DevOps took it; only its answer could not be read.
                    Took(null);
                    continue;
                }
                catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
                {
                    var reason = PublishDrafts.Refused(choice.Draft, ex);
                    _store.Refused(choice.Draft.Id, reason);
                    failure = new Failure(choice, reason, ex, GoOn: PublishDrafts.IsItsOwn(ex));
                }
                catch (Exception ex)
                {
                    // Also a cancelled send and what nobody foresaw: it went out, so it may have arrived.
                    _store.Unanswered(choice.Draft.Id);
                    failure = new Failure(choice, $"It is not known whether {Name(choice)} arrived: Azure DevOps gave no clear answer.", ex, GoOn: false) { IsUnknown = true };
                }
            }
            catch (ActionNotSentException ex)
            {
                // About this draft alone: the others go on.
                failure = new Failure(choice, $"{ex.Message} Nothing was sent for {Name(choice)}.", ex, GoOn: true);
            }
            catch (DraftsNotSavedException ex)
            {
                // The mark is not on disk, so nothing was sent, and no other can be marked either.
                failure = new Failure(choice, $"{ex.Message} Nothing was sent for {Name(choice)}.", ex, GoOn: false);
            }

            failures.Add(failure);
            if (!failure.GoOn)
            {
                break;
            }

            void Took(SentComment? became)
            {
                _store.Published(choice.Draft.Id, became);
                answered.Add((choice.SentText, became));
                published++;
            }
        }

        if (failures.Count == 0 && published > 0)
        {
            SuccessMessage = $"Published {Comments(published)} on !{_pr.Id}.{(discarded == 0 ? string.Empty : $" {DraftRules.Count(discarded)} discarded meanwhile {(discarded == 1 ? "was" : "were")} not sent.")}";
            return;
        }

        if (failures.Count == 0)
        {
            throw new ActionNotSentException("Nothing was sent: what was chosen has been discarded.");
        }

        throw Ended(failures, published, [.. chosen.Select(c => c.Draft.Id).Where(id => _store.Find(id) is not null)]);
    }

    // The one not known to have arrived is what the user must look at; the others say on their cards why they are there.
    private ActionFailedException Ended(List<Failure> failures, int published, IReadOnlyList<Guid> left)
    {
        var worst = failures.Find(f => f.IsUnknown) ?? failures[0];
        var others = failures.Count - 1;
        var not = failures.Count(f => f.IsUnknown) > 1 ? "published" : "taken";
        var reason = others == 0 ? worst.Reason : $"{worst.Reason} {(others == 1 ? $"Another was not {not}: its card says" : $"{Number(others)} others were not {not}: their cards say")} why.";
        var unknown = failures.Where(f => f.IsUnknown).Select(f => f.Choice.Draft.Id).ToList();
        var rest = left.Count(id => !unknown.Contains(id));
        var notKnown = unknown.Count == 1 ? "1 is not known to have arrived" : $"{Number(unknown.Count)} are not known to have arrived";
        var still = worst.IsUnknown
            ? rest == 0 ? notKnown : $"{notKnown}, {DraftRules.Count(rest)} not sent or not taken"
            : left.Count switch { 0 => null, 1 => "1 is still a draft", var more => $"{Number(more)} are still drafts" };
        var done = published > 0 ? $"{Number(published)} published" : worst.IsUnknown ? null : "Nothing published";
        var title = string.Join(", ", new[] { done, still }.OfType<string>());
        _ended(new PublishResult(title, reason, worst.Choice.Draft.Id));
        return new ActionFailedException($"{title}. {reason}", worst.Error) { PartWay = published > 0, ReadAgain = true };
    }

    // Nothing is sent before what is there is known: offline, that also keeps a draft a draft and not "not known".
    private async Task<(Guid Me, IReadOnlyList<PullRequestThread> Threads)> ReadThreadsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await _connection.GetUserIdAsync(cancellationToken), await LoadPullRequestConversation.ThreadsAsync(_connection, _pr, cancellationToken));
        }
        catch (AdoApiException ex)
        {
            throw new ActionNotSentException($"Nothing was sent: the comments that are there could not be read first. {ex.Message}", ex);
        }
    }

    // What the dialog showed is what is sent: a draft changed since stays a draft. One sent before without a clear answer is
    // looked for once more, with the text it had then, as it may have arrived since.
    private Failure? Mark(DraftChoice choice, CommentDraft now, IReadOnlyList<PullRequestThread> threads, Guid me, List<(string Text, SentComment? Became)> answered)
    {
        const string Changed = "The draft changed after the dialog opened, so it was not sent.";
        if (now.State != CommentDraftState.Kept || now.SavedAt != choice.Draft.SavedAt || !string.Equals(now.Text, choice.Draft.Text, StringComparison.Ordinal))
        {
            throw new ActionNotSentException(Changed);
        }

        if (now.AuthorId != me)
        {
            throw new ActionNotSentException("Another person wrote the draft, so it was not sent.");
        }

        var before = DraftRules.Judge(now, threads, me, _store.On(me, _pr.RepositoryId, _pr.Id), now.SavedAt);
        if (before.Check != DraftCheck.NotThere)
        {
            _store.Save(now with { State = CommentDraftState.Unknown, Refusal = null });
            var name = Name(choice);
            var reason = $"{char.ToUpperInvariant(name[0])}{name[1..]} was sent once before, and a comment with {(before.IsEarlierText ? "the text it had then" : "the same text")} from you is there now. It was not sent again.";
            return new Failure(choice, reason, new ActionNotSentException(reason), GoOn: true) { IsUnknown = true };
        }

        var same = answered.Where(a => string.Equals(a.Text, choice.SentText, StringComparison.Ordinal)).Select(a => a.Became).ToList();
        IReadOnlyList<SentComment> others = [.. DraftRules.WithText(threads, choice.SentText), .. same.OfType<SentComment>()];
        if (_store.BeginSending(choice.Draft.Id, choice.SentText, choice.OnFile, choice.Line, others, knowsOthers: !same.Contains(null)) is null)
        {
            throw new ActionNotSentException(Changed);
        }

        return null;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Comments(int count) => count == 1 ? "1 comment" : $"{Number(count)} comments";

    private sealed record Failure(DraftChoice Choice, string Reason, Exception Error, bool GoOn)
    {
        public bool IsUnknown { get; init; }
    }

    private static string Name(DraftChoice choice) => $"the {char.ToLowerInvariant(choice.Where[0])}{choice.Where[1..]}";
}

/// <summary>
/// Publishes drafts of the selected pull request: the three comment writes there are (<see cref="AddPullRequestComment"/>,
/// <see cref="ReplyToThread"/>, <see cref="AddPullRequestLineComment"/>), one request per draft. Always asks.
/// </summary>
public static class PublishDrafts
{
    public const string Name = "publish-drafts";

    internal static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, ConnectionDrafts store, IReadOnlyList<DraftRow> drafts, IReadOnlyList<string> leftOut, bool onFile, Action<PublishResult?> ended, Action refresh)
    {
        var form = new PublishDraftsForm(connection, pr, store, drafts, leftOut, onFile, ended);
        var what = drafts.Count == 1 ? "this comment" : $"{drafts.Count.ToString(CultureInfo.InvariantCulture)} comments";
        return ActionRequest.ForForm(
            $"Publish {what} on !{pr.Id}?",
            $"Everyone who can see the pull request sees {(drafts.Count == 1 ? "it" : "them")}, and Azure DevOps may send mail about each. A new comment counts as unresolved until someone resolves it.",
            form,
            "Publish") with
        {
            Name = Name,
            Refresh = refresh,
        };
    }

    internal static DraftChoice Choice(ActiveConnection connection, PullRequestSnapshot pr, DraftRow row, bool onFile, Action changed)
    {
        var (draft, place) = (row.Draft, row.Place);
        var text = DraftRules.SentText(draft);
        var threads = GitClient.ThreadsPath(connection.Project, pr.RepositoryId, pr.Id);
        if (draft.Kind == CommentDraftKind.Reply)
        {
            var thread = draft.ThreadId!.Value;
            return new DraftChoice(
                draft,
                $"Reply to {draft.ThreadName ?? "a thread"}{(row.IsThreadResolved ? " (resolved, and stays so)" : string.Empty)}",
                WriteRequest.Json(connection.Http, "POST", GitClient.CommentsPath(connection.Project, pr.RepositoryId, pr.Id, thread), GitClient.ReplyBody(text), AdoJsonContext.Default.CommentCreate),
                async ct => (await connection.Git.AddCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread, text, ct)).Id is > 0 and var id ? new SentComment(thread, id) : null,
                text,
                onFile: false,
                line: null,
                changed);
        }

        var (body, where) = draft.Kind == CommentDraftKind.New ? (GitClient.NewThreadBody(text), "the pull request")
            : onFile ? (AddPullRequestLineComment.FileBody(place!.Anchor, text), $"{place.Anchor.FilePath.TrimStart('/')} (the file, not a line)")
            : (AddPullRequestLineComment.Body(place!.Anchor, text), $"{place.Anchor.FilePath.TrimStart('/')}, {place.Lines}");
        return new DraftChoice(
            draft,
            $"New comment on {where}",
            WriteRequest.Json(connection.Http, "POST", threads, body, AdoJsonContext.Default.ThreadCreate),
            async ct => await connection.Git.CreateThreadAsync(connection.Project, pr.RepositoryId, pr.Id, body, ct) is { Id: > 0, Comments: [{ Id: > 0 } first, ..] } created ? new SentComment(created.Id, first.Id) : null,
            text,
            onFile,
            onFile ? null : place?.Anchor.StartLine,
            changed);
    }

    /// <summary>Whether a refusal is about that comment alone, so the others may still be taken.</summary>
    internal static bool IsItsOwn(AdoApiException error) => error.Kind is AdoErrorKind.NotFound or AdoErrorKind.Unexpected;

    internal static string Refused(CommentDraft draft, AdoApiException error) =>
        draft.Kind == CommentDraftKind.Reply && error.Kind == AdoErrorKind.NotFound
            ? $"Azure DevOps did not take the reply to {draft.ThreadName ?? "a thread"}: the thread, or the pull request, is gone."
            : $"Azure DevOps did not take it: {error.Message}";
}
