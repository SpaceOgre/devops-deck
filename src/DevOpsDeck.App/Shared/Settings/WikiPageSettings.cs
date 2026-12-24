namespace DevOpsDeck.App.Shared.Settings;

/// <summary>The Wiki page's own choice, saved per user in <c>settings.json</c> as <c>wiki</c>: the wiki it shows in each project.</summary>
/// <param name="Chosen">The wiki chosen per project; null or absent: the project's first.</param>
public sealed record WikiPageSettings(IReadOnlyList<ChosenWikiSetting>? Chosen = null)
{
    public static WikiPageSettings Default { get; } = new();

    /// <summary>The wiki chosen in <paramref name="project"/> (<see cref="Connection.ProjectKey"/>), or null.</summary>
    public string? ChosenIn(string project) =>
        Valid().FirstOrDefault(c => string.Equals(c.Project, project, StringComparison.OrdinalIgnoreCase))?.Wiki;

    /// <summary>These settings with <paramref name="wiki"/> chosen in <paramref name="project"/>.</summary>
    public WikiPageSettings WithChosen(string project, string wiki) =>
        this with { Chosen = [.. Valid().Where(c => !string.Equals(c.Project, project, StringComparison.OrdinalIgnoreCase)), new ChosenWikiSetting(project, wiki)] };

    // The file may say anything.
    private IEnumerable<ChosenWikiSetting> Valid() =>
        (Chosen ?? []).Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Project) && !string.IsNullOrWhiteSpace(c.Wiki));
}

/// <summary>The wiki the Wiki page shows in a project of an organisation.</summary>
/// <param name="Project">The organisation's address and the project's id (<see cref="Connection.ProjectKey"/>).</param>
/// <param name="Wiki">The wiki's id and its branch.</param>
public sealed record ChosenWikiSetting(string Project, string Wiki);
