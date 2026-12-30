using DevOpsDeck.App.Features.Search;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone;

/// <summary>What went wrong, as the screens tell them apart.</summary>
public enum TroubleKind
{
    /// <summary>Azure DevOps could not be reached: what is on screen is from before.</summary>
    NoNetwork,

    /// <summary>The token has expired, was revoked or is wrong: a new one is needed.</summary>
    TokenRefused,

    /// <summary>The token works, but not for this.</summary>
    MissingScope,

    /// <summary>The item is gone, or the person may not see it (Azure DevOps answers the same for both), or it is in another project.</summary>
    CannotBeRead,

    /// <summary>Azure DevOps asks to wait.</summary>
    AskedToWait,

    /// <summary>Anything else: a problem at Azure DevOps, an answer the app does not know.</summary>
    Other,
}

/// <summary>What is read, for the words of a failure: the thing, and the scope a token needs for it.</summary>
public sealed record ReadSubject(string What, string Scope)
{
    /// <summary>What a 401 says when nothing is read beside it that would tell a refused token from a missing scope.</summary>
    public string? Unauthorized { get; init; }

    /// <summary>What a 404 says, when more is known than that it is gone or may not be seen.</summary>
    public string? NotFound { get; init; }

    private static string Refused(string what, string scope) =>
        $"Azure DevOps refused to show {what}. The token may not read them (it needs {scope}), or it has expired. Tick it on the token in Azure DevOps, or paste a new token.";

    public static ReadSubject PullRequests { get; } = new("pull requests", "Code: Read");

    public static ReadSubject PullRequest { get; } = new("this pull request", "Code: Read");

    public static ReadSubject Files { get; } = new("the changed files", "Code: Read");

    public static ReadSubject File { get; } = new("this file", "Code: Read");

    public static ReadSubject WorkItems { get; } = new("work items", "Work Items: Read");

    public static ReadSubject WorkItem { get; } = new("this work item", "Work Items: Read");

    public static ReadSubject LinkedWorkItems { get; } = new("the work items linked to it", "Work Items: Read");

    public static ReadSubject Discussion { get; } = new("the discussion", "Work Items: Read");

    public static ReadSubject WorkItemComment { get; } = new("the comment", "Work Items: Read");

    public static ReadSubject PullRequestComment { get; } = new("the comment", "Code: Read");

    public static ReadSubject LinkedPullRequests { get; } = new("the pull requests linked to it", "Code: Read");

    public static ReadSubject Search { get; } = new("the search in Azure DevOps", "Work Items: Read")
    {
        Unauthorized = "Azure DevOps refused the search. The token may not search work items (it needs Work Items: Read), or it has expired.",
    };

    public static ReadSubject CodeSearch { get; } = new("the code search in Azure DevOps", "Code: Read")
    {
        Unauthorized = "Azure DevOps refused the search. The token may not search code (it needs Code: Read), or it has expired.",
        NotFound = SearchCode.NotAvailable,
    };

    private const string WikiScope = "Wiki: Read";

    /// <summary>A 401 of these is told as a scope at once: a token made before the app had the wiki has none of them.</summary>
    public static ReadSubject Wikis { get; } = new("the wiki", WikiScope) { Unauthorized = RefusedWiki("the wiki") };

    public static ReadSubject WikiPages { get; } = new("the wiki's pages", WikiScope)
    {
        Unauthorized = RefusedWiki("the wiki's pages"),
        NotFound = "Azure DevOps cannot show these pages: they were moved or removed, or you may not see them.",
    };

    public static ReadSubject WikiPage { get; } = new("this page", WikiScope)
    {
        Unauthorized = RefusedWiki("this page"),
        NotFound = "This page is not in the wiki: it was moved or removed, or you may not see it.",
    };

