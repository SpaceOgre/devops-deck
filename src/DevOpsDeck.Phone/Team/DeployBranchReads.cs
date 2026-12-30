using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Team;

/// <summary>A branch that was read by itself.</summary>
internal closed record BranchAlone
{
    /// <summary>It is there, with its latest commit.</summary>
    internal sealed record Found(DeployBranch Branch) : BranchAlone;

    /// <summary>There is none of this name.</summary>
    internal sealed record Gone : BranchAlone;
}

/// <summary>
/// The branches of the deploy pipeline's repository that the profile's modes deploy, for one <see cref="DeployPage"/>: read as the desktop
/// reads them (<see cref="DeployBranches"/>), together and once, and one by itself where the list does not say enough. They are in memory
/// only, for as long as the page is open.
/// </summary>
internal sealed class DeployBranchReads
{
    /// <summary>How long typing must pause before a name that the list does not hold is read.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    private readonly DeployBranches _reader;
    private readonly IReadOnlyList<string> _patterns;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly Load<PipelineRepository> _repository;
    private readonly Load<DeployBranchList> _list;
    private readonly Load<BranchAlone> _one;
    private readonly Load<BranchAlone> _found;

    // As each was read last, and those that are not there.
    private readonly Dictionary<string, DeployBranch> _heads = new(StringComparer.Ordinal);
    private readonly HashSet<string> _gone = new(StringComparer.Ordinal);

    private Task _reading = Task.CompletedTask;
    private bool _isClosed;
    private string? _oneName;
    private string? _foundName;

    /// <param name="connection">The connection, with the profile.</param>
    /// <param name="deploy">What the profile deploys with.</param>
    /// <param name="time">The clock.</param>
    /// <param name="changed">Called whenever something of it is another.</param>
    internal DeployBranchReads(ActiveConnection connection, DeploySettings deploy, TimeProvider time, Action changed)
    {
        (_time, _changed) = (time, changed);
        _reader = new DeployBranches(connection, deploy.Pipeline, isOwnProjectOnly: true);

        // The name of a branch is a pattern that allows that one alone.
        _patterns = [.. (deploy.Modes ?? []).SelectMany(m => m.OwnBranch is { } own ? [own] : m.OffersBranches ? m.Branches ?? [] : []).Distinct(StringComparer.Ordinal)];
        _repository = new(ReadSubject.DeployPipeline, time);
        _list = new(ReadSubject.DeployBranches, time);
        _one = new(ReadSubject.DeployBranches, time);
        _found = new(ReadSubject.DeployBranches, time);
        _repository.Changed += changed;
        _list.Changed += changed;
        _one.Changed += changed;
        _found.Changed += changed;
    }

    /// <summary>They were asked for since the page was opened.</summary>
    internal bool HasBegun { get; private set; }

    // Also between the two reads.
    internal bool IsReading { get; private set; }

    /// <summary>A name that was typed whole is being read.</summary>
    internal bool IsFinding => _found.IsReading;

    internal Trouble? Trouble => _repository.Trouble ?? _list.Trouble;

    /// <summary>There are more than the list holds.</summary>
    internal bool IsCut => _list.Value is { IsComplete: false };

    internal IEnumerable<DeployBranch> All => _heads.Values;

    /// <summary>The branch once its latest commit was read; else null.</summary>
    internal DeployBranch? Of(string name) => _heads.TryGetValue(name, out var head) && head.IsCommitRead ? head : null;

    /// <summary>Why nothing of it can be deployed yet, whichever branch is chosen; null when the list was read.</summary>
    internal string? NotRead => (_repository, _list) switch
    {
        _ when IsReading => "The branches are being read.",
        _ when Trouble is not null => $"The branches could not be read. {DeployPage.LookText}",
        ({ Value: PipelineRepository.NotReadable { Problem: var problem } }, _) => problem,
        (_, { Value: null }) => "The branches are being read.",
        _ => null,
    };

    /// <summary>Why this branch cannot be deployed as it was read; null when it can.</summary>
    internal string? WhyNot(string name) =>
        NotRead ?? (Of(name) is not null ? null
            : IsMissing(name) ? NoSuch(name)
            : _one is { IsReading: false, Trouble: not null } && _oneName == name ? $"The latest commit of {name} could not be read. {DeployPage.LookText}"
            : $"The latest commit of {name} is being read.");

    /// <summary>What came of reading a name that was typed; null for nothing.</summary>
    internal string? NoteOn(string typed) =>
        _gone.Contains(typed) ? NoSuch(typed)
        : _foundName == typed && _found is { IsReading: false, Trouble: { } trouble } ? trouble.Text
        : null;

