using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.Phone.Storage;

/// <summary>Which work item's state was changed, which approval was answered, or which pull request was voted on, published or had its auto-complete changed, and by whom: another person or organisation never sees it.</summary>
/// <param name="Organisation">The organisation's address.</param>
/// <param name="User">Who the token belongs to; null when it is not known.</param>
/// <param name="ProjectId">The connected project.</param>
/// <param name="Id">The number of the work item or the pull request; 0 for an approval.</param>
/// <param name="Approval">The approval's id; null for anything else.</param>
/// <param name="IsPullRequest">It is a pull request: the two number apart from each other.</param>
/// <param name="IsAutoComplete">Not a vote on it, but its auto-complete: one does not stand in for the other.</param>
/// <param name="IsPublish">Neither of the two, but that the draft was published. A file from before this has none.</param>
/// <param name="IsDeployment">A deployment that was started: <paramref name="Id"/> is the pipeline's. A file from before this has none.</param>
/// <param name="IsTag">A version that was tagged: only one of them for a project, without a number. A file from before this has none.</param>
public sealed record ChangeFor(string Organisation, Guid? User, Guid ProjectId, int Id, Guid? Approval = null, bool IsPullRequest = false, bool IsAutoComplete = false, bool IsPublish = false, bool IsDeployment = false, bool IsTag = false)
{
    /// <summary>It may have started something, so it is on the phone's storage whatever the person has chosen.</summary>
    [JsonIgnore]
    public bool IsAlwaysKept => IsDeployment || IsTag;
}

/// <summary>
/// The changes of a state, the answers to approvals, the votes, the changes of auto-complete and the published drafts, the deployments and the tags that were sent and whose answer is not known: noted before one is sent, and taken away when it is
/// answered, or when the work item, the approval or the pull request was read again. In memory, and in one small file that is encrypted as the token is
/// (<see cref="EncryptedFile"/>). Off, only the deployments and the tags are on the phone's storage: each a pipeline's number and a time, of a roll back also its run's number, the place of its stage and that one's attempt, and of a tag the time alone, without a name or a
/// version. Nothing here is ever sent again.
/// </summary>
public sealed class UnsureChanges
{
    // Bound to the file: it is this and nothing else.
    private const string About = "changes without an answer";

    private readonly EncryptedFile? _file;

    // Held while the file is read or written.
    private readonly Lock _writing = new();
    private readonly Lock _gate = new();
    private ImmutableDictionary<ChangeFor, UnsureState> _states = ImmutableDictionary<ChangeFor, UnsureState>.Empty;
    private bool _isRead;

    // What was read of the file is not all kept: it is written again, or deleted.
    private bool _hasLeftovers;

    /// <param name="file">The file they are in; null for none.</param>
    /// <param name="keys">Its keys; null for none.</param>
    /// <param name="isOn">Whether all are kept in it. Off, only the deployments and the tags are, and what else is still there goes when it is read.</param>
    public UnsureChanges(string? file, ITokenKeys? keys, bool isOn)
    {
        _file = file is null || keys is null ? null : new EncryptedFile(file, keys, "devopsdeck-changes");
        IsOn = isOn && _file is not null;
        _isRead = _file is null;
    }

    public bool IsOn { get; private set; }

    /// <summary>The changes of this person in this project: the work item, the state it may have now, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> Of(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c is { Approval: null, IsPullRequest: false, IsDeployment: false, IsTag: false });

    /// <summary>The answers of this person in this project: the approval, what it may be answered with, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> ApprovalsOf(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c.Approval is not null);

    /// <summary>The votes of this person in this project: the pull request, the vote, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> VotesOf(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c is { IsPullRequest: true, IsAutoComplete: false, IsPublish: false });

    /// <summary>The changes of auto-complete of this person in this project: the pull request, what it was, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> AutoCompletesOf(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c is { IsPullRequest: true, IsAutoComplete: true });

