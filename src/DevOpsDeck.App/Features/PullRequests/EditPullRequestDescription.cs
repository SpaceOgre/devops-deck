using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Changes a pull request's description and nothing else of it: <c>PATCH …/pullRequests/{id}</c> with
/// <c>{ "description": … }</c>, after it is read again and is still the one the edit began with (<see cref="MessageEdit"/>).
/// Offered on every open pull request: whose it is does not decide who may change it.
/// </summary>
public static class EditPullRequestDescription
{
    public static ActionAvailability Check(PullRequestSnapshot pr) => PullRequestRules.Closed(pr) ?? ActionAvailability.Available;

    /// <summary>Which text it is: of which organisation, project, person and pull request.</summary>
    public static string KeyOf(ActiveConnection connection, int pullRequest)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return FormattableString.Invariant($"{connection.ProjectUrl} {connection.UserId} !{pullRequest} description");
    }

    /// <param name="connection">The connection.</param>
    /// <param name="pr">The pull request.</param>
    /// <param name="began">The whole description, as just read; a list's may be cut.</param>
    /// <param name="saved">Told the description once Azure DevOps has it.</param>
    /// <param name="refresh">After it is saved.</param>
    /// <param name="people">Names the people it mentions.</param>
    /// <param name="mentions">What is suggested while typing.</param>
    /// <param name="names">Reads the names of people not known here.</param>
    public static ActionRequest Create(
        ActiveConnection connection, PullRequestSnapshot pr, string began, Action<string>? saved, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null,
        Func<IReadOnlyList<Guid>, Task>? names = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        var edit = new MessageEdit(
            KeyOf(connection, pr.Id),
            began,
            ct => PullRequestTexts.DescriptionAsync(connection, pr, ct),
            async (text, ct) => (await connection.Git.UpdateDescriptionAsync(connection.Project, pr.RepositoryId, pr.Id, text, ct)).Description)
        {
            MaxLength = EditRules.MaxDescription,
            Saved = saved,
            ReadNames = names,
        };
        return (edit.Request(
            $"Edit the description of !{pr.Id}?",
            "Your text takes the place of the description.",
            text => WriteRequest.Json(connection.Http, "PATCH", path, GitClient.DescriptionBody(text), AdoJsonContext.Default.PullRequestDescriptionUpdate),
            pr.About,
            "Description (Ctrl+Enter saves)",
            $"Saved the description of !{pr.Id}.") with
        {
            Name = PullRequestActions.EditDescription.Name,
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions).WithImages(ImageTarget.ForPullRequest(connection, pr.RepositoryId, pr.Id));
    }
}