    /// <summary>Reads them when they are due, or once more (<paramref name="pulled"/>). One read at a time.</summary>
    internal Task ReadAsync(bool pulled)
    {
        if (_reading.IsCompleted && !_isClosed && (pulled || _repository.IsDue || _repository.Value is PipelineRepository.InAzureRepos && _list.IsDue))
        {
            HasBegun = true;
            _reading = ReadNowAsync();
        }

        return _reading;
    }

    /// <summary>Reads the chosen branch by itself, when the list does not hold it or its commit.</summary>
    internal Task KnowAsync(string name) =>
        NotRead is not null || Of(name) is not null || IsMissing(name) || _one.IsReading && _oneName == name ? Task.CompletedTask : AloneAsync(_one, _oneName = name, TimeSpan.Zero);

    /// <summary>A name was typed: it is read by itself, once typing pauses, when a mode allows it and the list was cut and does not hold it.</summary>
    internal Task FindAsync(string typed, bool isAllowed)
    {
        if (!isAllowed || NotRead is not null || !IsCut || _heads.ContainsKey(typed) || _gone.Contains(typed))
        {
            _foundName = null;
            _found.Clear();
            return Task.CompletedTask;
        }

        return _found.IsReading && _foundName == typed ? Task.CompletedTask : AloneAsync(_found, _foundName = typed, Pause);
    }

    /// <summary>
    /// Reads a branch once more, right before Azure DevOps is asked to check its run: null when it is still at the commit that is shown. Else
    /// why nothing is checked; one that moved is shown at its new commit from then on.
    /// </summary>
    internal async Task<string?> LookAgainAsync(DeployBranch shown)
    {
        const string Nothing = "Nothing was started";
        try
        {
            if (_repository.Value is not PipelineRepository.InAzureRepos { Id: var id })
            {
                return $"{Nothing}: the branches were not read.";
            }

            if (await _reader.ReadOneAsync(id, shown.Name, shown, CancellationToken.None) is not { } now)
            {
                Forget(shown.Name);
                return $"{Nothing}: there is no branch {shown.Name} any more.";
            }

            Keep(now);
            return now.Commit == shown.Commit ? null : $"{Nothing}. {shown.Name} has moved since it was read. Look at its latest commit and check again.";
        }
        catch (AdoApiException ex)
        {
            return $"{Nothing}: {shown.Name} could not be read again. {Trouble.Of(ex, ReadSubject.DeployBranches, _time).Text}";
        }
    }

    internal void Stop()
    {
        _isClosed = true;
        _repository.Stop();
        _list.Stop();
        _one.Stop();
        _found.Stop();
    }

    private bool IsMissing(string name) => _gone.Contains(name) || _list.Value is { IsComplete: true } && !_heads.ContainsKey(name);

    private string NoSuch(string name) => $"There is no branch {name} in {_repository.Value?.Name ?? "the pipeline's repository"}.";

    private async Task ReadNowAsync()
    {
        IsReading = true;
        if (await _repository.RunAsync(_reader.RepositoryAsync) && _repository.Value is PipelineRepository.InAzureRepos repository
            && await _list.RunAsync(ct => _reader.ReadFromAsync(repository, _patterns, ct)) && _list.Value is { } read)
        {
            _heads.Clear();
            _gone.Clear();
            foreach (var branch in read.Branches)
            {
                _heads[branch.Name] = branch;
            }
        }

        IsReading = false;
        _changed();
    }

    private async Task AloneAsync(Load<BranchAlone> load, string name, TimeSpan pause)
    {
        if (_repository.Value is not PipelineRepository.InAzureRepos { Id: var id })
        {
            return;
        }

        var known = _heads.GetValueOrDefault(name);
        var isRead = await load.RunAsync(async ct =>
        {
            if (pause > TimeSpan.Zero)
            {
                await Task.Delay(pause, _time, ct);
            }

            return await _reader.ReadOneAsync(id, name, known, ct) is { } found ? new BranchAlone.Found(found) : new BranchAlone.Gone();
        });
        if (isRead)
        {
            _ = load.Value switch
            {
                BranchAlone.Found { Branch: var branch } => Keep(branch),
                BranchAlone.Gone => Forget(name),
                null => false,
            };
        }
    }

    private bool Keep(DeployBranch now)
    {
        _gone.Remove(now.Name);
        _heads[now.Name] = now;
        _changed();
        return true;
    }

    private bool Forget(string name)
    {
        _heads.Remove(name);
        _gone.Add(name);
        _changed();
        return true;
    }
}
