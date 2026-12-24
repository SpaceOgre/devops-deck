using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What the detail pane does with a work item of another project: it is read-only, and says why.</summary>
internal static class WorkItemOtherProject
{
    /// <summary>Why <paramref name="item"/> is read-only here; null for this project's.</summary>
    public static string? NoteOf(WorkItemSnapshot item, ActiveConnection connection) =>
        WorkItemRules.OtherProjectOf(item, connection.Project) is { } other ? WorkItemRules.OtherProjectReason(other) : null;

    /// <summary><paramref name="check"/> for this project's item; another's is unavailable, with the reason.</summary>
    public static ActionAvailability Check(WorkItemSnapshot item, ActiveConnection connection, Func<ActionAvailability> check) =>
        NoteOf(item, connection) is { } note ? ActionAvailability.Unavailable(note) : check();

    /// <summary>
    /// Whether <paramref name="name"/> (a key, the palette or <c>--action</c>) would change an item that carries
    /// <paramref name="note"/>; it is then told why it does nothing.
    /// </summary>
    public static bool Refuses(string name, string? note, ActionPipeline actions)
    {
        if (note is null || !IsChange(name))
        {
            return false;
        }

        actions.ReportFailure(note);
        return true;
    }

    private static bool IsChange(string name) =>
        WorkItemActions.NextState.Is(name) || WorkItemActions.AssignToMe.Is(name) || WorkItemActions.MoveToSprint.Is(name)
        || WorkItemActions.NewComment.Is(name) || WorkItemActions.Tags.Is(name) || WorkItemActions.Edit.Is(name)
        || name.StartsWith(WorkItemActions.StatePrefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(MoveWorkItemToSprint.ActionPrefix, StringComparison.OrdinalIgnoreCase);
}
