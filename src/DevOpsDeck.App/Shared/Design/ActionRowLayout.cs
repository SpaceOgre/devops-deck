namespace DevOpsDeck.App.Shared.Design;

/// <summary>How much of a button in an <c>ActionRow</c> shows.</summary>
public enum ActionForm
{
    /// <summary>Icon, text and key.</summary>
    Full,

    /// <summary>Without the key.</summary>
    NoKeys,

    /// <summary>Without the key, and with the short text where there is one.</summary>
    Compact,

    /// <summary>The icon alone (the short text where there is no icon).</summary>
    Icon,
}

/// <summary>One button of the row for the rule: its width in each form, and the steps at which it gives way.</summary>
/// <param name="Full">With its key.</param>
/// <param name="NoKeys">Without it.</param>
/// <param name="Compact">With its short text.</param>
/// <param name="Icon">With its icon alone.</param>
/// <param name="Shortens">The step at which it takes its short text; 0: before anything without a step goes to More.</param>
/// <param name="DropsText">The step at which only its icon stays; 0: never.</param>
/// <param name="Leaves">The step at which it goes to More; 0: after every step, from the right.</param>
public readonly record struct ActionSlot(double Full, double NoKeys, double Compact, double Icon, int Shortens = 0, int DropsText = 0, int Leaves = 0)
{
    /// <summary>Its width in <paramref name="form"/>.</summary>
    public double Width(ActionForm form) => form switch
    {
        ActionForm.Full => Full,
        ActionForm.NoKeys => NoKeys,
        ActionForm.Compact => Compact,
        ActionForm.Icon => Icon,
    };
}

/// <summary>What the rule gives one button.</summary>
/// <param name="Form">How much of it shows.</param>
/// <param name="Width">Its width: its own in that form, less only for the first button when nothing else can give way.</param>
/// <param name="InMore">It is in More instead of the row.</param>
public readonly record struct ActionPlace(ActionForm Form, double Width, bool InMore);

/// <summary>The row laid out: a place per button, and whether More shows.</summary>
public sealed record ActionRowPlan(IReadOnlyList<ActionPlace> Places, bool ShowsMore);

/// <summary>
/// How an <c>ActionRow</c> fits its width, never on a second line. Every key goes first. Then the buttons give way one step
/// at a time, in the order the row states (<see cref="ActionSlot"/>), and what states none shortens, then goes to More, from
/// the right. A button that leaves may make more room than was needed: the words the others gave up come back, the last given
/// up first. The first button and More never go: with nothing left to give, the first button's text is cut.
/// </summary>
public static class ActionRowLayout
{
    private enum Step
    {
        Shorten,
        DropText,
        Leave,
    }

    /// <param name="width">The row's width.</param>
    /// <param name="spacing">Between two buttons.</param>
    /// <param name="more">More's width.</param>
    /// <param name="hasOwnLines">More has lines of its own, so it shows also when everything fits.</param>
    /// <param name="slots">The buttons, from the left.</param>
    public static ActionRowPlan Compute(double width, double spacing, double more, bool hasOwnLines, IReadOnlyList<ActionSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var forms = new ActionForm[slots.Count];
        var left = new bool[slots.Count];
        if (!Fits())
        {
            Array.Fill(forms, ActionForm.NoKeys);
            var cut = new Stack<(int Index, ActionForm Before)>();
            foreach (var (index, step) in Steps(slots))
            {
                if (Fits())
                {
                    break;
                }

                switch (step)
                {
                    case Step.Leave:
                        left[index] = true;
                        break;
                    case Step.DropText:
                        cut.Push((index, forms[index]));
                        forms[index] = ActionForm.Icon;
                        break;
                    case Step.Shorten when forms[index] != ActionForm.Icon:
                        cut.Push((index, forms[index]));
                        forms[index] = ActionForm.Compact;
                        break;
                }
            }

            while (cut.TryPop(out var words))
            {
                var now = forms[words.Index];
                forms[words.Index] = words.Before;
                if (!Fits())
                {
                    forms[words.Index] = now;
                    break;
                }
            }
        }

        var over = Math.Max(0, Used() - width);
        var places = slots.Select((slot, i) => new ActionPlace(
            forms[i],
            left[i] ? 0 : Math.Max(0, slot.Width(forms[i]) - (i == 0 ? over : 0)),
            left[i]));
        return new ActionRowPlan([.. places], ShowsMore());

        bool ShowsMore() => hasOwnLines || left.Contains(true);

        bool Fits() => Used() <= width;

        double Used()
        {
            var sum = slots.Select((slot, i) => left[i] ? 0 : slot.Width(forms[i])).Sum();
            var parts = left.Count(gone => !gone) + (ShowsMore() ? 1 : 0);
            return sum + (ShowsMore() ? more : 0) + (Math.Max(0, parts - 1) * spacing);
        }
    }

    // The steps in the order they are taken: the stated ones by their number, then the others, from the right.
    private static IEnumerable<(int Index, Step Step)> Steps(IReadOnlyList<ActionSlot> slots) =>
        slots.SelectMany((slot, i) => new[]
            {
                (Index: i, Step: Step.Shorten, Order: slot.Shortens, Taken: true),
                (Index: i, Step: Step.DropText, Order: slot.DropsText, Taken: slot.DropsText > 0),
                (Index: i, Step: Step.Leave, Order: slot.Leaves, Taken: i > 0),
            })
            .Where(s => s.Taken)
            .OrderBy(s => s.Order > 0 ? s.Order : int.MaxValue)
            .ThenBy(s => s.Step)
            .ThenByDescending(s => s.Index)
            .Select(s => (s.Index, s.Step));
}
