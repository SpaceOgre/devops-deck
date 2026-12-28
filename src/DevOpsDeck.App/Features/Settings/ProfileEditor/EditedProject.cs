using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// The one project whose profile Settings › Team profile shows and edits, held by its id and never as "the first" or "the
/// current one": reading, applying, exporting and the words all ask here. Also the tab's own row of projects, which chooses
/// it. It starts at the project the other pages show and follows that until the person chooses one here.
/// </summary>
internal sealed class EditedProject(AppServices services)
{
    // The connection its profile was last read with: its key, and the names it had.
    private ActiveConnection? _read;
    private bool _isChosen;

    /// <summary>The tab's row of projects; without a choice when there is one project.</summary>
    public ProjectSwitch Row { get; } = new();

    /// <summary>Which project it is; null without a connection.</summary>
    public ProjectKey? Key => _read?.Key;

    /// <summary>Its connection as it is now, or null when the app does not work with it (any more).</summary>
    public ActiveConnection? Now => _read is { } read ? services.Connection.Now(read) : null;

    /// <summary>The connection its profile was last read with, whose names a draft has.</summary>
    public ActiveConnection? Read => _read;

    /// <summary>Whether the app works with several, so that the words name this one.</summary>
    public bool IsOneOfSeveral => services.Connection.Projects.Count > 1;

    /// <summary>Whether it was the only one when its profile was read.</summary>
    public bool WasOnlyOne { get; private set; }

    /// <summary>The project to show while there is no draft to keep: the one chosen here, else the one the other pages show.</summary>
    public ActiveConnection? Wanted => (_isChosen ? Now : null) ?? services.Shown.Connection;

    /// <summary><c> of Tailspin Portal</c> with several projects, else empty.</summary>
    public string Of => Named(" of ");

    /// <summary><paramref name="before"/> and its name with several projects, else empty.</summary>
    public string Named(string before) => IsOneOfSeveral && _read is { } read ? before + read.Project : string.Empty;

    /// <summary>From now on it is <paramref name="project"/>.</summary>
    /// <param name="project">The project; null without a connection.</param>
    public void Use(ActiveConnection? project)
    {
        _isChosen &= project is not null && project.ProjectId == _read?.ProjectId;
        _read = project;
        CountProjects();
    }

    /// <summary>The person chose the project here: the tab stays with it, whatever the other pages show.</summary>
    public void Keep() => _isChosen = true;

    /// <summary>A project was added or removed: whether this one is the only one.</summary>
    public void CountProjects() => WasOnlyOne = services.Connection.Projects.Count == 1;

    /// <summary>
    /// The connection now of the project read before, also when its organisation is written in another way since; null when it is
    /// not one of the app's any more.
    /// </summary>
    public ActiveConnection? Again => _read is { } read
        ? services.Connection.Projects.FirstOrDefault(p => p.ProjectId == read.ProjectId && ConnectionService.IsSameOrganization(p.Organization, read.Organization))
        : null;

    /// <summary>The project of choice <paramref name="number"/> in the row, or null.</summary>
    public ActiveConnection? At(int number) =>
        number >= ProjectSwitch.FirstProject ? services.Connection.Projects.ElementAtOrDefault(number - ProjectSwitch.FirstProject) : null;

    /// <summary>Why another project cannot be shown while this one has changes that are not applied.</summary>
    public string Locked => $"Apply or discard your changes to {_read?.Project} first.";

    /// <summary>The row says the projects as they are, and which is shown; with changes that are not applied the others are greyed.</summary>
    public void ShowRow(bool isDirty)
    {
        var projects = services.Connection.Projects;
        var at = projects.TakeWhile(p => p.Key != Key).Count();
        Row.Show(
            [.. projects.Select(p => p.Project)],
            at + ProjectSwitch.FirstProject,
            hasAll: false,
            [.. projects.Select((_, i) => isDirty && i != at ? Locked : null)]);
    }
}
