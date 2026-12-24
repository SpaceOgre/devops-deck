using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Code;

/// <summary>A repository's branches, to choose from: one request, when the choice is opened.</summary>
public sealed class BranchesPage
{
    private readonly ActiveConnection _connection;
    private readonly RepositoriesPage _repositories;
    private readonly Guid _repository;

    internal BranchesPage(Guid repository, ActiveConnection connection, RepositoriesPage repositories)
    {
        _repository = repository;
        _connection = connection;
        _repositories = repositories;
        All = repositories.Stops.New<IReadOnlyList<string>>(ReadSubject.Branches);
        All.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>The branches' names, the default one first, then by name.</summary>
    public Load<IReadOnlyList<string>> All { get; }

    public string Filter { get; private set; } = string.Empty;

    public string? Default => _repositories.DefaultBranchOf(_repository);

    public Trouble? Trouble => All.Trouble ?? (All is { Value: null, IsReading: false } ? _repositories.Stops.Current : null);

    /// <summary>The branches that match the filter.</summary>
    public IReadOnlyList<string> Shown => [.. (All.Value ?? []).Where(b => b.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase))];

    /// <summary>What to say under them, or instead of them; null when there is nothing to add.</summary>
    public string? Words => All.Value is not { } all ? null
        : all.Count == 0 ? "This repository has no branches."
        : all.Count >= GitClient.RefsPageSize ? string.Create(CultureInfo.InvariantCulture,
            $"The repository has more branches than the {all.Count:N0} the app reads. The browser shows them all.")
        : Shown.Count == 0 ? "No branch matches the filter."
        : null;

    public void Show(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter != Filter)
        {
            Filter = filter;
            Changed?.Invoke();
        }
    }

    public Task OpenAsync() => All.IsReading || !All.IsDue || _repositories.Stops.Current is not null
        ? Task.CompletedTask
        : All.RunAsync(async ct =>
        {
            var read = await _connection.Git.ListBranchesAsync(_connection.Project, _repository.ToString("D", CultureInfo.InvariantCulture), cancellationToken: ct);
            return [.. read
                .Select(r => GitRefs.Branch(r.Name))
                .OfType<string>()
                .OrderBy(b => b == Default ? 0 : 1)
                .ThenBy(b => b, StringComparer.OrdinalIgnoreCase)];
        });

    public void Close() => All.Stop();
}
