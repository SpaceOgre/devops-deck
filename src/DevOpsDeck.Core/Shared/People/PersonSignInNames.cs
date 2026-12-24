namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// The sign-in names (<c>uniqueName</c>, usually an e-mail address) learned on one connection, by identity id, for a
/// person's card: every payload that carries both for a person (pull request authors and reviewers, comment authors,
/// thread <c>identities</c>, work item identity fields, runs' requested-for, approvers, the signed-in user's
/// <c>connectionData</c>) feeds it as the answer is read (<c>AdoHttp.OnSignInName</c>), never a group. Nothing is read to
/// fill it. In memory for the run only: never written to <c>snapshots.db</c>, a setting or the log; at most
/// <see cref="Capacity"/> people (the oldest learned go first); one per <c>OrganisationSession</c>, so it goes with the
/// connection and with Clear stored lists. Ids are compared as GUIDs. No Avalonia types; thread-safe.
/// </summary>
public sealed class PersonSignInNames
{
    /// <summary>The most people kept.</summary>
    public const int Capacity = 5000;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, string> _byId = [];
    private readonly Queue<Guid> _order = new();

    /// <summary>How many people are known.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _byId.Count;
            }
        }
    }

    /// <summary>Keeps <paramref name="signInName"/> for <paramref name="id"/>; ignored unless the id is a GUID and the name is not empty.</summary>
    public void Learn(string? id, string? signInName)
    {
        if (!Guid.TryParse(id, out var key) || key == Guid.Empty || string.IsNullOrWhiteSpace(signInName))
        {
            return;
        }

        var value = signInName.Trim();
        lock (_gate)
        {
            if (!_byId.ContainsKey(key))
            {
                while (_byId.Count >= Capacity && _order.TryDequeue(out var oldest))
                {
                    _byId.Remove(oldest);
                }

                _order.Enqueue(key);
            }

            _byId[key] = value;
        }
    }

    /// <summary>The sign-in name learned for <paramref name="id"/> (any case), or null.</summary>
    public string? Find(string? id)
    {
        if (!Guid.TryParse(id, out var key))
        {
            return null;
        }

        lock (_gate)
        {
            return _byId.GetValueOrDefault(key);
        }
    }
}
