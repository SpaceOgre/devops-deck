using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// The people a person mention (<c>@&lt;GUID&gt;</c>) in a pane's texts can name, as two slices need them (a pull
/// request's texts and a work item's): who the pane already carries, in the order they are added, the first name and
/// descriptor for an id winning (a descriptor sent later fills one the first left out), then the signed-in user, then the
/// people the connection read by id; and <see cref="ReadAsync"/>, which reads the rest by id.
/// </summary>
public sealed class MentionedPeople
{
    private readonly Dictionary<Guid, PersonKey> _people = [];

    /// <summary>Adds a person the pane carries; an id that is not a GUID, or a person without a name, is left out.</summary>
    public MentionedPeople Add(string? id, string? name, bool isGroup = false, string? descriptor = null)
    {
        if (!Guid.TryParse(id, out var key) || key == Guid.Empty)
        {
            return this;
        }

        var hasDescriptor = !string.IsNullOrWhiteSpace(descriptor);
        if (_people.TryGetValue(key, out var known))
        {
            if (string.IsNullOrWhiteSpace(known.Descriptor) && hasDescriptor)
            {
                _people[key] = known with { Descriptor = descriptor };
            }

            return this;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            _people[key] = new PersonKey(key.ToString("D"), name.Trim(), isGroup, hasDescriptor ? descriptor : null);
        }

        return this;
    }

    /// <summary>Adds the person <paramref name="person"/> names (by its id).</summary>
    public MentionedPeople Add(PersonKey? person) =>
        person is null ? this : Add(person.Id, person.Name, person.IsGroup, person.Descriptor);

    /// <summary>
    /// The people, with the signed-in user and the people the connection read by id after the ones added; someone sent
    /// without a descriptor takes the one the connection learned for their id.
    /// </summary>
    public IReadOnlyList<MarkdownPerson> ToList(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.UserId is { } me && me != Guid.Empty)
        {
            Add(me.ToString("D"), connection.UserName ?? string.Empty, false, connection.UserDescriptor);
        }

        foreach (var person in connection.IdentityNames.Named())
        {
            Add(person);
        }

        return [.. _people.Select(p => new MarkdownPerson(p.Key, connection.Descriptors.Fill(p.Value), connection.UserId is { } id && p.Key == id))];
    }

    /// <summary>The ids added so far.</summary>
    public IEnumerable<Guid> Ids => _people.Keys;

    /// <summary>
    /// Reads the people among <paramref name="mentioned"/> that nothing else names (not in <paramref name="known"/>, and
    /// never asked for on this connection) in one Identities - Read Identities call on the identity service, at most
    /// <see cref="AdoOrganization.MaxIdentityIds"/> of them, and keeps the answer in the connection's
    /// <see cref="IdentityNames"/>. True when a read was made. A failure is quiet: the ids stay <c>@unknown user</c> for
    /// the run and the failure is logged once per kind (never an id).
    /// </summary>
    public static async Task<bool> ReadAsync(
        ActiveConnection connection,
        IReadOnlyList<Guid> mentioned,
        IEnumerable<Guid> known,
        IAppLog log,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(mentioned);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(log);
        var named = known.ToHashSet();
        var ask = connection.IdentityNames.NotAsked(mentioned.Where(id => !named.Contains(id)), AdoOrganization.MaxIdentityIds);
        if (ask.Count == 0)
        {
            return false;
        }

        try
        {
            connection.IdentityNames.Read(ask, await connection.Identities.ReadAsync(ask, cancellationToken));
        }
        catch (AdoApiException ex)
        {
            connection.IdentityNames.Failed(ask, ex, log);
        }

        return true;
    }
}
