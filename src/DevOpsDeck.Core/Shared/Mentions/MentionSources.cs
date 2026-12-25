using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>
/// What the people an item suggests have in common: only those with an identity id, each once, no group and no service account
/// unless the item itself names it; and the connection's team, which every item offers after its own.
/// </summary>
public static class MentionSources
{
    public const string TeamNote = "Your team could not be read.";

    /// <summary>The people an item carries (<paramref name="own"/>, asked when <c>@</c> is typed), then the team.</summary>
    public static MentionLookup For(ActiveConnection connection, Func<Task<MentionSourceResult>> own, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(log);
        return new MentionLookup(connection.UserId, [new Own(own), new Team(connection, log)], id => connection.SignInNames.Find(id.ToString("D"))) { Clip = connection.Session.MentionClip };
    }

    /// <summary>A build service or another account no person reads.</summary>
    public static bool IsService(string? name, string? descriptor, string? uniqueName = null) =>
        descriptor?.StartsWith("svc.", StringComparison.Ordinal) == true
        || descriptor?.StartsWith("s2s.", StringComparison.Ordinal) == true
        || uniqueName?.StartsWith(@"Build\", StringComparison.OrdinalIgnoreCase) == true
        || name?.Contains("Build Service", StringComparison.OrdinalIgnoreCase) == true
        || name?.Contains("Test Service", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsGroup(string? descriptor) =>
        descriptor?.StartsWith("vssgp.", StringComparison.Ordinal) == true
        || descriptor?.StartsWith("aadgp.", StringComparison.Ordinal) == true;

    /// <summary>Adds someone, unless they are there already or a mention could not name them.</summary>
    internal static void Add(
        List<MentionPerson> people,
        PersonDescriptors? learned,
        string? id,
        string? name,
        bool isGroup,
        string? descriptor,
        string detail)
    {
        if (!Guid.TryParse(id, out var key) || key == Guid.Empty || string.IsNullOrWhiteSpace(name) || people.Any(p => p.Id == key))
        {
            return;
        }

        var person = new PersonKey(key.ToString("D"), name.Trim(), isGroup, string.IsNullOrWhiteSpace(descriptor) ? null : descriptor);
        people.Add(new MentionPerson(key, learned?.Fill(person) ?? person, detail));
    }

    private sealed class Own(Func<Task<MentionSourceResult>> own) : IMentionSource
    {
        public Task<MentionSourceResult> LoadAsync() => own();
    }

    private sealed class Team(ActiveConnection connection, IAppLog log) : IMentionSource
    {
        public async Task<MentionSourceResult> LoadAsync()
        {
            var read = await connection.TeamMembers.ReadAsync(log);
            var people = new List<MentionPerson>();
            foreach (var member in read.Members)
            {
                if (member.IsContainer != true && !IsGroup(member.Descriptor) && !IsService(member.DisplayName, member.Descriptor, member.UniqueName))
                {
                    Add(people, connection.Descriptors, member.Id, member.DisplayName, false, member.Descriptor, "In your team");
                }
            }

            return read.Failed ? new MentionPeopleMissing(people, TeamNote) : new MentionPeopleRead(people);
        }
    }
}
