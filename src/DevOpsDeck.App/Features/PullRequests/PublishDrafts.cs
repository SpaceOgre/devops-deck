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

    internal DraftChoice(CommentDraft draft, string where, WriteRequest request, Func<CancellationToken, Task> send, string sentText, bool onFile, int? line, Action changed)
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
    public string? Refusal => Draft.Refusal;

    [ObservableProperty]
    public partial bool IsTicked { get; set; } = true;

    internal WriteRequest Request { get; }

    internal Func<CancellationToken, Task> Send { get; }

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
/// answer stops the rest and is never sent again by the app.
/// </summary>
public sealed class PublishDraftsForm : ActionForm
{
    private readonly ConnectionDrafts _store;
    private readonly PullRequestSnapshot _pr;
    private readonly Action<PublishResult?> _ended;

    internal PublishDraftsForm(ActiveConnection connection, PullRequestSnapshot pr, ConnectionDrafts store, IReadOnlyList<DraftRow> drafts, IReadOnlyList<string> leftOut, bool onFile, Action<PublishResult?> ended)
    {
        _store = store;
        _pr = pr;
        _ended = ended;
        LeftOut = leftOut;
        Choices = [.. drafts.Select(d => PublishDrafts.Choice(connection, pr, d.Draft, d.Place, onFile, Changed))];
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
        var chosen = Ticked.ToList();
        var published = 0;
        (DraftChoice Draft, string Reason, Exception Error)? first = null;
        var unknown = false;
        _ended(null);
        foreach (var choice in chosen)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Exception error;
            bool goOn;
            string reason;
            try
            {
                if (!Mark(choice))
                {
                    throw new ActionNotSentException("The draft changed after the dialog opened, so it was not sent.");
                }

                try
                {
                    await choice.Send(cancellationToken);
                    _store.Published(choice.Draft.Id);
                    published++;
                    continue;
                }
                catch (AdoApiException ex) when (ex.WriteWasAccepted)
                {
                    // Azure DevOps took it; only its answer could not be read.
                    _store.Published(choice.Draft.Id);
                    published++;
                    continue;
                }
                catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
                {
                    reason = PublishDrafts.Refused(choice.Draft, ex);
                    _store.Refused(choice.Draft.Id, reason);
                    goOn = PublishDrafts.IsItsOwn(ex);
                    error = ex;
                }
                catch (Exception ex)
                {
                    // Also a cancelled send and what nobody foresaw: it went out, so it may have arrived.
                    _store.Unanswered(choice.Draft.Id);
                    unknown = true;
                    reason = $"It is not known whether {Name(choice)} arrived: Azure DevOps gave no clear answer.";
                    goOn = false;
                    error = ex;
                }
            }
            catch (Exception ex) when (ex is DraftsNotSavedException or ActionNotSentException)
            {
                // The mark is not on disk, so nothing was sent.
                reason = $"{ex.Message} Nothing was sent for {Name(choice)}.";
                goOn = false;
                error = ex;
            }

            first ??= (choice, reason, error);
            if (!goOn)
            {
                break;
            }
        }

        if (first is not { } failed)
        {
            SuccessMessage = published == 1 ? $"Published 1 comment on !{_pr.Id}." : $"Published {published.ToString(CultureInfo.InvariantCulture)} comments on !{_pr.Id}.";
            return;
        }

        var left = chosen.Count - published;
        var still = unknown
            ? left == 1 ? "1 is not known to have arrived" : $"1 is not known to have arrived, {DraftRules.Count(left - 1)} not sent or not taken"
            : left == 1 ? "1 is still a draft" : $"{left.ToString(CultureInfo.InvariantCulture)} are still drafts";
        var title = published == 0 ? unknown ? still : $"Nothing published, {still}" : $"{published.ToString(CultureInfo.InvariantCulture)} published, {still}";
        _ended(new PublishResult(title, failed.Reason, failed.Draft.Draft.Id));
        throw new ActionFailedException($"{title}. {failed.Reason}", failed.Error) { PartWay = published > 0, ReadAgain = true };
    }

    // What the dialog showed is what is sent: a draft changed since stays a draft.
    private bool Mark(DraftChoice choice) =>
        _store.Find(choice.Draft.Id) is { } now && now.SavedAt == choice.Draft.SavedAt && string.Equals(now.Text, choice.Draft.Text, StringComparison.Ordinal)
        && _store.BeginSending(choice.Draft.Id, choice.SentText, choice.OnFile, choice.Line) is not null;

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

    internal static DraftChoice Choice(ActiveConnection connection, PullRequestSnapshot pr, CommentDraft draft, DraftPlace? place, bool onFile, Action changed)
    {
        var text = DraftRules.SentText(draft);
        var threads = GitClient.ThreadsPath(connection.Project, pr.RepositoryId, pr.Id);
        if (draft.Kind == CommentDraftKind.Reply)
        {
            var thread = draft.ThreadId!.Value;
            return new DraftChoice(
                draft,
                $"Reply to {draft.ThreadName ?? "a thread"}",
                WriteRequest.Json(connection.Http, "POST", GitClient.CommentsPath(connection.Project, pr.RepositoryId, pr.Id, thread), GitClient.ReplyBody(text), AdoJsonContext.Default.CommentCreate),
                ct => connection.Git.AddCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread, text, ct),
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
            ct => connection.Git.CreateThreadAsync(connection.Project, pr.RepositoryId, pr.Id, body, ct),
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
