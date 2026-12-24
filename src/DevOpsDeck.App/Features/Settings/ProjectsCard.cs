using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › Connection, Projects: the projects the app works with, the first one first, each with its team, its team profile
/// and how much of it is shown; adding one and removing one. Settings of this computer: nothing is changed in Azure DevOps.
/// </summary>
public sealed partial class ProjectsCard : ObservableObject, IDisposable
{
    private readonly AppServices _services;

    public ProjectsCard(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Read();
        services.Connection.ProjectsChanged += OnProjectsChanged;
    }

    /// <summary>A row per project; a row stays the same object while its project does, so the keyboard stays where it is.</summary>
    public ObservableCollection<ProjectRow> Rows { get; } = [];

    /// <summary>Whether there is a choice to make: with one project everything of it is shown.</summary>
    [ObservableProperty]
    public partial bool HasSeveral { get; private set; }

    /// <summary>What the two choices mean and what several projects do; null with one.</summary>
    public string? Note => HasSeveral
        ? "My work and the notifications cover all of them. The other pages show the first one."
        : null;

    public bool CanAdd => _services.Connection.Primary is not null && Rows.Count < ConnectionService.MaxProjects;

    /// <summary>Why no other can be added, or what adding does.</summary>
    public string AddTip => CanAdd
        ? "Another project of the organisation, shown on My work beside this one"
        : $"The app works with at most {ConnectionService.MaxProjects} projects. Remove one first";

    /// <summary>Opens "Add a project".</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    public Task AddAsync() => _services.ChangeProject.AskToAddAsync();

    /// <summary>The rows as the connection is now.</summary>
    public void Read()
    {
        var projects = _services.Connection.Projects;
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (projects.All(p => p.Key != Rows[i].Key))
            {
                Rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < projects.Count; i++)
        {
            var at = Rows.ToList().FindIndex(r => r.Key == projects[i].Key);
            if (at < 0)
            {
                Rows.Insert(i, new ProjectRow(projects[i].Key, _services));
            }
            else if (at != i)
            {
                Rows.Move(at, i);
            }

            Rows[i].Update(projects[i], projects.Count > 1);
        }

        HasSeveral = projects.Count > 1;
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(AddTip));
        AddCommand.NotifyCanExecuteChanged();
    }

    public void Dispose() => _services.Connection.ProjectsChanged -= OnProjectsChanged;

    private void OnProjectsChanged(object? sender, ActiveConnection? removed) => Read();
}

/// <summary>One project of <see cref="ProjectsCard"/>.</summary>
public sealed partial class ProjectRow(ProjectKey key, AppServices services) : ObservableObject
{
    public ProjectKey Key { get; } = key;

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; private set; } = string.Empty;

    /// <summary>The project the other pages show; it is changed, not removed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRemovable), nameof(WhatNeedsMeTip))]
    [NotifyCanExecuteChangedFor(nameof(ShowCommand), nameof(RemoveCommand), nameof(ChangeCommand))]
    public partial bool IsFirst { get; private set; }

    public bool IsRemovable => !IsFirst;

    [ObservableProperty]
    public partial bool HasChoice { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsEverything), nameof(ShowsWhatNeedsMe))]
    public partial ProjectFollow Follow { get; private set; }

    public bool ShowsEverything => Follow == ProjectFollow.Everything;

    public bool ShowsWhatNeedsMe => Follow == ProjectFollow.WhatNeedsMe;

    /// <summary>What the choice means, or why the first project does not have it.</summary>
    public string WhatNeedsMeTip => IsFirst
        ? "Your first project always shows everything: the other pages are of it"
        : FollowText.Of(ProjectFollow.WhatNeedsMe);

    public void Update(ActiveConnection project, bool hasChoice)
    {
        ArgumentNullException.ThrowIfNull(project);
        Name = project.Project;
        IsFirst = project.IsFirst;
        HasChoice = hasChoice;
        Follow = project.Follow;
        var profile = services.KeptProfile.NameOf(project);
        var needs = project.Follow == ProjectFollow.WhatNeedsMe ? ". Shows pull requests, approvals and runs that need you" : string.Empty;
        Description = $"Team: {project.Team}. {(profile is null ? "No profile" : profile.Length == 0 ? "With a profile" : $"Profile: {profile}")}{needs}";
    }

    [RelayCommand(CanExecute = nameof(CanShow))]
    public void Show(ProjectFollow follow) => services.Connection.SetFollow(Key, follow);

    /// <summary>Opens the dialog that changes the project, its team and what happens to its team profile.</summary>
    [RelayCommand(CanExecute = nameof(IsFirst))]
    public Task ChangeAsync() => services.ChangeProject.AskAsync();

    /// <summary>Asks, naming what goes, then stops working with the project.</summary>
    [RelayCommand(CanExecute = nameof(IsRemovable))]
    public Task RemoveAsync() =>
        services.Connection.Projects.FirstOrDefault(p => p.Key == Key) is { } project ? services.LinkedProjects.RemoveAfterAskingAsync(project) : Task.CompletedTask;

    private bool CanShow(ProjectFollow follow) => IsRemovable || follow == ProjectFollow.Everything;
}
