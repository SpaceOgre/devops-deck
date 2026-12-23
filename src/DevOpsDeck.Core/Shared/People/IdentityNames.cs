using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// The names of people read by id on one connection (Identities - Read Identities on the identity service, through
/// <see cref="IdentitiesClient"/>), for person mentions nothing else names. Each id is asked for at most once per run:
/// an id read keeps its name, and one not returned, or asked for in a read that failed, is remembered as unknown, so
/// selecting the pull request again asks nothing. A descriptor read with a name goes to the connection's
/// <see cref="PersonDescriptors"/>, so the mention gets its picture; it is one Azure DevOps sent for that id. In memory
/// for the run: a new connection (disconnect, another organisation, Clear stored lists) starts empty. Holds no Avalonia
/// type.
/// </summary>
public sealed class IdentityNames(PersonDescriptors descriptors)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, PersonKey> _named = [];
    private readonly HashSet<Guid> _unknown = [];
    private readonly HashSet<(AdoErrorKind Kind, int? Status)> _logged = [];

    /// <summary>The person read for <paramref name="id"/>, or null when none was (yet).</summary>
    public PersonKey? Find(Guid id)
    {
        lock (_gate)
        {
            return _named.GetValueOrDefault(id);
        }
    }

    /// <summary>Everyone read so far.</summary>
    public IReadOnlyList<PersonKey> Named()
    {
        lock (_gate)
        {
            return [.. _named.Values];
        }
    }

    /// <summary>The ids of <paramref name="ids"/> never asked for: not read, not known to be unknown. At most <paramref name="max"/>.</summary>
    public IReadOnlyList<Guid> NotAsked(IEnumerable<Guid> ids, int max)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_gate)
        {
            return [.. ids.Where(id => id != Guid.Empty && !_named.ContainsKey(id) && !_unknown.Contains(id)).Distinct().Take(max)];
        }
    }

    /// <summary>Keeps what a read returned; every id asked for and not returned is unknown from now on.</summary>
    public void Read(IReadOnlyCollection<Guid> asked, IReadOnlyList<IdentityName> found)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(found);
        lock (_gate)
        {
            foreach (var identity in found)
            {
                _named[identity.Id] = new PersonKey(identity.Id.ToString("D"), identity.Name, identity.IsGroup, identity.SubjectDescriptor);
            }

            foreach (var id in asked.Where(id => !_named.ContainsKey(id)))
            {
                _unknown.Add(id);
            }
        }

        foreach (var identity in found)
        {
            descriptors.Learn(identity.Id.ToString("D"), identity.SubjectDescriptor);
        }
    }

    /// <summary>
    /// A read that failed: its ids stay unknown for the run, quietly. The failure is logged once per kind and status in
    /// a run, without an id, an address or the server's message.
    /// </summary>
    public void Failed(IReadOnlyCollection<Guid> asked, AdoApiException failure, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(log);
        int? code = failure.StatusCode is { } status ? (int)status : null;
        bool first;
        lock (_gate)
        {
            _unknown.UnionWith(asked);
            first = _logged.Add((failure.Kind, code));
        }

        if (first)
        {
            var http = code is { } value ? $", HTTP {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : string.Empty;
            log.Warning("mentions", $"Names of mentioned people: Azure DevOps did not give them ({failure.Kind}{http}); they show as unknown users until the next start.");
        }
    }
}
