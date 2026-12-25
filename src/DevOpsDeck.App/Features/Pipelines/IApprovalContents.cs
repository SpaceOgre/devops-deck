using DevOpsDeck.App.Shared.Connection;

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
