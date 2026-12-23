namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>The tabs of the work item pane, in the order of their keys (1 and 2).</summary>
public enum WorkItemTab
{
    /// <summary>The facts, the actions, the description and the other text fields, and the children.</summary>
    Overview,

    /// <summary>The comments, and writing one.</summary>
    Discussion,
}

/// <summary>The tabs' names for <c>--action tab:discussion</c>, the palette and the keys.</summary>
public static class WorkItemTabs
{
    public const string ActionPrefix = "tab:";

    public static IReadOnlyList<WorkItemTab> All { get; } = [WorkItemTab.Overview, WorkItemTab.Discussion];

    public static string Name(WorkItemTab tab) => tab.ToString().ToLowerInvariant();

    public static string ActionName(WorkItemTab tab) => ActionPrefix + Name(tab);

    public static string Shortcut(WorkItemTab tab) => ((int)tab + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The tab named by <paramref name="name"/> (<c>discussion</c> or <c>2</c>, any case), or null.</summary>
    public static WorkItemTab? Parse(string name)
    {
        foreach (var tab in All)
        {
            if (string.Equals(Name(tab), name, StringComparison.OrdinalIgnoreCase) || Shortcut(tab) == name)
            {
                return tab;
            }
        }

        return null;
    }
}
