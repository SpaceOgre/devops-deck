using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What a version waiting for approval has that the one running lacks. The Releases slice reads it, because it knows the
/// version tags; the window hands it over (<c>AppServices.ApprovalContents</c>). It is there to read, never a guard: nothing
/// about whether an approval can be answered depends on it.
/// </summary>
public interface IApprovalContents
{
    /// <summary>Whether it is not read at all, because Azure DevOps refused to show the repositories.</summary>
    bool IsLeftOut(ActiveConnection connection);

    /// <summary>Whether it is in memory, so that <see cref="ReadAsync"/> sends nothing.</summary>
    bool IsKept(ActiveConnection connection, string running, string coming);

    /// <summary>
    /// Reads what <paramref name="coming"/> has that <paramref name="running"/> lacks; both are version tags. What two tags
    /// differ by never changes, so it is read once.
    /// </summary>
    /// <param name="again">Reads the work items again, whose states may have moved (F5).</param>
    Task<ApprovalContents> ReadAsync(ActiveConnection connection, string running, string coming, bool again, CancellationToken cancellationToken);
}

/// <summary>What a version has that the one running lacks.</summary>
/// <param name="Running">The version tag running.</param>
/// <param name="Coming">The version tag waiting.</param>
/// <param name="ComingTagged">When the coming one was tagged; null when that is not known.</param>
/// <param name="Commits">How many commits are new, of those read.</param>
/// <param name="MayHaveMoreCommits">Whether there are more commits than were read.</param>
/// <param name="Items">The work items of those commits, one heading others before those under it.</param>
/// <param name="AlreadyThere">The work items left out because the running version has them too (a fix it got on its own line), by id.</param>
/// <param name="Problem">What could not be read, as a sentence; null when all was.</param>
/// <param name="Read">Whether the commits were read; false: only <paramref name="Problem"/> says anything.</param>
public sealed record ApprovalContents(
    string Running,
    string Coming,
    DateTimeOffset? ComingTagged,
    int Commits,
    bool MayHaveMoreCommits,
    IReadOnlyList<NewWorkItem> Items,
    IReadOnlyList<int> AlreadyThere,
    string? Problem = null,
    bool Read = true);

/// <summary>A work item of the new commits.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Type">Its type, as Azure DevOps names it.</param>
/// <param name="Title">Its title.</param>
/// <param name="IconKey">Its type's icon.</param>
/// <param name="Colour">Its type's colour, or null.</param>
/// <param name="Web">Its page.</param>
/// <param name="IsNew">Whether a new commit is linked to it; false for one listed only for those under it.</param>
/// <param name="Under">The one it is listed under (<c>User Story 4110</c>), or null.</param>
public sealed record NewWorkItem(int Id, string Type, string Title, string IconKey, HexColour? Colour, Uri Web, bool IsNew, string? Under = null);
