using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// "Add this project": what the notice offers after a link to an item of another project of the organisation, which the app
/// does not work with, opened in the browser. Such an item is never read here with another project's rules; once its project
/// is added it opens beside. Local settings only: the projects and the project's teams are read, nothing is changed in Azure DevOps.
/// </summary>
public sealed class AddLinkedProject(ConnectionService connection, ActionPipeline actions)
{
    /// <summary>The button's text.</summary>
    public const string Label = "Add this project";

    private readonly ConnectionService _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly ActionPipeline _actions = actions ?? throw new ArgumentNullException(nameof(actions));

    /// <summary>The last adding or its Undo, for tests to wait on.</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// What the notice adds for <paramref name="page"/>: only for a work item, pull request or run, which the app could show,
    /// whose address names a project of the organisation that is not one of the app's. Decided from the address alone.
    /// </summary>
    public PageOffer? Of(Uri page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_connection.Primary is not { } primary
            || ItemAddresses.Parse(primary, page) is not ({ Scope: ItemAddressScope.OtherProject, Project: { } project, Id: { } id } address, _))
        {
            return null;
        }

        string? what = address.Kind switch
        {
            ItemAddressKind.WorkItem => $"#{id}",
            ItemAddressKind.PullRequest => $"!{id}",
            ItemAddressKind.PipelineRun => $"run {id}",
            _ => null,
        };
        if (what is null)
        {
            return null;
        }

        // An address may name its project by id, which says nothing to a person.
        var where = Guid.TryParse(project, out _) ? $"another project of {primary.Organization.Name}" : project;
        return new PageOffer(
            what,
            $"It is in {where}, which the app does not work with.",
            _connection.Projects.Count < ConnectionService.MaxProjects ? new ActionFollowUp(Label, () => Running = AddAsync(Running, primary.Organization, project)) : null);
    }

    // One at a time: the button pressed again while the projects are read finds the project added. The notice outlives a change
    // of connection, so the link's organisation is asked for again: another one may have a project of the same name.
    private async Task AddAsync(Task before, AdoOrganization organization, string named)
    {
        await before;
        if (_connection.Primary is not { } current || !ConnectionService.IsSameOrganization(current.Organization, organization))
        {
            Fail($"The project was not added: the app is not connected to {organization.Name} any more.");
            return;
        }

        ConnectOption? project;
        ConnectOption? team;
        try
        {
            var projects = await ConnectionSwitcher.ListProjectsAsync(current.Core);
            project = Guid.TryParse(named, out var id) ? projects.FirstOrDefault(p => p.Id == id) : ConnectionSwitcher.Find(projects, named);
            if (project is null)
            {
                Fail($"The project was not added: it was not found in {current.Organization.Name}, or the token cannot see it.");
                return;
            }

            if (_connection.Projects.Any(p => p.ProjectId == project.Id))
            {
                if (_actions.LastResult is null)
                {
                    _actions.ReportSuccess($"{project.Name} is one of your projects here already.");
                }

                return;
            }

            team = ConnectionSwitcher.DefaultTeam(await ConnectionSwitcher.ListTeamsAsync(current.Core, project.Id), project.Name);
        }
        catch (AdoApiException ex)
        {
            Fail($"The project was not added. {ConnectionErrors.Describe(ex)}");
            return;
        }

        if (team is null)
        {
            Fail($"{project.Name} was not added: it has no team the token can see.");
            return;
        }

        // The lighter way to follow it: a link to one item says nothing of wanting its sprints and deployments.
        ActiveConnection? added;
        try
        {
            added = ReferenceEquals(current, _connection.Primary)
                ? _connection.AddProject(SavedProject.Create(project.Name, project.Id, team.Name, team.Id, ProjectFollow.WhatNeedsMe, null))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail($"{project.Name} was not added: the settings could not be saved.");
            return;
        }

        if (added is null)
        {
            Fail($"{project.Name} was not added: your projects changed meanwhile.");
            return;
        }

        Report(added.Project, () => _actions.ReportLocal(
            $"Added {added.Project}, with the team {added.Team}. Links to its items open here now, and its notifications come too.",
            () => Running = RemoveAsync(added)));
    }

    private async Task RemoveAsync(ActiveConnection added)
    {
        string? problem;
        try
        {
            problem = await _connection.RemoveProjectAsync(added.Key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = $"{added.Project} was not removed: the settings could not be saved.";
        }

        if (problem is not null)
        {
            Fail(problem);
            return;
        }

        Report(added.Project, () => _actions.ReportSuccess($"{added.Project} is no longer one of your projects here."));
    }

    private void Fail(string message) => Report(string.Empty, () => _actions.ReportFailure(message));

    // It is said seconds after the button was pressed: the Undo of what was done meanwhile stays.
    private void Report(string project, Action report)
    {
        List<ActionFollowUp> earlier = [.. _actions.PendingUndos.Where(u => u.Kept is null)];
        report();
        if (earlier.Count > 0)
        {
            _actions.KeepUndos(earlier, $"Undo adding {project}");
        }
    }
}
