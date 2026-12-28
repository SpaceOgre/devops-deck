using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// Adding a project beside the first and removing it, for Settings › Connection, the palette, and "Add this project": what the notice offers after a link to an item of another project of the organisation, which the app
/// does not work with, opened in the browser. Such an item is never read here with another project's rules; once its project
/// is added it opens beside. Local settings only: the projects and the project's teams are read, nothing is changed in Azure DevOps.
/// </summary>
public sealed class AddLinkedProject(ConnectionService connection, ActionPipeline actions, IReadOnlyList<IUnsentDraft>? drafts = null, KeptProfile? kept = null)
{
    /// <summary>The button's text.</summary>
    public const string Label = "Add this project";

    private readonly ConnectionService _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly ActionPipeline _actions = actions ?? throw new ArgumentNullException(nameof(actions));

    private readonly IReadOnlyList<IUnsentDraft> _drafts = drafts ?? [];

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
            ItemAddressKind.Commit or ItemAddressKind.Pipeline or ItemAddressKind.WikiPage or ItemAddressKind.Page => null,
        };
        if (what is null)
        {
            return null;
        }

        // An address may name its project by id, which says nothing to a person.
        var where = Quoted(project) ?? $"another project of {primary.Organization.Name}";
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
        _actions.Pages.Doing = $"Adding {Quoted(named) ?? "the project"}…";
        try
        {
            await AddAsync(organization, named);
        }
        finally
        {
            _actions.Pages.Doing = null;
        }
    }

    private async Task AddAsync(AdoOrganization organization, string named)
    {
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

            if (_connection.Projects.FirstOrDefault(p => p.ProjectId == project.Id) is { } there)
            {
                // Its links are not found by the name the app has for it: said, as the link still opens in the browser.
                if (!string.Equals(there.Project, project.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Fail($"{project.Name} is your project {there.Project}, renamed in Azure DevOps since. To use its new name here, "
                        + (there.IsFirst ? "connect to it again in Settings." : "remove it in Settings › Connection, then add it again."));
                }
                else if (_actions.LastResult is null)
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
        if (ReferenceEquals(current, _connection.Primary))
        {
            Add(project, team, ProjectFollow.WhatNeedsMe);
        }
        else
        {
            Fail($"{project.Name} was not added: your projects changed meanwhile.");
        }
    }

    /// <summary>Works with <paramref name="project"/> too, and says so with Undo; or says why it was not added. Whether it was.</summary>
    public bool Add(ConnectOption project, ConnectOption team, ProjectFollow follow)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(team);
        ActiveConnection? added;
        try
        {
            added = _connection.AddProject(SavedProject.Create(project.Name, project.Id, team.Name, team.Id, follow, null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail($"{project.Name} was not added: the settings could not be saved.");
            return false;
        }

        if (added is null)
        {
            Fail($"{project.Name} was not added: your projects changed meanwhile.");
            return false;
        }

        Report(added.Project, () => _actions.ReportLocal(
            $"Added {added.Project}, with the team {added.Team}. My work shows it, and a link to one of its items opens here. Change or remove it in Settings › Connection.",
            () => Running = RemoveAsync(added)));
        return true;
    }

    private async Task RemoveAsync(ActiveConnection added)
    {
        if (FirstNow(added) is { } first)
        {
            Fail(first);
            return;
        }

        if (UnsentIn(added).Count > 0 || kept?.HasUnappliedOf(added.Key) == true)
        {
            // Something was typed in it since: it asks, as any other way to remove it does.
            await RemoveAfterAskingAsync(added);
            return;
        }

        if (await ProblemOfRemovingAsync(added) is { } problem)
        {
            Fail(problem);
            return;
        }

        Report(added.Project, () => _actions.ReportSuccess($"{added.Project} is no longer one of your projects here."));
    }

    // What could not be done, in a sentence, or null.
    private async Task<string?> ProblemOfRemovingAsync(ActiveConnection added)
    {
        if (FirstNow(added) is { } first)
        {
            return first;
        }

        try
        {
            var unsent = UnsentIn(added);
            var problem = await _connection.RemoveProjectAsync(added.Key);
            foreach (var draft in unsent)
            {
                draft.DiscardIn(added.Organization.BaseUri, added.ProjectId);
            }

            return problem;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{added.Project} was not removed: the settings could not be saved.";
        }
    }

    // It changed places with the first project since: that one is not removed this way.
    private string? FirstNow(ActiveConnection added) => _connection.Primary?.Key == added.Key
        ? $"{added.Project} was not removed: it is your first project now. Settings › Connection changes which one is." : null;

    private List<IUnsentDraft> UnsentIn(ActiveConnection project) =>
        [.. _drafts.Where(d => d.UnsentIn(project.Organization.BaseUri, project.ProjectId) is not null)];

    /// <summary>The projects that can be removed: all but the first, which Disconnect or another connection ends.</summary>
    public IEnumerable<ActiveConnection> Removable => _connection.Projects.Where(p => !p.IsFirst);

    /// <summary>The palette's command for <paramref name="added"/>.</summary>
    public static string RemoveTitle(ActiveConnection added) => $"Remove {added?.Project} from this app";

    /// <summary>
    /// Asks, then stops working with <paramref name="added"/> (<see cref="ConnectionService.RemoveProjectAsync"/>). It goes
    /// through the pipeline, so no form of the project (Run new, Edit of a work item) can be open meanwhile.
    /// </summary>
    public Task RemoveAfterAskingAsync(ActiveConnection added)
    {
        ArgumentNullException.ThrowIfNull(added);
        var profile = added.Profile == ConnectionProfile.None ? string.Empty : ", its team profile";
        var unapplied = kept?.HasUnappliedOf(added.Key) == true ? $"{WordText.Capital(kept.UnappliedInWords!)} go too. " : string.Empty;
        var typed = string.Concat(UnsentIn(added).Select(d => $"What you typed goes too: {d.UnsentIn(added.Organization.BaseUri, added.ProjectId)}. "));
        return _actions.RunAsync(ActionRequest.ForLocalChoice(
            $"Remove {added.Project} from this app?",
            $"Its open tabs close, and what the app keeps of it is deleted from this computer: its stored lists{profile} and which of its runs you hid. "
                + unapplied + typed + "Your draft comments stay. Nothing changes in Azure DevOps, and a link to one of its items lets you add it again.",
            $"{added.Organization.Name} · {added.Project} · {added.Team}",
            "Remove",
            async _ =>
            {
                if (await ProblemOfRemovingAsync(added) is { } problem)
                {
                    throw new ActionFailedException(problem);
                }
            },
            "Removing…",
            $"{added.Project} is no longer one of your projects here.") with
        {
            Name = "remove-project",
            IsDestructive = true,
            StartsOnCancel = true,
        });
    }

    /// <summary>
    /// A project's name as an address has it, which anyone can write: one line in quotes, without what hides or turns text,
    /// at most as long as a name can be. Null for an id, or when nothing is left of it.
    /// </summary>
    internal static string? Quoted(string project)
    {
        const int longest = 64;
        if (Guid.TryParse(project, out _))
        {
            return null;
        }

        var name = new StringBuilder();
        foreach (var rune in project.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                _ = name.Length > 0 && name[^1] != ' ' ? name.Append(' ') : name;
            }
            else if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation || rune.Value is '"' or '„')
            {
                name.Append('\'');
            }
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
            {
                name.Append(rune);
            }

            if (name.Length > longest)
            {
                name.Length -= rune.Utf16SequenceLength;
                return $"“{name.ToString().TrimEnd()}…”";
            }
        }

        return name.ToString().TrimEnd() is { Length: > 0 } shown ? $"“{shown}”" : null;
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
