namespace DevOpsDeck.App.Shared.Design;

/// <summary>One tab's place in an item tab strip.</summary>
/// <param name="Width">Its width; 0 when hidden.</param>
/// <param name="Compact">Shown compact: icon, id and state, no title.</param>
/// <param name="Hidden">Behind the "+N" overflow button.</param>
public readonly record struct ItemTabSlot(double Width, bool Compact, bool Hidden);

/// <summary>The sizes the rule works with, from the tokens <c>Size.ItemTab.*</c>.</summary>
/// <param name="Max">A full tab's widest.</param>
/// <param name="Min">A full tab's narrowest; below it the tabs go compact.</param>
/// <param name="Compact">A compact tab's width.</param>
/// <param name="Overflow">The "+N" button's width.</param>
public readonly record struct ItemTabMetrics(double Max, double Min, double Compact, double Overflow)
{
    /// <summary>The design's sizes: 220, 160, 88 and 40.</summary>
    public static ItemTabMetrics Default { get; } = new(220, 160, 88, 40);
}

/// <summary>Where each tab of a strip goes, in tab order, and how many went behind "+N".</summary>
/// <param name="Slots">One per tab, in order.</param>
/// <param name="Hidden">How many tabs are behind the overflow button (0: no button).</param>
public sealed record ItemTabStripPlan(IReadOnlyList<ItemTabSlot> Slots, int Hidden)
{
    public static ItemTabStripPlan Empty { get; } = new([], 0);
}

/// <summary>
/// How the side pane's item tabs share their strip: every tab full width (icon, id, title,
/// close) while each gets at least <see cref="ItemTabMetrics.Min"/>, up to <see cref="ItemTabMetrics.Max"/>; narrower than
/// that, the active tab keeps its room and the others go compact (<see cref="ItemTabMetrics.Compact"/>); what still does not
/// fit goes behind a "+N" button at the right, a menu of the hidden tabs, taking the tabs from the end first. The active
/// tab is always on the strip (in the last visible place when it would be hidden). Equal shares were tried and dropped in
/// a trial: at 440 px four tabs of 108 px showed no title at all. Pure: tests call it.
/// </summary>
public static class ItemTabStripLayout
{
    /// <summary>The plan for <paramref name="count"/> tabs in a strip <paramref name="width"/> wide, tab <paramref name="active"/> shown.</summary>
    public static ItemTabStripPlan Compute(double width, int count, int active, ItemTabMetrics metrics)
    {
        if (count <= 0)
        {
            return ItemTabStripPlan.Empty;
        }

        width = Math.Max(0, width);
        active = Math.Clamp(active, 0, count - 1);
        var slots = new ItemTabSlot[count];

        var share = Math.Floor(width / count);
        if (share >= metrics.Min || count == 1)
        {
            Array.Fill(slots, new ItemTabSlot(Math.Min(metrics.Max, share), false, false));
            return new ItemTabStripPlan(slots, 0);
        }

        var others = (count - 1) * metrics.Compact;
        if (metrics.Min + others <= width)
        {
            for (var i = 0; i < count; i++)
            {
                slots[i] = i == active
                    ? new ItemTabSlot(Math.Floor(Math.Min(metrics.Max, width - others)), false, false)
                    : new ItemTabSlot(metrics.Compact, true, false);
            }

            return new ItemTabStripPlan(slots, 0);
        }

        // The overflow button takes its place at the right; the active tab and as many compact ones as fit stay.
        var room = Math.Max(0, width - metrics.Overflow);
        var shown = room < metrics.Min ? 1 : 1 + (int)Math.Floor((room - metrics.Min) / metrics.Compact);
        shown = Math.Clamp(shown, 1, count - 1);
        var visible = new HashSet<int>(Enumerable.Range(0, shown));
        if (!visible.Contains(active))
        {
            visible.Remove(shown - 1);
            visible.Add(active);
        }

        var activeWidth = Math.Floor(Math.Min(metrics.Max, Math.Max(0, room - ((shown - 1) * metrics.Compact))));
        for (var i = 0; i < count; i++)
        {
            slots[i] = !visible.Contains(i) ? new ItemTabSlot(0, true, true)
                : i == active ? new ItemTabSlot(activeWidth, false, false)
                : new ItemTabSlot(metrics.Compact, true, false);
        }

        return new ItemTabStripPlan(slots, count - shown);
    }
}
