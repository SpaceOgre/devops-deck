using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>The app's window over several projects with the same numbers and the same profile (<see cref="ProjectCopies"/>).</summary>
internal sealed class CopiedProjects : IDisposable
{
    private readonly DefaultFixtures _fixtures = new();
    private readonly ProjectCopies _transport;
    private readonly Lazy<MainWindowViewModel> _shell;

    /// <param name="count">How many projects, the first among them.</param>
    /// <param name="settings">Changes the settings the app starts with.</param>
    public CopiedProjects(int count = 2, Func<AppSettings, AppSettings>? settings = null)
    {
        _transport = new ProjectCopies(_fixtures.Capture, _fixtures.Connection);
        Test = TestServices.Over(_transport);
        var first = _fixtures.Connection;
        var saved = new AppSettings(Connection: SavedConnection.Create(
            first.Organization.BaseUri.AbsoluteUri, first.Project, first.ProjectId, first.Team, first.TeamId, "Alex Example", DefaultFixtures.Me, first.Profile) with
        {
            MoreProjects = count == 1 ? null : [.. Enumerable.Range(2, count - 1).Select(Saved)],
        });
        Test.Services.Settings.Save(settings?.Invoke(saved) ?? saved);
        Test.Secrets.Write(ConnectionService.SecretKey(first.Organization), FixtureMode.Token);
        if (!Test.Services.Connection.LoadSaved())
        {
            throw new InvalidOperationException(Test.Services.Connection.Error);
        }

        _shell = new Lazy<MainWindowViewModel>(() =>
        {
            var builder = new ShellBuilder();
            DevOpsDeck.App.Shell.Features.RegisterAll(builder);
            return new MainWindowViewModel(builder.Registry, Test.Services);
        });
    }

    public TestServices Test { get; }

    /// <summary>The window's view model, made when it is first asked for: a window test makes its own.</summary>
    public MainWindowViewModel Shell => _shell.Value;

    public IReadOnlyList<ActiveConnection> Projects => Test.Services.Connection.Projects;

    public IPanePage Page => (IPanePage)Shell.CurrentPage!;

    /// <summary>Every request that is not a read, so far.</summary>
    public IReadOnlyList<CopiedRequest> Writes =>
        [.. _transport.Sent.Where(s => s.Method != "GET" && !IsRead(s.Uri))];

    public IReadOnlyList<CopiedRequest> Sent => _transport.Sent;

    /// <summary>See <see cref="ProjectCopies.Hold"/>.</summary>
    public Func<int, string, Task?>? Hold
    {
        get => _transport.Hold;
        set => _transport.Hold = value;
    }

    /// <summary>See <see cref="ProjectCopies.Status"/>.</summary>
    public Func<int, string, System.Net.HttpStatusCode?>? Status
    {
        get => _transport.Status;
        set => _transport.Status = value;
    }

    /// <summary>Project <paramref name="number"/> (from 2) as the settings keep it.</summary>
    public SavedProject Saved(int number)
    {
        var first = _fixtures.Connection;
        return SavedProject.Create(ProjectCopies.Name(number), ProjectCopies.Id(number), first.Team, first.TeamId, ProjectFollow.Everything, first.Profile);
    }

    /// <summary>The project the row of the page shown marks: also My work's.</summary>
    public string? Marked => MarkedIn(Shell);

    /// <summary>The same in a window of a test's own.</summary>
    public static string? MarkedIn(MainWindowViewModel shell) => shell.CurrentPage switch
    {
        MyWorkViewModel home => home.Choices.FirstOrDefault(c => c.IsSelected)?.Name,
        IPanePage page => page.Projects?.Choices.FirstOrDefault(c => c.IsSelected)?.Name,
        _ => null,
    };

    /// <summary>Shows <paramref name="page"/> for project <paramref name="number"/> (1 for the first), loaded.</summary>
    public async Task OpenAsync(string page, int number = 1)
    {
        _transport.Unnamed = number;
        Shell.NavigateTo(page, Projects[number - 1]);
        if (Shell.CurrentPage is MyWorkViewModel home)
        {
            home.Choose(number + 1);
        }

        await SettleAsync();
    }

    public async Task SettleAsync()
    {
        await Task.Yield();
        await Test.Sync.WhenSettledAsync();
        await Shell.WhenIdleAsync();
    }

    public void Dispose()
    {
        Hold = null;
        Test.Dispose();
        _transport.Dispose();
        _fixtures.Dispose();
    }

    // Reads that Azure DevOps takes as a POST.
    private static bool IsRead(string uri) =>
        uri.Contains("/wiql", StringComparison.Ordinal) || uri.Contains("workitemsbatch", StringComparison.Ordinal) || uri.Contains("commitsbatch", StringComparison.Ordinal)
        || uri.Contains("/artifacturiquery", StringComparison.Ordinal) || uri.Contains("/pullrequestquery", StringComparison.Ordinal) || uri.Contains("/pipelinePermissions", StringComparison.OrdinalIgnoreCase);
}
