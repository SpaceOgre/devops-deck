using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>
/// Home's one line on what is left out of the app for lack of access: which pages and blocks' data, Why (Settings ›
/// Pages) and a close that lasts until what is left out changes. What the user turned off is not named.
/// </summary>
public sealed partial class LeftOutLine : ObservableObject, IDisposable
{
    /// <summary>The page action that Why starts on Settings: its Pages tab.</summary>
    private const string PagesTabAction = "tab:pages";

    private readonly AppServices _services;
    private readonly FeatureRegistry _registry;
    private readonly INavigator _navigator;

    public LeftOutLine(AppServices services, FeatureRegistry registry, INavigator navigator)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        services.Settings.Changed += OnSettingsChanged;
        services.Connection.ProjectsChanged += OnProjectsChanged;
        Read(services.Settings.Current);
    }

    /// <summary><c>Pull requests, pipeline runs and approvals are left out: no access.</c>, or null: nothing is, or it was closed.</summary>
    [ObservableProperty]
    public partial string? Text { get; private set; }

    [RelayCommand]
    public void Why()
    {
        _navigator.NavigateTo(MainWindowViewModel.SettingsPage);
        _navigator.StartAction(PagesTabAction);
    }

    [RelayCommand]
    public void Close()
    {
        foreach (var (project, areas) in Areas(_services.Settings.Current))
        {
            _services.Access.CloseLine(project.Key, areas);
        }
    }

    public void Dispose()
    {
        _services.Settings.Changed -= OnSettingsChanged;
        _services.Connection.ProjectsChanged -= OnProjectsChanged;
    }

    private void OnProjectsChanged(object? sender, ActiveConnection? removed) => Read(_services.Settings.Current);

    private void OnSettingsChanged(object? sender, AppSettings settings) => Read(settings);

    private void Read(AppSettings settings)
    {
        var several = _services.Connection.Projects.Count > 1;
        List<string> lines = [];
        foreach (var (project, areas) in Areas(settings))
        {
            if (areas.Count > 0 && !AccessSettings.Of(settings, project.Key).IsLineClosedFor(areas))
            {
                var names = WordText.Join([.. areas.Select(a => a.Name)]);
                lines.Add(several ? $"In {project.Project}, {names} are left out: no access." : $"{WordText.Capital(names)} are left out: no access.");
            }
        }

        Text = lines.Count == 0 ? null : string.Join(' ', lines);
    }

    // The pages are the first project's; home's blocks are of each.
    private IEnumerable<(ActiveConnection Project, List<AccessArea> Areas)> Areas(AppSettings settings)
    {
        foreach (var project in _services.Connection.Projects)
        {
            var hidden = HomeBlocks.LeftOut(settings, project.Key).Where(b => project.IsFirst || project.Follow == ProjectFollow.Everything || b.Key != HomeBlocks.WorkItems).Select(b => b.Area)
                .Concat(project.IsFirst ? _registry.LeftOutAreas(project) : []).ToHashSet();
            yield return (project, [.. AccessArea.All.Where(hidden.Contains)]);
        }
    }
}
