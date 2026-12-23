using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A work item's git links, as its details read listed them, before any pull request is read.</summary>
/// <param name="Artifacts">The pull request and commit links, each once, in the order the item lists them.</param>
/// <param name="Unreadable">How many git links are neither a pull request nor a commit this app reads (a branch link, a malformed one).</param>
public sealed record WorkItemGitLinks(IReadOnlyList<GitArtifact> Artifacts, int Unreadable)
{
    public static WorkItemGitLinks None { get; } = new([], 0);

    public bool Any => Artifacts.Count > 0 || Unreadable > 0;

    /// <summary>The git links of <paramref name="relations"/>: artifact links whose address starts <c>vstfs:///Git/</c> (any case).</summary>
    public static WorkItemGitLinks Of(IEnumerable<WorkItemRelation>? relations)
    {
        var artifacts = new List<GitArtifact>();
        var unreadable = 0;
        foreach (var relation in relations ?? [])
        {
            if (!relation.IsArtifactLink || relation.Url is not { } url || !url.StartsWith("vstfs:///Git/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (ArtifactUris.TryParse(url, out var artifact) && artifact is not null)
            {
                if (!artifacts.Contains(artifact))
                {
                    artifacts.Add(artifact);
                }
            }
            else
            {
                unreadable++;
            }
        }

        return new WorkItemGitLinks(artifacts, unreadable);
    }
}