    /// <summary>The drafts this person published in this project: the pull request, that it was published, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> PublishedOf(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c is { IsPullRequest: true, IsPublish: true });

    /// <summary>The deployments this person started in this project: the pipeline, what was started, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> DeploymentsOf(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c.IsDeployment);

    /// <summary>The versions this person tagged in this project: when, and whether the person was told.</summary>
    internal IReadOnlyList<(ChangeFor Item, UnsureState Change)> TagsOf(string organisation, Guid? user, Guid projectId) =>
        Of(organisation, user, projectId, static c => c.IsTag);

    private IReadOnlyList<(ChangeFor Item, UnsureState Change)> Of(string organisation, Guid? user, Guid projectId, Func<ChangeFor, bool> isOne)
    {
        lock (_gate)
        {
            return [.. _states.Where(s => IsOf(s.Key, organisation, user) && s.Key.ProjectId == projectId && isOne(s.Key)).Select(s => (s.Key, s.Value)).OrderBy(s => s.Key.Id)];
        }
    }

    /// <summary>Notes that this item may have <paramref name="state"/> now; null: it is known what it has. <see cref="Flush"/> stores it.</summary>
    internal void Note(ChangeFor item, string? state)
    {
        lock (_gate)
        {
            _states = state is null ? _states.Remove(item) : _states.SetItem(item, new UnsureState(state));
        }
    }

    /// <summary>Notes that the person was told of it. Nothing when it is not noted any more. <see cref="Flush"/> stores it.</summary>
    internal void Said(ChangeFor item)
    {
        lock (_gate)
        {
            _states = _states.TryGetValue(item, out var state) ? _states.SetItem(item, state with { IsSaid = true }) : _states;
        }
    }

    /// <summary>The person was told of what is noted in this project, in words of the whole app.</summary>
    internal void SaidIn(Guid projectId)
    {
        lock (_gate)
        {
            foreach (var (item, state) in _states.Where(s => s.Key.ProjectId == projectId))
            {
                _states = _states.SetItem(item, state with { IsSaid = true });
            }
        }
    }

    /// <summary>The writes of <see cref="FlushLater"/> that are on their way.</summary>
    internal Task InUse { get; private set; } = Task.CompletedTask;

    /// <summary>Stores what is noted, in a moment and on another thread: nobody waits for it.</summary>
    internal void FlushLater()
    {
        lock (_gate)
        {
            InUse = Task.WhenAll(InUse, Task.Run(Flush));
        }
    }

    /// <summary>Stores what is noted, on this thread.</summary>
    /// <returns>False when something is only in memory, though it should not be: a deployment and a tag always are to be stored.</returns>
    internal bool Flush()
    {
        lock (_writing)
        {
            if (_file is null)
            {
                return Kept().Count == 0;
            }

            // Off, a change that is not stored does not wait for the file.
            if (!TryRead())
            {
                return !IsOn && Kept().Count == 0;
            }

            var stored = Kept();
            if (stored.Count == 0)
            {
                _hasLeftovers = !_file.Delete();
                return !IsOn || !_hasLeftovers;
            }

            var plain = JsonSerializer.SerializeToUtf8Bytes(stored, UnsureChangesJsonContext.Default.ListStoredChange);
            try
            {
                _file.Write(About, plain);
                _hasLeftovers = false;
                return true;
            }
            catch (Exception ex) when (EncryptedFile.IsKnown(ex))
            {
                return false;
            }
            finally
            {
                Array.Clear(plain);
            }
        }
    }

    /// <summary>Reads what is stored, once: not before the person may see the app.</summary>
    internal Task LoadAsync() => Task.Run(() =>
    {
        lock (_writing)
        {
            if (TryRead() && _hasLeftovers)
            {
                _ = Flush();
            }
        }
    });

