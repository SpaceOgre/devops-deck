using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>The repository a tag is created in: typed or picked from the project's, which are read once for the whole app.</summary>
public sealed partial class TagRepositoryField : ObservableObject, IDisposable
{
    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly Guid? _start;
    private readonly SelectionLoad _list = new();
    private readonly SelectionLoad _pause = new();
    private IReadOnlyList<GitRepositoryRef>? _all;

    /// <param name="connection">The project's connection.</param>
    /// <param name="start">The repository it starts on, or null for the project's only one, or none.</param>
    /// <param name="time">The clock.</param>
    /// <param name="changed">Told when what is named changed.</param>
    public TagRepositoryField(ActiveConnection connection, Guid? start, TimeProvider time, Action changed)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _start = start;
        _list.PropertyChanged += (_, _) => Changed();
        _pause.PropertyChanged += (_, _) => Changed();
    }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDropDownOpen { get; set; }

    public ObservableCollection<PickOption> Matches { get; } = [];

    /// <summary>The repository named, when there is one. A name that another one begins with counts once typing pauses.</summary>
    public GitRepositoryRef? Chosen { get; private set; }

    public string? Warning => IsDropDownOpen || _list.IsLoading || _pause.IsLoading || Chosen is not null ? null
        : _list.Error ?? (_all is null || Text.Trim().Length == 0 ? null : $"There is no repository {Text.Trim()} in {_connection.Project}.");

    /// <summary>Why no repository is chosen, or null when one is.</summary>
    public string? Problem => Chosen is not null ? null
        : _list.IsLoading || _pause.IsLoading ? "Reading the repositories…"
        : Warning ?? (_all is { Count: 0 } ? $"There is no repository to tag in {_connection.Project}." : "Choose a repository.");

    /// <summary>Reads the project's repositories: one request, or none when they were read lately.</summary>
    public void Load() => _list.Start(
        ProjectRepositories.For(_connection, _time).GetAsync,
        read =>
        {
            _all = [.. read.Where(r => r.Name is { Length: > 0 } && r.IsDisabled != true).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
            Refilter();
            if (Text.Length == 0 && (_start is { } id ? _all.FirstOrDefault(r => r.Id == id) : _all is [var only] ? only : null) is { } start)
            {
                Choose(start.Name!);
            }

            Take(TimeSpan.Zero);
        },
        "Could not read the repositories");

    /// <summary>Names a repository as a whole: nothing more is waited for.</summary>
    public void Choose(string name)
    {
        Text = name;
        Take(TimeSpan.Zero);
    }

    public async Task WhenLoadedAsync()
    {
        await _list.Loaded;
        await _pause.Loaded;
    }

    public void Dispose()
    {
        _list.Dispose();
        _pause.Dispose();
    }

    partial void OnTextChanged(string value) => Take(TagCommitPicker.Pause);

    partial void OnQueryChanged(string value) => Refilter();

    partial void OnIsDropDownOpenChanged(bool value) => OnPropertyChanged(nameof(Warning));

    private void Refilter()
    {
        Matches.Clear();
        foreach (var repository in (_all ?? []).Where(r => Query.Trim().Length == 0 || r.Name!.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            Matches.Add(new PickOption(repository.Name!, repository.Name!));
        }
    }

    private void Take(TimeSpan pause)
    {
        var name = Text.Trim();
        var named = _all?.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        var mayGoOn = pause > TimeSpan.Zero && named is not null && named != Chosen
            && _all!.Any(r => r.Name!.Length > name.Length && r.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
        Chosen = mayGoOn ? null : named;
        _pause.Stop();
        if (mayGoOn)
        {
            _pause.Start(
                async ct =>
                {
                    await Task.Delay(pause, _time, ct);
                    return named;
                },
                repository =>
                {
                    Chosen = repository;
                    Changed();
                },
                "Could not read the repository");
        }

        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(string.Empty);
        _changed?.Invoke();
    }
}
