using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The window's part of the switch between projects: it fills the row of the pages that show one project at a time
/// (<see cref="PaneFocus.Projects"/>) and shows the page, or the start page when the project has no such page, for the one chosen.
/// </summary>
internal sealed class ProjectPages
{
    private readonly MainWindowViewModel _shell;
    private readonly FeatureRegistry _registry;

    public ProjectPages(MainWindowViewModel shell, FeatureRegistry registry)
    {
        _shell = shell;
        _registry = registry;
        shell.Panes.Projects.Chosen = Choose;
    }

    private AppServices Services => _shell.Services;

    /// <summary>The row says the projects as they are now, and which is shown.</summary>
    public void Update()
    {
        var projects = Services.Connection.Projects;
        var shown = Services.Shown.Connection;
        _shell.Panes.Projects.Show([.. projects.Select(p => p.Project)], projects.TakeWhile(p => !ReferenceEquals(p, shown)).Count());
    }

    /// <summary>The palette's command for each project, on a page with a row of them.</summary>
    public IEnumerable<PaletteCommand> Commands()
    {
        if (_shell.CurrentPage is not IPanePage { ProjectChoices: > 0 } page)
        {
            yield break;
        }

        var isOfOne = page.Projects is not null;
        if (!isOfOne)
        {
            yield return Command("all projects", 1);
        }

        foreach (var (i, project) in Services.Connection.Projects.Index())
        {
            var shown = isOfOne && ReferenceEquals(project, Services.Shown.Connection);
            yield return Command(project.Project, i + ProjectSwitch.FirstProject) with { Detail = shown ? "shown now" : null };
        }

        PaletteCommand Command(string name, int number) =>
            new($"Show {name}", () => page.ChooseProject(number)) { Shortcut = $"Alt+{number}", Keywords = "project switch", IconKey = "Icon.ChevronRight" };
    }

    /// <summary>Shows <paramref name="project"/> on the page shown, which is of one project at a time.</summary>
    /// <param name="project">One the app works with.</param>
    /// <param name="withoutRing">No key chose it: the row shows no focus ring.</param>
    public void Show(ActiveConnection project, bool withoutRing)
    {
        if (_shell.CurrentPageKey is not { } key || _registry.FindPage(key) is not { IsOfOneProject: true } page || !Services.Shown.Show(project))
        {
            return;
        }

        if (_registry.IsAvailable(page, project))
        {
            _shell.NavigateTo(key);
            _shell.Panes.FocusRows(withoutRing);
            return;
        }

        // The project has no such page: what it has starts with its start page, and the footer says why it is another.
        var why = page.WhyNotFor(project, Services.Settings.Current);
        _shell.NavigateTo(_registry.StartPage(project) ?? MainWindowViewModel.HomePage);
        if (_shell.CurrentPageKey == MainWindowViewModel.HomePage)
        {
            ShowOnHome(project);
        }

        _shell.Panes.Notice = why;
    }

    /// <summary>
    /// The page a click on a summary of <paramref name="feed"/> opens (<see cref="INavigator.ShowSummary"/>), for the
    /// project it is of; the first when it names none.
    /// </summary>
    public bool ShowSummary(NotificationFeed feed, Guid? project)
    {
        ArgumentNullException.ThrowIfNull(feed);
        var settings = Services.Settings.Current;
        var projects = Services.Connection.Projects;
        var of = project is null ? Services.Connection.Primary : projects.FirstOrDefault(p => p.ProjectId == project);
        if (of is null && projects.Count > 0)
        {
            _shell.Panes.Notice = "Cannot open the summary: its project is no longer one the app works with.";
            return false;
        }

        string? off = null;
        string? leftOut = null;
        foreach (var key in feed.OtherPages.Prepend(feed.SummaryPage))
        {
            if (_registry.FindPage(key) is not { } page || !page.AvailableFor(of))
            {
                continue;
            }

            var block = feed.HomeBlock is { } name ? page.BlockTurnedOff?.Invoke(settings, name) : null;
            if (_registry.IsAvailable(page, of) && block is null)
            {
                Open(key, of, narrowsHome: project is not null);
                return true;
            }

            leftOut ??= off is null && page.SwitchedOnIn(settings) && page.LeftOutIn(settings, of) ? page.LeftOutNotice : null;

            // Only the first page is named: the summary's own.
            off ??= _registry.IsAvailable(page, of) ? $"The {block} block of {page.Title}" : page.Title;
        }

        _shell.Panes.Notice = leftOut ?? $"{off ?? "The page"} is turned off. Settings › Pages turns it on.";
        return true;
    }

    private void Open(string key, ActiveConnection? project, bool narrowsHome)
    {
        if (project is null)
        {
            _shell.NavigateTo(key);
            return;
        }

        _shell.NavigateTo(key, project);
        if (narrowsHome && key == MainWindowViewModel.HomePage)
        {
            ShowOnHome(project);
        }
    }

    // Only the project on home, which is shown; nothing to do with one project.
    private void ShowOnHome(ActiveConnection project)
    {
        if (Services.Connection.Projects.Count > 1)
        {
            (_shell.CurrentPage as IPanePage)?.StartAction(MainWindowViewModel.HomeProjectAction + project.ProjectId);
        }
    }

    private void Choose(int number, bool withoutRing)
    {
        var projects = Services.Connection.Projects;
        if (number < ProjectSwitch.FirstProject)
        {
            var title = _shell.CurrentPageKey is { } key ? _registry.FindPage(key)?.Title : null;
            _shell.Panes.Notice = $"{title} shows one project at a time: Alt+{ProjectSwitch.FirstProject} to Alt+{projects.Count + 1} choose which.";
        }
        else if (number - ProjectSwitch.FirstProject < projects.Count)
        {
            Show(projects[number - ProjectSwitch.FirstProject], withoutRing);
        }
    }
}
