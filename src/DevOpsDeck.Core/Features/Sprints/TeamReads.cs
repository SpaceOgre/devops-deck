using System.Runtime.CompilerServices;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// What hardly changes about the connection's team and four lists need with every refresh (my work items, the team's, the
/// backlog and the releases): its iterations, its areas and its backlog settings, each read once and shared. F5 reads them
/// again (<see cref="Outdate"/>), and so does whatever checks them before a write. Phases, days left and freezes are worked
/// out from the iterations' dates and the clock at every refresh, never from when they were read. A failed read reaches
/// every list that waited for it and is not kept. One instance per connection, in memory only.
/// </summary>
public sealed class TeamReads
{
    /// <summary>How long the iterations are used before they are read again without F5.</summary>
    public static readonly TimeSpan SprintsMaxAge = TimeSpan.FromMinutes(10);

    private static readonly ConditionalWeakTable<ActiveConnection, TeamReads> _shared = [];

    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private readonly SharedRead<IReadOnlyList<Sprint>> _sprints;
    private readonly SharedRead<TeamFieldValues> _areas;

    private TeamReads(ActiveConnection connection, TimeProvider time)
    {
        (_connection, _time) = (connection, time);
        _sprints = new(() => LoadSprints.RunAsync(connection, CancellationToken.None), time, SprintsMaxAge);
        _areas = new(() => connection.Work.GetTeamFieldValuesAsync(connection.Project, connection.Team, CancellationToken.None), time, TeamBacklog.MaxAge);
    }

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static TeamReads For(ActiveConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        return _shared.GetValue(connection, c => new TeamReads(c, time));
    }

    /// <summary>Every team iteration, read at most <see cref="SprintsMaxAge"/> ago.</summary>
    public Task<IReadOnlyList<Sprint>> SprintsAsync(CancellationToken cancellationToken) => _sprints.GetAsync(cancellationToken);

    /// <summary>Every team iteration read now, for a write that names one; the lists use this answer from then on.</summary>
    public Task<IReadOnlyList<Sprint>> ReadSprintsAsync(CancellationToken cancellationToken) => _sprints.ReadAsync(cancellationToken);

    /// <summary>The team's areas, read at most <see cref="TeamBacklog.MaxAge"/> ago.</summary>
    public Task<TeamFieldValues> AreasAsync(CancellationToken cancellationToken) => _areas.GetAsync(cancellationToken);

    /// <summary>The team's areas read now, for a write that depends on them; the lists use this answer from then on.</summary>
    public Task<TeamFieldValues> ReadAreasAsync(CancellationToken cancellationToken) => _areas.ReadAsync(cancellationToken);

    /// <summary>The team's backlog settings (<see cref="TeamBacklog.GetAsync"/>).</summary>
    public Task<TeamBacklog> BacklogAsync(CancellationToken cancellationToken) => TeamBacklog.GetAsync(_connection, _time, cancellationToken);

    /// <summary>The team's backlog settings read now, for a write that depends on them; the lists use this answer from then on.</summary>
    public Task<TeamBacklog> ReadBacklogAsync(CancellationToken cancellationToken) => TeamBacklog.ReadAsync(_connection, _time, cancellationToken);

    /// <summary>All of it is read again when it is next needed (F5).</summary>
    public void Outdate()
    {
        _sprints.Outdate();
        _areas.Outdate();
        TeamBacklog.Outdate(_connection, _time);
    }
}
