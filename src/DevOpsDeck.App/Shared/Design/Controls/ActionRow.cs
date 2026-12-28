using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>A button an <see cref="ActionRow"/> can shorten or put in More.</summary>
internal interface IActionRowItem
{
    /// <summary>What stands in it.</summary>
    ActionFace Face { get; }

    /// <summary>Its lines while it is in More: everything it offers.</summary>
    IReadOnlyList<MenuEntry> Entries { get; }

    /// <summary>Why it is off, for its tooltip.</summary>
    string? Reason { get; }
}

/// <summary>
/// A pane's one row of buttons (<see cref="ActionButton"/>, <see cref="ActionMenuButton"/>) and More at its end. What does
/// not fit goes to More, never to a second line, so every action is in the row or in More. The keys go first, then each
/// button gives way at the step the view states for it (<see cref="ShortensProperty"/>, <see cref="DropsTextProperty"/>,
/// <see cref="LeavesProperty"/>; <see cref="ActionRowLayout"/> is the rule). The first button and More stay.
/// <para>One with <c>ActionRow.IsAtEnd="True"</c> stands at the row's right end, after More on screen, and Tab reaches it after
/// More.</para>
/// <para>A button that does not apply is left out with <c>ActionRow.IsOffered="False"</c>, never with <c>IsVisible</c>: the
/// row hides and shows its buttons itself.</para>
/// </summary>
public class ActionRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        StackPanel.SpacingProperty.AddOwner<ActionRow>();

    public static readonly StyledProperty<double> LineSpacingProperty =
        AvaloniaProperty.Register<ActionRow, double>(nameof(LineSpacing));

    public static readonly StyledProperty<IReadOnlyList<MenuEntry>?> MoreProperty =
        AvaloniaProperty.Register<ActionRow, IReadOnlyList<MenuEntry>?>(nameof(More));

    public static readonly StyledProperty<string?> NoteProperty =
        AvaloniaProperty.Register<ActionRow, string?>(nameof(Note));

    public static readonly StyledProperty<string?> ReasonProperty =
        AvaloniaProperty.Register<ActionRow, string?>(nameof(Reason));

    /// <summary>Whether the button applies now; false leaves it out of the row and of More.</summary>
    public static readonly AttachedProperty<bool> IsOfferedProperty =
        AvaloniaProperty.RegisterAttached<ActionRow, Control, bool>("IsOffered", true);

    /// <summary>Whether the button stands at the row's right end, after More (a quiet choice of how the pane looks).</summary>
    public static readonly AttachedProperty<bool> IsAtEndProperty =
        AvaloniaProperty.RegisterAttached<ActionRow, Control, bool>("IsAtEnd");

    /// <summary>The step at which the button takes its short text (1 first); 0: before anything without a step leaves.</summary>
    public static readonly AttachedProperty<int> ShortensProperty =
        AvaloniaProperty.RegisterAttached<ActionRow, Control, int>("Shortens");

    /// <summary>The step at which only the button's icon stays; 0: never.</summary>
    public static readonly AttachedProperty<int> DropsTextProperty =
        AvaloniaProperty.RegisterAttached<ActionRow, Control, int>("DropsText");

    /// <summary>The step at which the button goes to More; 0: after every stated step, from the right.</summary>
    public static readonly AttachedProperty<int> LeavesProperty =
        AvaloniaProperty.RegisterAttached<ActionRow, Control, int>("Leaves");

    /// <summary>What the row's actions are about (the item's id): when it changes, an open menu closes and does nothing.</summary>
    public static readonly StyledProperty<object?> SubjectProperty =
        ActionMenuButton.SubjectProperty.AddOwner<ActionRow>();

    private readonly ActionMenuButton _more = new() { Text = "More" };
    private readonly TextBlock _note = NewLine();
    private readonly TextBlock _reason = NewLine();
    private bool _noteIsBeside;

    static ActionRow()
    {
        AffectsMeasure<ActionRow>(SpacingProperty, LineSpacingProperty, MoreProperty);
        AffectsParentMeasure<ActionRow>(IsOfferedProperty, ShortensProperty, DropsTextProperty, LeavesProperty);
        AffectsParentArrange<ActionRow>(IsAtEndProperty);
        NoteProperty.Changed.AddClassHandler<ActionRow>((row, _) => SetLine(row._note, row.Note));
        ReasonProperty.Changed.AddClassHandler<ActionRow>((row, _) => SetLine(row._reason, row.Reason));
        SubjectProperty.Changed.AddClassHandler<ActionRow>((row, _) =>
        {
            foreach (var menu in row.Children.OfType<ActionMenuButton>().Append(row._more))
            {
                menu.Subject = row.Subject;
            }
        });
    }

    public ActionRow()
    {
        _more.EntriesOnOpen = () => MoreEntries;

        // After the children, which the view gives: Tab reaches More last.
        foreach (var part in new Control[] { _more, _note, _reason })
        {
            LogicalChildren.Add(part);
            VisualChildren.Add(part);
        }

        Children.CollectionChanged += (_, e) =>
        {
            foreach (var item in e.NewItems?.OfType<IActionRowItem>() ?? [])
            {
                item.Face.HasQuietKeys = true;
                if (item is ActionMenuButton menu)
                {
                    menu.Subject = Subject;
                }

                if (item is ActionButton button)
                {
                    ActionTips.Attach(button, () => button.Action?.ToolTip ?? button.Text, () => item.Reason);
                }
            }
        };
    }

    /// <summary>Between two buttons.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Between the row and the lines under it.</summary>
    public double LineSpacing
    {
        get => GetValue(LineSpacingProperty);
        set => SetValue(LineSpacingProperty, value);
    }

    /// <summary>What the row's actions are about: the item's id.</summary>
    public object? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <summary>The pane's own lines in More, in any order: Copy and Open in browser come last on every pane.</summary>
    public IReadOnlyList<MenuEntry>? More
    {
        get => GetValue(MoreProperty);
        set => SetValue(MoreProperty, value);
    }

    /// <summary>A few muted words at the row's right end, under it where there is no room beside the buttons.</summary>
    public string? Note
    {
        get => GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    /// <summary>Why the first button is off, under the row: a button that is off gives a keyboard no tooltip.</summary>
    public string? Reason
    {
        get => GetValue(ReasonProperty);
        set => SetValue(ReasonProperty, value);
    }

    /// <summary>The buttons in the row now, from the left, without More.</summary>
    public IReadOnlyList<Control> Shown => [.. Children.Where(c => c.IsVisible)];

    /// <summary>What More holds now.</summary>
    public IReadOnlyList<MenuEntry> MoreEntries =>
        MenuEntry.More(MenuEntry.Join(Offered().Where(c => !c.IsVisible).OfType<IActionRowItem>().Select(i => i.Entries)), More ?? []);

    /// <summary>The button at the row's end.</summary>
    internal ActionMenuButton MoreButton => _more;

    public static bool GetIsOffered(Control control) => Checked(control).GetValue(IsOfferedProperty);

    public static void SetIsOffered(Control control, bool value) => Checked(control).SetValue(IsOfferedProperty, value);

    public static bool GetIsAtEnd(Control control) => Checked(control).GetValue(IsAtEndProperty);

    public static void SetIsAtEnd(Control control, bool value) => Checked(control).SetValue(IsAtEndProperty, value);

    public static int GetShortens(Control control) => Checked(control).GetValue(ShortensProperty);

    public static void SetShortens(Control control, int value) => Checked(control).SetValue(ShortensProperty, value);

    public static int GetDropsText(Control control) => Checked(control).GetValue(DropsTextProperty);

    public static void SetDropsText(Control control, int value) => Checked(control).SetValue(DropsTextProperty, value);

    public static int GetLeaves(Control control) => Checked(control).GetValue(LeavesProperty);

    public static void SetLeaves(Control control, int value) => Checked(control).SetValue(LeavesProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        // The parts are placed again after every measure (see TitleFirstRowPanel).
        InvalidateArrange();

        PutMoreBeforeTheEnd();
        var width = availableSize.Width;
        var focused = Children.FirstOrDefault(c => c.IsKeyboardFocusWithin);
        var offered = Offered().ToList();
        foreach (var child in Children.Except(offered))
        {
            child.IsVisible = false;
        }

        // A hidden button has no size, so what went to More is shown while it is measured.
        foreach (var child in offered.Append(_more))
        {
            child.IsVisible = true;
            child.Measure(Size.Infinity);
        }

        var plan = ActionRowLayout.Compute(width, Spacing, _more.DesiredSize.Width, More is { Count: > 0 }, [.. offered.Select(Slot)]);
        for (var i = 0; i < offered.Count; i++)
        {
            var (child, place) = (offered[i], plan.Places[i]);
            child.IsVisible = !place.InMore;
            if (child.IsVisible)
            {
                SetForm(child, place.Form);
                child.Measure(new Size(place.Width, double.PositiveInfinity));
            }
        }

        _more.IsVisible = plan.ShowsMore;
        if (focused is { IsVisible: false })
        {
            // The button with the keyboard went to More: the keyboard goes with it.
            Dispatcher.UIThread.Post(() => _more.FocusOpener());
        }

        var row = RowSize();
        _note.Measure(Size.Infinity);
        var beside = _note.DesiredSize.Width > 0 ? row.Width + (2 * Spacing) + _note.DesiredSize.Width : 0;
        _noteIsBeside = beside > 0 && beside <= width;
        if (!_noteIsBeside)
        {
            _note.Measure(new Size(width, double.PositiveInfinity));
        }

        _reason.Measure(new Size(width, double.PositiveInfinity));
        var under = Under().ToList();
        return new Size(
            Math.Min(width, under.Select(l => l.DesiredSize.Width).Append(row.Width).Append(_noteIsBeside ? beside : 0).Max()),
            row.Height + under.Sum(l => l.DesiredSize.Height + LineSpacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var height = RowSize().Height;
        var x = 0.0;
        foreach (var part in Parts().Where(p => !GetIsAtEnd(p)))
        {
            var size = part.DesiredSize;
            part.Arrange(new Rect(x, 0, size.Width, height));
            x += size.Width + Spacing;
        }

        var right = finalSize.Width;
        if (_noteIsBeside)
        {
            var size = _note.DesiredSize;
            right -= size.Width;
            _note.Arrange(new Rect(right, (height - size.Height) / 2, size.Width, size.Height));
            right -= 2 * Spacing;
        }

        var atEnd = Parts().Where(GetIsAtEnd).ToList();
        x = Math.Max(x, right - atEnd.Sum(p => p.DesiredSize.Width) - (Math.Max(0, atEnd.Count - 1) * Spacing));
        foreach (var part in atEnd)
        {
            var size = part.DesiredSize;
            part.Arrange(new Rect(x, 0, size.Width, height));
            x += size.Width + Spacing;
        }

        var y = height;
        foreach (var line in Under())
        {
            y += LineSpacing;
            line.Arrange(new Rect(0, y, finalSize.Width, line.DesiredSize.Height));
            y += line.DesiredSize.Height;
        }

        return finalSize;
    }

    // Tab goes by the order of the visual children, and More stands before the buttons at the row's end.
    private void PutMoreBeforeTheEnd()
    {
        if (Children.FirstOrDefault(GetIsAtEnd) is { } first && VisualChildren.IndexOf(first) is var at && at >= 0 && VisualChildren.IndexOf(_more) is var more && more > at)
        {
            VisualChildren.Move(more, at);
        }
    }

    private IEnumerable<Control> Offered() => Children.Where(GetIsOffered);

    private IEnumerable<Control> Parts() => Children.Append(_more).Where(c => c.IsVisible);

    private IEnumerable<TextBlock> Under()
    {
        if (!_noteIsBeside && _note.IsVisible)
        {
            yield return _note;
        }

        if (_reason.IsVisible)
        {
            yield return _reason;
        }
    }

    private Size RowSize()
    {
        var parts = Parts().Select(c => c.DesiredSize).ToList();
        return new Size(parts.Sum(s => s.Width) + (Math.Max(0, parts.Count - 1) * Spacing), parts.Select(s => s.Height).DefaultIfEmpty().Max());
    }

    // Its width in every form: what is round the face (padding, border, an arrow part) is the same in each. Whole pixels,
    // and one to spare, so a rounded width never cuts a text that fits.
    private static ActionSlot Slot(Control child)
    {
        if (child is not IActionRowItem item)
        {
            var fixedWidth = child.DesiredSize.Width;
            return new ActionSlot(fixedWidth, fixedWidth, fixedWidth, fixedWidth, 0, 0, GetLeaves(child));
        }

        var face = item.Face;
        var around = Math.Floor(child.DesiredSize.Width - face.WidthIn(face.Form));
        double In(ActionForm form) => around + Math.Ceiling(face.WidthIn(form)) + 1;
        return new ActionSlot(
            In(ActionForm.Full), In(ActionForm.NoKeys), In(ActionForm.Compact), In(ActionForm.Icon), GetShortens(child), GetDropsText(child), GetLeaves(child));
    }

    // The face is deep in the button: each control between is told, or it would answer with the size it had.
    private void SetForm(Control child, ActionForm form)
    {
        if (child is IActionRowItem item && item.Face.Form != form)
        {
            item.Face.Form = form;
            for (Visual? part = item.Face; part is not null && part != this; part = part.GetVisualParent())
            {
                (part as Layoutable)?.InvalidateMeasure();
            }
        }
    }

    private static TextBlock NewLine()
    {
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        line.Classes.AddRange(["small", "muted"]);
        return line;
    }

    private static void SetLine(TextBlock line, string? text)
    {
        line.Text = text;
        line.IsVisible = !string.IsNullOrEmpty(text);
    }

    private static Control Checked(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control;
    }
}
