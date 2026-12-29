namespace DevOpsDeck.App.Features.Deployments;

/// <summary>A branch the Deploy dialog can offer, as it was when it was read.</summary>
/// <param name="Name">Its short name (<c>feature/export-retry</c>): text from Azure DevOps, shown as it is.</param>
/// <param name="Commit">Its latest commit then (40 hex digits): what is deployed.</param>
/// <param name="IsCommitRead">Whether the commit itself was read (its title, author and time); false: only its id is known.</param>
/// <param name="Title">The commit message's first line, or null when it was not in the answer.</param>
/// <param name="Author">Who wrote it, by name.</param>
/// <param name="At">When it was committed.</param>
public sealed record DeployBranch(
    string Name,
    string Commit,
    bool IsCommitRead = false,
    string? Title = null,
    string? Author = null,
    DateTimeOffset? At = null)
{
    /// <summary>The commit as the app writes it: <c>3f9c2ab</c>.</summary>
    public string ShortCommit => ShortId(Commit);

    /// <summary>The branch with its commit: <c>main @ 3f9c2ab</c>, as a branch run is labelled everywhere.</summary>
    public string Label => $"{Name} @ {ShortCommit}";

    /// <summary>A commit's first seven digits.</summary>
    public static string ShortId(string commit) =>
        commit is { Length: > DeploymentRules.ShortCommitLength } ? commit[..DeploymentRules.ShortCommitLength] : commit;
}
