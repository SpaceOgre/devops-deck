using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The states a work item can be moved to: those of its type, in Azure DevOps' order and with its colours.</summary>
internal sealed class StateSheetView : SheetView
{
    private readonly WorkItemPage _page;
    private readonly StateChanges _states;

    internal StateSheetView(Shell shell, PhoneSession session, int id)
        : base(shell, "Change status")
    {
        (_page, _states) = (session.WorkItem(id), session.States);
        _page.Changed += Draw;
        _states.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is StateSheet { Id: var id } && id == _page.Id;

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _states.Changed -= Draw;
    }

    private void Draw()
    {
        var choices = _states.ChoicesOf(_page);
        Fill(Rows, choices.Count == 0
            ? [Line(_states.WhyNone(_page))]
            : [.. choices.Select(Row)]);
    }

    private Control Row(StateChoice choice)
    {
        var (name, move) = (choice.State.Name, choice.Move);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = Sizes.IconGap };
        var mark = Ui.Icon("Icon.Check", colour: "Text.Accent");
        mark.Opacity = move is null ? 1 : 0;
        grid.Children.Add(mark);
        var dot = new Border { Width = Sizes.Dot, Height = Sizes.Dot, CornerRadius = new(Sizes.Dot / 2), VerticalAlignment = VerticalAlignment.Center };

        // A state can be as white as the sheet.
        dot.BorderThickness = new(0.5);
        dot.Token(Border.BorderBrushProperty, "Border.Strong");
        dot.Background = Color.TryParse(choice.Colour, out var colour) ? new SolidColorBrush(colour) : null;
        grid.Children.Add(dot.At(column: 1));
        grid.Children.Add(Ui.Badge(name, choice.Status).At(column: 2));
        if (move?.AsksFirst == true)
        {
            var note = Ui.Small("asks first");
            note.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(note.At(column: 3));
        }

        return Ui.RowOf(grid, move is null ? $"{name}, the status now" : move.AsksFirst ? $"{name}, asks first" : name, () =>
        {
            Close();
            if (move is not null)
            {
                _ = _states.TapAsync(move);
            }
        });
    }
}

/// <summary>The question before a change that has no quick way back.</summary>
internal sealed class StateAskView : SheetView
{
    private readonly StateMove _move;

    internal StateAskView(Shell shell, StateChanges states, StateMove move)
        : base(shell, move.Question)
    {
        _move = move;
        var cancel = Ui.Secondary("Cancel", Close);
        cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        Fill(Rows, Ui.Padded(Ui.Text(move.Words), Sizes.Gap));

        // The sheet closes when it is not asked any more, which a tap makes it.
        var confirm = Ui.Primary(move.Confirm, () => _ = states.ConfirmAsync(move));
        Foot.Child = Ui.Padded(Ui.Column(Sizes.Gap, confirm, cancel), Sizes.IconGap, Sizes.IconGap);
    }

    internal override bool IsOf(Screen screen) => screen is StateAskSheet { Move: var move } && move == _move;
}
