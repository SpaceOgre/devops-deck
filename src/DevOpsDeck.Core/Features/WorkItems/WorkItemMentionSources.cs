using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Who a work item's comment suggests before the team: the people the work item already carries.</summary>
public static class WorkItemMentionSources
{
    /// <summary>Who it is assigned to, then who commented on it, the latest first.</summary>
    public static IReadOnlyList<MentionPerson> People(WorkItemSnapshot? item, IReadOnlyList<WorkItemCommentSnapshot>? comments, PersonDescriptors? learned = null)
    {
        var people = new List<MentionPerson>();
        if (item is not null)
        {
            Add(item.AssignedToId?.ToString("D"), item.AssignedTo, item.AssignedToDescriptor, "Assigned to");
        }

        foreach (var comment in comments ?? [])
        {
            Add(comment.Author.Id, comment.Author.Name, comment.Author.Descriptor, "In the discussion");
        }

        return people;

        void Add(string? id, string? name, string? descriptor, string detail)
        {
            if (!MentionSources.IsGroup(descriptor) && !MentionSources.IsService(name, descriptor))
            {
                MentionSources.Add(people, learned, id, name, false, descriptor, detail);
            }
        }
    }
}
