namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// The Merge queue page's own choices, saved per user in <c>settings.json</c> as <c>mergeQueue</c> (never in a profile):
/// a team's profile says whether it has a merge queue, the user says whether they want its page and which queue it shows.
/// </summary>
/// <param name="ShowPage">
/// Whether the page shows when the connection's profile has a merge queue (its switch in Settings › Pages); on unless
/// turned off. Off: no rail entry, no palette entry, no <c>--view</c>, and nothing read for it.
/// </param>
/// <param name="Chosen">The queue the page shows, per project (<see cref="ChosenMergeQueueSetting"/>); null or absent: all queues.</param>
public sealed record MergeQueuePageSettings(bool ShowPage = true, IReadOnlyList<ChosenMergeQueueSetting>? Chosen = null)
{
    public static MergeQueuePageSettings Default { get; } = new();

    /// <summary>
    /// The queue chosen in <paramref name="project"/> (<see cref="Connection.ProjectKey"/>), or null: all queues. An entry
    /// that is null or lacks its project, repository or branch (a hand-edited file) is ignored.
    /// </summary>
    public ChosenMergeQueueSetting? ChosenIn(string project) =>
        Valid().FirstOrDefault(c => string.Equals(c.Project, project, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// These settings with <paramref name="repository"/> → <paramref name="branch"/> chosen in <paramref name="project"/>;
    /// a null repository chooses all queues (the project's entry goes).
    /// </summary>
    public MergeQueuePageSettings WithChosen(string project, string? repository, string? branch)
    {
        ArgumentNullException.ThrowIfNull(project);
        var others = Valid().Where(c => !string.Equals(c.Project, project, StringComparison.OrdinalIgnoreCase));
        var all = repository is null || branch is null ? others.ToList() : [.. others, new ChosenMergeQueueSetting(project, repository, branch)];
        return this with { Chosen = all.Count == 0 ? null : all };
    }

    // The entries that name a project, a repository and a branch (the file may say anything).
    private IEnumerable<ChosenMergeQueueSetting> Valid() =>
        (Chosen ?? []).Where(c => c is not null
            && !string.IsNullOrWhiteSpace(c.Project)
            && !string.IsNullOrWhiteSpace(c.Repository)
            && !string.IsNullOrWhiteSpace(c.Branch));
}

/// <summary>The one queue the Merge queue page shows in a project of an organisation.</summary>
/// <param name="Project">The organisation's address and the project's id (<see cref="Connection.ProjectKey"/>).</param>
/// <param name="Repository">The repository's name.</param>
/// <param name="Branch">The target branch, without <c>refs/heads/</c> (as the rows show it).</param>
public sealed record ChosenMergeQueueSetting(string Project, string Repository, string Branch);