    public static ReadSubject WikiSearch { get; } = new("the wiki search in Azure DevOps", WikiScope)
    {
        Unauthorized = $"Azure DevOps refused the search. The token may not search the wiki (it needs {WikiScope}), or it has expired.",
        NotFound = "The wiki search is not available in this organisation.",
    };

    private static string RefusedWiki(string what) =>
        $"Azure DevOps refused to show {what}. The token may not read it (it needs {WikiScope}), or it has expired. Tick it on the token in Azure DevOps, or paste a new token.";

    public static ReadSubject Repositories { get; } = new("the repositories", "Code: Read");

    public static ReadSubject Branches { get; } = new("the branches", "Code: Read");

    public static ReadSubject RepositoryOnBranch { get; } = new("this repository", "Code: Read")
    {
        NotFound = "Azure DevOps cannot show this repository on this branch: the branch is gone, or you may not read the repository.",
    };

    public static ReadSubject FolderOnBranch { get; } = new("this folder", "Code: Read")
    {
        NotFound = "This folder is not on this branch, or the branch is gone.",
    };

    public static ReadSubject FileOnBranch { get; } = new("this file", "Code: Read")
    {
        NotFound = "This file is not on this branch, or the branch is gone.",
    };

    private const string BuildScope = "Build: Read";

    /// <summary>A 401 of these is told as a scope at once: a token made before the app had pipelines has none of them.</summary>
    public static ReadSubject Runs { get; } = new("the pipeline runs", BuildScope) { Unauthorized = Refused("the pipeline runs", BuildScope) };

    public static ReadSubject Run { get; } = new("this run", BuildScope) { Unauthorized = Refused("this run", BuildScope) };

    public static ReadSubject Stages { get; } = new("the run's stages", BuildScope) { Unauthorized = Refused("the run's stages", BuildScope) };

    public static ReadSubject Approvals { get; } = new("the approvals", BuildScope) { Unauthorized = Refused("the approvals", BuildScope) };

    public static ReadSubject Approval { get; } = new("this approval", BuildScope) { Unauthorized = Refused("this approval", BuildScope) };

    public static ReadSubject Log { get; } = new("this log", BuildScope)
    {
        Unauthorized = Refused("this log", BuildScope),
        NotFound = "Azure DevOps has no log here: it was removed with its run, or nothing was written.",
    };

    public static ReadSubject Tests { get; } = new("the test results", "Test Management: Read") { Unauthorized = Refused("the test results", "Test Management: Read") };

    public static ReadSubject Coverage { get; } = new("the code coverage", "Test Management: Read") { Unauthorized = Refused("the code coverage", "Test Management: Read") };

    /// <summary>What is deployed: the runs of the profile's pipelines.</summary>
    public static ReadSubject Deployments { get; } = new("the deployments", BuildScope) { Unauthorized = Refused("the deployments", BuildScope) };

    /// <summary>Which repository the deploy pipeline builds.</summary>
    public static ReadSubject DeployPipeline { get; } = new("the deploy pipeline", BuildScope) { Unauthorized = Refused("the deploy pipeline", BuildScope) };

    /// <summary>The branches of that repository, and their latest commits.</summary>
    public static ReadSubject DeployBranches { get; } = new("the branches", "Code: Read")
    {
        Unauthorized = Refused("the branches", "Code: Read"),
        NotFound = "Azure DevOps cannot show the branches: the repository that the deploy pipeline builds is gone or in another project, or you may not see it.",
    };

    private const string VersionScopes = "Code: Read and Work Items: Read";

    /// <summary>The team's sprints and the repository's version tags.</summary>
    public static ReadSubject Versions { get; } = new("the versions", VersionScopes)
    {
        Unauthorized = Refused("the versions", VersionScopes),
        NotFound = "Azure DevOps cannot show the versions: the repository or the team that the team profile names is gone, or you may not see it.",
    };

