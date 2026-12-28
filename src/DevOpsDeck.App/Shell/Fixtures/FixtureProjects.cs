using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>What another fixture folder's project adds to a set of the same organisation. The phone's fixtures use it too.</summary>
public static class FixtureProjects
{
    /// <summary>
    /// Only what is the project's own of its folder's answers: its addresses, those of the organisation that name it, and reads of its work
    /// items. They come before the set's: of two that match a request as well, the first is taken.
    /// </summary>
    /// <param name="from">The folder, with its whole path.</param>
    /// <param name="more">What the set says of it.</param>
    /// <param name="project">Its connection.</param>
    /// <param name="responses">Its answers.</param>
    public static IEnumerable<FixtureResponse> AnswersOf(string from, FixtureProject more, FixtureConnection project, IReadOnlyList<FixtureResponse>? responses)
    {
        ArgumentNullException.ThrowIfNull(more);
        ArgumentNullException.ThrowIfNull(project);
        return (responses ?? [])
            .SelectMany(r => r.Path == WorkItemsClient.BatchPath
                ? (more.WorkItems ?? []).Select(start => r with { Body = [.. r.Body ?? [], $"\"ids\":[{start}"] })
                : IsOf(project, r.Path) ? [r] : [])
            .Select(r => r with { File = Path.Combine(from, r.File) });
    }

    private static bool IsOf(FixtureConnection project, string path) =>
        path.StartsWith(project.Project + "/", StringComparison.OrdinalIgnoreCase) || path.Contains(project.ProjectId.ToString("D"), StringComparison.OrdinalIgnoreCase);
}
