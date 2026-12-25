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
        SayKeys();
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

    /// <summary>
    /// Makes the project shown one that has the page <paramref name="key"/>: the rail has the pages of every project. False when none has it.
    /// </summary>
    public bool Bring(string key)
    {
        if (_registry.FindPage(key) is not { } page)
        {
            return false;
        }

        var project = _registry.ProjectWith(page, Services.Shown.Connection, Services.Connection.Projects);
        if (project is not null && !ReferenceEquals(project, Services.Shown.Connection))
        {
            Services.Shown.Show(project);
        }

        return _registry.IsAvailable(page, project);
    }

    /// <summary>
    /// Shows <paramref name="page"/> for <paramref name="project"/>. When the project has no such page, its start page, and the
    /// footer says why: never the page of another project, which what is done next would be done to.
    /// </summary>
    /// <param name="page">A page of one project at a time.</param>
    /// <param name="project">The project; nothing happens for one the app does not work with.</param>
    /// <param name="takesFocus">The page takes the keyboard also from the side pane.</param>
    public void Show(PageDefinition page, ActiveConnection project, bool takesFocus = false)
    {
        if (!Services.Shown.Show(project))
        {
            return;
        }

        if (_registry.IsAvailable(page, project))
        {
            _shell.ShowPage(page.Key, takesFocus);
            return;
        }

        _shell.ShowPage(_registry.StartPage(project) ?? MainWindowViewModel.HomePage, takesFocus);
        if (Services.Connection.Projects.Count > 1)
        {
            _shell.Panes.Notice = page.WhyNotFor(project, Services.Settings.Current);
        }
    }

    /// <summary>The page to start on: <paramref name="requested"/> when a project has it, else the start page of the one shown.</summary>
    public string StartOn(string? requested) =>
        requested is not null && Bring(requested) ? requested : _registry.StartPage(Services.Shown.Connection) ?? MainWindowViewModel.HomePage;

    /// <summary>The app started on <paramref name="key"/>, which is not the page <paramref name="requested"/>: when "Start on" names a page the project shown does not have, the footer says why.</summary>
    public void SayWhyNotStart(string? requested, string key)
    {
        var settings = Services.Settings.Current;
        if (key != requested && Services.Connection.Projects.Count > 1 && Services.Shown.Connection is { } shown
            && _registry.FindPage(settings.PageOptions.Start ?? MainWindowViewModel.HomePage) is { } chosen
            && chosen.Key != key && !_registry.IsAvailable(chosen, shown))
        {
            _shell.Panes.Notice = chosen.WhyNotFor(shown, settings);
        }
    }

    /// <summary>The footer names the keys of the row of the page shown.</summary>
    public void SayKeys()
    {
        var count = Services.Connection.Projects.Count;
        _shell.Panes.ProjectKeys = count < 2 || _shell.CurrentPage is not IPanePage page ? null
            : page.Projects is not null ? new ProjectKeys(ProjectSwitch.FirstProject, count + 1)
            : _shell.CurrentPageKey == MainWindowViewModel.HomePage ? new ProjectKeys(1, count + 1)
            : null;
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
            if (_shell.CurrentPageKey is { } key && _registry.FindPage(key) is { IsOfOneProject: true } page)
            {
                Show(page, projects[number - ProjectSwitch.FirstProject], takesFocus: true);
                if (_shell.CurrentPageKey == page.Key)
                {
                    _shell.Panes.FocusRows(withoutRing);
                }
            }
        }
    }
}
