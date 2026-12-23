namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// An item a link points to, by kind and id, so it can be shown beside the selection (the side pane). The slice that
/// owns the kind registers it (<c>ShellBuilder.AddItemKind</c>) and owns its constant; nobody else reads the id.
/// </summary>
/// <remarks>
/// <para>An id is all a kind needs: the rest comes from the active connection, whose project every kind belongs to. The
/// keys, each as the slice's own constant names its kind:</para>
/// <list type="bullet">
/// <item><c>pullrequest</c>: the pull request id (<c>4821</c>), unique in the project, so no repository is needed.</item>
/// <item><c>workitem</c>: the work item id (<c>4102</c>), unique in the organisation.</item>
/// <item><c>pipelinerun</c>: the run's build id (<c>9117</c>, what its address and the API take), not its run name.</item>
/// <item><c>approval</c>: the approval's id, a GUID written as <c>D</c> (<c>a1300000-…</c>).</item>
/// </list>
/// <para>Ids belong to the connection they were read with: a connection change closes every tab.</para>
/// </remarks>
/// <param name="Kind">The kind's name, lower case (<c>workitem</c>).</param>
/// <param name="Id">The id as the kind writes it (<c>4102</c>).</param>
public readonly record struct ItemRef(string Kind, string Id)
{
    /// <summary><c>workitem:4102</c>: what <see cref="TryParse"/> reads (and <c>--action</c> will take).</summary>
    public override string ToString() => $"{Kind}:{Id}";

    /// <summary>Reads <c>kind:id</c>; false when either part is missing.</summary>
    public static bool TryParse(string? text, out ItemRef item)
    {
        item = default;
        var colon = text?.IndexOf(':', StringComparison.Ordinal) ?? -1;
        if (text is null || colon <= 0 || colon == text.Length - 1)
        {
            return false;
        }

        item = new ItemRef(text[..colon].Trim(), text[(colon + 1)..].Trim());
        return item.Kind.Length > 0 && item.Id.Length > 0;
    }
}