    /// <summary>Whether they are on the phone's storage. Off, what was there but the deployments and the tags is deleted, and what is noted stays in memory.</summary>
    /// <exception cref="IOException">Android could not delete them.</exception>
    public void Turn(bool on)
    {
        lock (_writing)
        {
            if (IsOn == on || _file is null)
            {
                return;
            }

            if (on)
            {
                IsOn = true;
                _ = Flush();
                return;
            }

            _ = TryRead();
            IsOn = false;
            if (Kept().Count == 0)
            {
                Remove();
            }
            else if (!Flush())
            {
                throw new IOException("The phone could not remove the changes without an answer.");
            }
        }
    }

    /// <summary>Drops what others than this person changed: the token is another's now.</summary>
    public void KeepOnlyOf(string organisation, Guid? user)
    {
        lock (_writing)
        {
            _ = TryRead();
            var others = false;
            lock (_gate)
            {
                foreach (var item in _states.Keys.Where(k => !IsOf(k, organisation, user)))
                {
                    (_states, others) = (_states.Remove(item), true);
                }
            }

            if (others)
            {
                _ = Flush();
            }
        }
    }

    /// <summary>Removes all of it, from memory and from the phone.</summary>
    /// <exception cref="IOException">Android could not delete the file.</exception>
    public void DeleteAll()
    {
        lock (_writing)
        {
            lock (_gate)
            {
                _states = ImmutableDictionary<ChangeFor, UnsureState>.Empty;
            }

            Remove();
        }
    }

    private static bool IsOf(ChangeFor item, string organisation, Guid? user) =>
        item.User == user && string.Equals(item.Organisation, organisation, StringComparison.OrdinalIgnoreCase);

    private void Remove()
    {
        _isRead = true;
        if (_file?.Delete() == false)
        {
            throw new IOException("The phone could not remove the changes without an answer.");
        }
    }

    // What belongs in the file: off, the deployments and the tags alone.
    private List<StoredChange> Kept()
    {
        lock (_gate)
        {
            return [.. _states.Where(s => IsOn || s.Key.IsAlwaysKept).Select(s => new StoredChange(s.Key, s.Value.State, s.Value.IsSaid))];
        }
    }

    // Under _writing. False only while it may be readable later. One that never will be is written over: it says no more than
    // that an item, which is read again in any case, may have been changed.
    private bool TryRead()
    {
        if (_isRead)
        {
            return true;
        }

        List<StoredChange> stored = [];
        try
        {
            if (_file?.Read(About) is { } plain)
            {
                try
                {
                    stored = JsonSerializer.Deserialize(plain, UnsureChangesJsonContext.Default.ListStoredChange) ?? [];
                }
                finally
                {
                    Array.Clear(plain);
                }
            }
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex) && EncryptedFile.MayPass(ex))
        {
            return false;
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex) || ex is JsonException)
        {
            stored = [];
        }

        _isRead = true;
        lock (_gate)
        {
            // What was noted meanwhile is newer.
            _hasLeftovers = !IsOn && stored.Any(s => !s.Item.IsAlwaysKept);
            foreach (var one in stored.Where(s => (IsOn || s.Item.IsAlwaysKept) && !_states.ContainsKey(s.Item)))
            {
                _states = _states.Add(one.Item, new UnsureState(one.State, one.IsSaid));
            }
        }

        return true;
    }
}

/// <summary>The state an item may have now, the answer an approval may have, my vote, or what else was done to a pull request.</summary>
/// <param name="State">The state's name, or the answer or the vote in a word; of deployments and tags only when each was sent, and a roll back's numbers.</param>
/// <param name="IsSaid">The person was told that it is not known: once is enough, and the item's own page goes on saying it.</param>
internal sealed record UnsureState(string State, bool IsSaid = false);

internal sealed record StoredChange(ChangeFor Item, string State, bool IsSaid);

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(List<StoredChange>))]
internal sealed partial class UnsureChangesJsonContext : JsonSerializerContext;
