namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// An item a link points to, by kind and id, so it can be shown beside the selection (the side pane). The slice that
/// owns the kind registers it (<c>ShellBuilder.AddItemKind</c>) and owns its constant; nobody else reads the id.
/// </summary>
/// <remarks>
/// <para>An id is all a kind needs besides the project: the rest comes from that project's connection. The keys, each as the
/// slice's own constant names its kind:</para>
/// <list type="bullet">
/// <item><c>pullrequest</c>: the pull request id (<c>4821</c>), unique in the project, so no repository is needed.</item>
/// <item><c>workitem</c>: the work item id (<c>4102</c>), unique in the organisation.</item>
/// <item><c>pipelinerun</c>: the run's build id (<c>9117</c>, what its address and the API take), not its run name.</item>
/// <item><c>wikipage</c>: the wiki, the branch and the page's path or number, each escaped (<see cref="WikiLink.ItemId"/>).</item>
/// <item><c>approval</c>: the approval's id, a GUID written as <c>D</c> (<c>a1300000-…</c>).</item>
/// </list>
/// <para>A connection change closes every tab. Make one of Azure DevOps with <c>ActiveConnection.Item</c>, or the kind's
/// <c>RefOf</c> and <c>ActiveConnection.ItemProject</c>: without the project it is the first one's item.</para>
/// </remarks>
/// <param name="Kind">The kind's name, lower case (<c>workitem</c>).</param>
/// <param name="Id">The id as the kind writes it (<c>4102</c>).</param>
public readonly record struct ItemRef(string Kind, string Id)
{
    /// <summary>
    /// The id of the project it is in when that is not the project connected first; null for the first one's and for what is of
    /// no project (a help topic). So with one project no item names one.
    /// </summary>
    public Guid? Project { get; init; }

    /// <summary><c>workitem:4102</c>: the item without its project, as messages name it.</summary>
    public string InProject => $"{Kind}:{Id}";

    /// <summary>
    /// <c>workitem:4102</c>, for another project than the first <c>workitem:4102@{project id}</c>: what <see cref="TryParse"/>
    /// reads, and <c>--action open-beside:</c> takes.
    /// </summary>
    public override string ToString() => Project is { } project ? $"{InProject}@{project:N}" : InProject;

    /// <summary>Reads <c>kind:id</c> and <c>kind:id@project</c>; false when a part is missing, or the project is no id.</summary>
    public static bool TryParse(string? text, out ItemRef item)
    {
        item = default;
        var colon = text?.IndexOf(':', StringComparison.Ordinal) ?? -1;
        if (text is null || colon <= 0 || colon == text.Length - 1)
        {
            return false;
        }

        var id = text[(colon + 1)..];
        Guid? project = null;
        if (id.LastIndexOf('@') is >= 0 and var at)
        {
            if (!Guid.TryParseExact(id[(at + 1)..].Trim(), "N", out var named))
            {
                return false;
            }

            (id, project) = (id[..at], named);
        }

        item = new ItemRef(text[..colon].Trim(), id.Trim()) { Project = project };
        return item.Kind.Length > 0 && item.Id.Length > 0;
    }
}
