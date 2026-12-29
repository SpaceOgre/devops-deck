using System.Runtime.CompilerServices;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Tells every open work item pane of one organisation's session what Azure DevOps accepted, so that the same item shown
/// twice (the page and a tab beside) does not keep the old chips. Nothing is read or stored.
/// </summary>
internal sealed class AcceptedReactions
{
    private static readonly ConditionalWeakTable<AdoHttp, AcceptedReactions> _all = [];

    public static AcceptedReactions For(AdoHttp session) => _all.GetValue(session, _ => new AcceptedReactions());

    /// <summary>The pane it was done in, which shows it itself, then the item, the comment, the kind and whether it is now mine.</summary>
    public event Action<object, int, int, ReactionKind, bool>? Accepted;

    public void Publish(object from, int item, int comment, ReactionKind kind, bool mine) => Accepted?.Invoke(from, item, comment, kind, mine);
}
