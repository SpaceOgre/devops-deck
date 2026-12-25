using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// One row of the pane's Pull requests section, on the pane's link cursor after the child items: a pull request in the
/// project opens beside (<c>pullrequest:4790</c>), Shift+Enter or Ctrl+click in the browser; one in another project in the
/// browser only.
/// </summary>
public sealed class WorkItemPullRequestRow
{
    private readonly Func<Task> _openInBrowser;

    public WorkItemPullRequestRow(LinkedPullRequest pullRequest, bool showRepository, ActiveConnection connection, Func<Task> openInBrowser)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        _openInBrowser = openInBrowser ?? throw new ArgumentNullException(nameof(openInBrowser));
        PullRequest = pullRequest;
        Label = pullRequest.Label;
        Title = pullRequest.PullRequest?.Title is { Length: > 0 } title ? title : NoTitle(pullRequest);
        Repository = showRepository && pullRequest.Repository is { } repository ? repository : string.Empty;
        (StateText, Tone) = pullRequest.State switch
        {
            LinkedPullRequestState.Active => ("Active", BadgeTone.Running),
            LinkedPullRequestState.Draft => ("Draft", BadgeTone.Draft),
            LinkedPullRequestState.Completed => ("Completed", BadgeTone.Succeeded),
            LinkedPullRequestState.Abandoned => ("Abandoned", BadgeTone.Neutral),
            LinkedPullRequestState.Reading or LinkedPullRequestState.OtherProject
                or LinkedPullRequestState.NotRead or LinkedPullRequestState.ReadFailed => (string.Empty, BadgeTone.Neutral),
        };
        ArgumentNullException.ThrowIfNull(connection);
        Ref = connection.Beside(pullRequest.Artifact.ProjectId)?.Item(PullRequests.PullRequestsFeature.ItemKind, pullRequest.Id.ToString(CultureInfo.InvariantCulture));
        var where = Repository.Length > 0 ? $" in {Repository}" : string.Empty;
        var state = StateText.Length > 0 ? $" ({StateText.ToLowerInvariant()})" : string.Empty;
        var why = pullRequest.Error is { Length: > 0 } error ? $" {error}" : string.Empty;
        ToolTip = $"{Label}{where}: {Title}{state}.{why} " + (Ref is not null ? "Opens beside; Ctrl+click opens it in the browser." : "Opens in the browser.");
    }

    public LinkedPullRequest PullRequest { get; }

    /// <summary><c>!4790</c>.</summary>
    public string Label { get; }

    /// <summary>Its title once read; else what is known (reading, could not be read: the reason is in the tooltip, another project, not read).</summary>
    public string Title { get; }

    /// <summary>Its repository's name when it is not the versioned one (see <see cref="WorkItemPullRequestsRule.ShowsRepository"/>), else empty.</summary>
    public string Repository { get; }

    public bool HasRepository => Repository.Length > 0;

    /// <summary>Active, Draft, Completed, Abandoned; empty while not read.</summary>
    public string StateText { get; }

    public bool HasState => StateText.Length > 0;

    public BadgeTone Tone { get; }

    /// <summary>Abandoned, or not read (reading, failed, another project, past the cap): a muted title.</summary>
    public bool IsMuted => PullRequest.State is not (LinkedPullRequestState.Active or LinkedPullRequestState.Draft or LinkedPullRequestState.Completed);

    /// <summary>The pull request beside, or null (another project: the browser only).</summary>
    public ItemRef? Ref { get; }

    public string ToolTip { get; }

    public Task OpenInBrowserAsync() => _openInBrowser();

    private static string NoTitle(LinkedPullRequest pullRequest) => pullRequest.State switch
    {
        LinkedPullRequestState.Reading => "Reading…",
        LinkedPullRequestState.ReadFailed => "Could not be read",
        LinkedPullRequestState.OtherProject => "In another project: not read",
        LinkedPullRequestState.NotRead => $"Not read: only the first {LoadWorkItemPullRequests.MaxReads.ToString(CultureInfo.InvariantCulture)} linked pull requests are read",
        LinkedPullRequestState.Active or LinkedPullRequestState.Draft
            or LinkedPullRequestState.Completed or LinkedPullRequestState.Abandoned => "Pull request",
    };
}

/// <summary>The Pull requests section's rules that are not one row's.</summary>
public static class WorkItemPullRequestsRule
{
    /// <summary>
    /// Whether the rows name their repository: with <c>versioning</c>, the rows of a repository other than
    /// <paramref name="versionedRepository"/> (by name, ignoring case); without it, every row once the pull requests read
    /// are in more than one repository.
    /// </summary>
    public static Func<LinkedPullRequest, bool> ShowsRepository(IReadOnlyList<LinkedPullRequest> pullRequests, string? versionedRepository)
    {
        ArgumentNullException.ThrowIfNull(pullRequests);
        if (versionedRepository is { Length: > 0 } versioned)
        {
            return p => p.Repository is { } name && !string.Equals(name, versioned, StringComparison.OrdinalIgnoreCase);
        }

        var several = pullRequests.Select(p => p.Repository).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        return _ => several;
    }
}
