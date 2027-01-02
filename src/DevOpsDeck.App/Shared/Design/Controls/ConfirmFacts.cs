using Avalonia;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>What a <see cref="ConfirmDialog"/> says line by line, in a small table under its description; none: no table.</summary>
public sealed class ConfirmFacts : AvaloniaObject
{
    public static readonly AttachedProperty<IReadOnlyList<ActionFact>?> RowsProperty =
        AvaloniaProperty.RegisterAttached<ConfirmFacts, ConfirmDialog, IReadOnlyList<ActionFact>?>("Rows");

    private ConfirmFacts()
    {
    }

    public static IReadOnlyList<ActionFact>? GetRows(ConfirmDialog dialog) =>
        (dialog ?? throw new ArgumentNullException(nameof(dialog))).GetValue(RowsProperty);

    public static void SetRows(ConfirmDialog dialog, IReadOnlyList<ActionFact>? value) =>
        (dialog ?? throw new ArgumentNullException(nameof(dialog))).SetValue(RowsProperty, value);
}