    public static ReadSubject VersionContents { get; } = new("what is in this version", VersionScopes)
    {
        Unauthorized = $"Azure DevOps refused to show what is in this version. The token may not read it (it needs {VersionScopes}), or it has expired. Tick it on the token in Azure DevOps, or paste a new token.",
    };

    public static ReadSubject Readme { get; } = new("the README", "Code: Read");
}

/// <summary>A failure in words for the person, with what they can do. Never an address, a server's text or a token.</summary>
public sealed record Trouble(TroubleKind Kind, string Text)
{
    /// <summary>When asked to wait: until when. The time Azure DevOps named, or a minute when it named none.</summary>
    public DateTimeOffset? TryAgainAt { get; init; }

    /// <summary>Nothing more is asked of Azure DevOps by itself: the token is refused, or the time to wait is not over.</summary>
    public bool StopsReading(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return Kind == TroubleKind.TokenRefused || TryAgainAt > time.GetUtcNow();
    }

    public static Trouble Of(Exception exception, ReadSubject subject, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(time);
        if (exception is not AdoApiException ado)
        {
            return new(TroubleKind.Other, $"Could not read {subject.What}. Try again in a moment.");
        }

        return ado.Kind switch
        {
            AdoErrorKind.Network => new(TroubleKind.NoNetwork, "No network."),
            AdoErrorKind.Unauthorized when subject.Unauthorized is { } words => new(TroubleKind.MissingScope, words),
            AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized => new(TroubleKind.TokenRefused,
                "Azure DevOps no longer accepts the token. It has expired or was revoked. Your settings are kept: only a new token is needed."),
            AdoErrorKind.Forbidden => new(TroubleKind.MissingScope,
                $"The token may not read {subject.What}. It needs {subject.Scope}: tick it on the token in Azure DevOps, or paste a new token. If it is ticked, you may not have access."),
            AdoErrorKind.NotFound => new(TroubleKind.CannotBeRead,
                subject.NotFound ?? $"Azure DevOps cannot show {subject.What}: it is gone, or you may not see it."),
            AdoErrorKind.OtherProject => new(TroubleKind.CannotBeRead, "It is in another project."),
            AdoErrorKind.RateLimited => Wait(ado.RetryAfter, time),
            AdoErrorKind.Server or AdoErrorKind.Unexpected when (int?)ado.StatusCode is >= 300 and < 400 => new(TroubleKind.Other,
                $"Azure DevOps sent the app on to another address. The app does not follow that, so {subject.What} could not be read."),
            AdoErrorKind.Server => new(TroubleKind.Other, $"Azure DevOps had a problem on its side, so {subject.What} could not be read. Try again in a moment."),
            AdoErrorKind.Unexpected => new(TroubleKind.Other, $"Azure DevOps gave an answer the app does not know, so {subject.What} could not be read."),
        };
    }

    private static Trouble Wait(TimeSpan? after, TimeProvider time)
    {
        const string Asked = "Azure DevOps asks the app to wait: many requests were sent from your account.";
        if (after is not { } wait || wait <= TimeSpan.Zero)
        {
            return new(TroubleKind.AskedToWait, $"{Asked} Try again in a minute.") { TryAgainAt = time.GetUtcNow() + TimeSpan.FromMinutes(1) };
        }

        var at = time.GetUtcNow() + wait;
        return new(TroubleKind.AskedToWait, $"{Asked} Try again after {Clock(at, time)}.") { TryAgainAt = at };
    }

    /// <summary><c>10:30</c> today, <c>yesterday 16:40</c>, else <c>12 Dec 16:40</c>: when a list was read.</summary>
    public static string Clock(DateTimeOffset at, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone);
        var days = (time.GetLocalNow().Date - local.Date).Days;
        var english = System.Globalization.CultureInfo.InvariantCulture;
        return days switch
        {
            0 => local.ToString("HH:mm", english),
            1 => local.ToString("'yesterday' HH:mm", english),
            _ => local.ToString("d MMM HH:mm", english),
        };
    }
}
