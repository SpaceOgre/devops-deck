using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.Phone.Requests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>How a write ended, as the person is told.</summary>
public enum SendOutcome
{
    Sent,

    /// <summary>Azure DevOps does not have it: there was no connection, or it said no.</summary>
    NotSent,

    /// <summary>The token works and may not do this, or the person may not.</summary>
    Refused,

    /// <summary>The token itself is not accepted any more. Azure DevOps does not have it.</summary>
    TokenRefused,

    /// <summary>No answer came, or none that says it. Only the person decides whether it is sent again.</summary>
    MayHaveBeenSent,
}

/// <param name="Outcome">How it ended.</param>
/// <param name="Text">Why, in words; empty when it was sent. Never an address, a server's text or what was written.</param>
public sealed record SendResult(SendOutcome Outcome, string Text = "");

/// <summary>
/// The one place that sends a write, for a tap and for nothing else. It allows exactly the request it is about to send
/// (<see cref="WritePermit"/>), sends it once, one at a time, and never again by itself: its transport has no retries. What the
/// answer means is <see cref="AdoApiException.WriteMayHaveArrived"/>'s to say.
/// </summary>
internal sealed class SendStep
{
    private readonly AdoHttp _http;
    private readonly WritePermit _permit;
    private readonly string _project;
    private readonly TimeProvider _time;
    private readonly CoreClient _core;
    private readonly GitClient _git;
    private readonly WorkItemsClient _workItems;

    internal SendStep(AdoHttp http, WritePermit permit, string project, Guid projectId, TimeProvider time)
    {
        _http = http.WithoutRetries();
        _permit = permit;
        _project = project;
        _time = time;
        _core = new CoreClient(_http);
        _git = new GitClient(_http, projectId);
        _workItems = new WorkItemsClient(_http, project, projectId);
    }

    /// <summary>A write is on its way: no other goes beside it.</summary>
    internal bool IsBusy { get; private set; }

    /// <summary>A comment on a work item, as Markdown; null when another write is on its way.</summary>
    internal Task<SendResult?> CommentOnWorkItemAsync(int id, string text) => SendAsync(
        _http.BuildUri(WorkItemsClient.CommentsPath(_project, id), WorkItemsClient.AddCommentQuery, WorkItemsClient.CommentsApiVersion),
        Json(WorkItemsClient.CommentBody(text), AdoJsonContext.Default.WorkItemCommentCreate),
        () => _workItems.AddCommentAsync(_project, id, text));

    /// <summary>A comment on a pull request itself, as a new thread; null when another write is on its way.</summary>
    internal Task<SendResult?> CommentOnPullRequestAsync(Guid repository, int id, string text) => SendAsync(
        _http.BuildUri(GitClient.ThreadsPath(_project, repository, id)),
        Json(GitClient.NewThreadBody(text), AdoJsonContext.Default.ThreadCreate),
        () => _git.CreateThreadAsync(_project, repository, id, text));

    private static byte[] Json<T>(T body, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(body, type);

    private async Task<SendResult?> SendAsync(Uri to, byte[] body, Func<Task> write)
    {
        if (IsBusy)
        {
            return null;
        }

        IsBusy = true;
        try
        {
            using (_permit.Allow("POST", to, body))
            {
                await write();
            }

            return new SendResult(SendOutcome.Sent);
        }
        catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired)
        {
            return await IsTokenRefusedAsync()
                ? new SendResult(SendOutcome.TokenRefused, "Azure DevOps no longer accepts the token. It has expired or was revoked. Your text is kept: only a new token is needed.")
                : new SendResult(SendOutcome.Refused, RefusedWords);
        }
        catch (AdoApiException ex)
        {
            return ResultOf(ex);
        }
        catch (RequestRefusedException)
        {
            return new SendResult(SendOutcome.NotSent, "The app stopped it before it left the phone.");
        }
#pragma warning disable CA1031 // Whatever happens is told, and what is not known is told as that.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new SendResult(SendOutcome.MayHaveBeenSent, NoAnswer);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private const string NoAnswer = "The connection broke before Azure DevOps answered.";

    private const string RefusedWords = "Azure DevOps refused it. Nothing was changed.";

    private SendResult ResultOf(AdoApiException ex) => ex switch
    {
        // Its answer could not be read, but it said yes.
        { WriteWasAccepted: true } => new(SendOutcome.Sent),
        { WriteMayHaveArrived: true, Kind: AdoErrorKind.Network } => new(SendOutcome.MayHaveBeenSent, NoAnswer),
        { WriteMayHaveArrived: true } => new(SendOutcome.MayHaveBeenSent, "Azure DevOps had a problem, and did not say whether it has the comment."),
        { Kind: AdoErrorKind.Forbidden } => new(SendOutcome.Refused, RefusedWords),
        { Kind: AdoErrorKind.Network } => new(SendOutcome.NotSent, "There is no connection to Azure DevOps."),
        { Kind: AdoErrorKind.NotFound } => new(SendOutcome.NotSent, "It is gone, or you may not see it any more."),
        { Kind: AdoErrorKind.OtherProject } => new(SendOutcome.NotSent, "It is in another project."),
        { Kind: AdoErrorKind.RateLimited } => new(SendOutcome.NotSent, Trouble.Of(ex, ReadSubject.Discussion, _time).Text),
        { StatusCode: System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed } =>
            new(SendOutcome.NotSent, "It was changed at the same moment. Try again."),
        _ => new(SendOutcome.NotSent, "Azure DevOps did not take it."),
    };

    // A token without the permission is answered with a 401 too. Who it belongs to can be read with any token that works, so
    // that is asked once: a permission that is missing must not stop what the token does read.
    private async Task<bool> IsTokenRefusedAsync()
    {
        try
        {
            await _core.GetConnectionDataAsync();
            return false;
        }
        catch (AdoApiException ex)
        {
            return ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired;
        }
#pragma warning disable CA1031 // The write was refused, whatever became of this question.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}
