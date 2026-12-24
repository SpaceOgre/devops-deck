namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// The subject descriptors learned on one connection, by identity id: every payload that carries both for a person
/// (pull request authors and reviewers, comment authors, thread <c>identities</c>, work item identity fields, runs'
/// requested-for, approvers, the signed-in user) feeds it as the answer is read (<c>AdoHttp.OnIdentity</c>), so a person a
/// later payload sends without a descriptor (reviewers) still gets their picture. Only a
/// descriptor Azure DevOps sent for that id is ever kept; none is built from an id. Ids are compared as GUIDs (case does
/// not matter). In memory for the run, at most <see cref="Capacity"/> people (the oldest learned go first); one per
/// <c>OrganisationSession</c>, so it goes with the connection and with Clear stored lists (which makes a new one).
/// No Avalonia types; thread-safe (answers are read off the UI thread).
/// </summary>
public sealed class PersonDescriptors
{
    /// <summary>The most people kept.</summary>
    public const int Capacity = 5000;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, string> _byId = [];
    private readonly Queue<Guid> _order = new();

    /// <summary>
    /// Raised with the id (lower case, <c>D</c> form) when a descriptor is learned or changes, on the thread that read
    /// the answer.
    /// </summary>
    public event EventHandler<string>? Learned;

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

    /// <summary>Keeps <paramref name="descriptor"/> for <paramref name="id"/>; ignored unless the id is a GUID and the descriptor is not empty.</summary>
    public void Learn(string? id, string? descriptor)
    {
        if (!Guid.TryParse(id, out var key) || key == Guid.Empty || string.IsNullOrWhiteSpace(descriptor))
        {
            return;
        }

        var value = descriptor.Trim();
        lock (_gate)
        {
            if (_byId.TryGetValue(key, out var known))
            {
                if (string.Equals(known, value, StringComparison.Ordinal))
                {
                    return;
                }

                _byId[key] = value;
            }
            else
            {
                while (_byId.Count >= Capacity && _order.TryDequeue(out var oldest))
                {
                    _byId.Remove(oldest);
                }

                _byId[key] = value;
                _order.Enqueue(key);
            }
        }

        Learned?.Invoke(this, key.ToString("D"));
    }

    /// <summary>The descriptor learned for <paramref name="id"/> (any case), or null.</summary>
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

    /// <summary>
    /// <paramref name="person"/> with the descriptor learned for its id when it came without one; else as it is (a
    /// descriptor it was sent with always wins).
    /// </summary>
    public PersonKey Fill(PersonKey person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return string.IsNullOrWhiteSpace(person.Descriptor) && Find(person.Id) is { } learned
            ? person with { Descriptor = learned }
            : person;
    }

    /// <summary>Forgets everyone.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _byId.Clear();
            _order.Clear();
        }
    }
}
