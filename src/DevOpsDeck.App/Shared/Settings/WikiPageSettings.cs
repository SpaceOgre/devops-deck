namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// The Wiki page's own choices, saved per user in <c>settings.json</c> as <c>wiki</c>: the wiki it shows in each project, and how
/// every wiki page is laid out, one choice for all pages and projects.
/// </summary>
/// <param name="Chosen">The wiki chosen per project; null or absent: the project's first.</param>
/// <param name="FullWidth">A page takes the whole pane, not the readable width.</param>
/// <param name="HideOutline">"On this page" is left out.</param>
public sealed record WikiPageSettings(IReadOnlyList<ChosenWikiSetting>? Chosen = null, bool FullWidth = false, bool HideOutline = false)
{
    public static WikiPageSettings Default { get; } = new();

    /// <summary>The wiki chosen in <paramref name="project"/> (<see cref="Connection.ProjectKey"/>), or null.</summary>
    public string? ChosenIn(string project) =>
        Valid().FirstOrDefault(c => string.Equals(c.Project, project, StringComparison.OrdinalIgnoreCase))?.Wiki;

    /// <summary>These settings with <paramref name="wiki"/> chosen in <paramref name="project"/>.</summary>
    public WikiPageSettings WithChosen(string project, string wiki) =>
        this with { Chosen = [.. Valid().Where(c => !string.Equals(c.Project, project, StringComparison.OrdinalIgnoreCase)), new ChosenWikiSetting(project, wiki)] };

    /// <summary>These settings without the choices of <paramref name="organisation"/>'s projects, or null when nothing is left (Disconnect).</summary>
    public WikiPageSettings? Without(string organisation) =>
        Keep(c => !c.Project.StartsWith(organisation + "|", StringComparison.OrdinalIgnoreCase));

    /// <summary>These settings without the choice of <paramref name="project"/>, or null when nothing is left (it is removed).</summary>
    public WikiPageSettings? Without(Connection.ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Keep(c => !string.Equals(c.Project, project.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    private WikiPageSettings? Keep(Func<ChosenWikiSetting, bool> keeps) =>
        Valid().Where(keeps).ToList() is { Count: > 0 } kept ? this with { Chosen = kept }
        : FullWidth || HideOutline ? this with { Chosen = null }
        : null;

    // The file may say anything.
    private IEnumerable<ChosenWikiSetting> Valid() =>
        (Chosen ?? []).Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Project) && !string.IsNullOrWhiteSpace(c.Wiki));
}

/// <summary>The wiki the Wiki page shows in a project of an organisation.</summary>
/// <param name="Project">The organisation's address and the project's id (<see cref="Connection.ProjectKey"/>).</param>
/// <param name="Wiki">The wiki's id and its branch.</param>
public sealed record ChosenWikiSetting(string Project, string Wiki);
