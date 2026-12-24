using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The rows of runs and approvals, the same in every list. A tap opens the run here.</summary>
internal static class RunRows
{
    internal static Control Run(Shell shell, PhoneSession session, RunRow run)
    {
        // A running one says how long it has run; a finished one how long ago that was.
        Control second = run.At is { } at
            ? new AgeText(at, session.Time, age => $"{run.Branch}, {(run.IsActive || age == "now" ? age : $"{age} ago")}", "Text.Secondary")
            : Ui.Small(run.Branch, "Text.Secondary");
        if (run.Note is { } note)
        {
            second = Ui.Column(Sizes.SmallGap, second, Ui.Small(note, Colour(run.NoteStatus)));
        }

        return Ui.ListRow(Ui.StatusIcon(run.Status), Ui.Text(run.Pipeline, bold: true), second,
            string.Join(", ", new[] { run.Pipeline, run.Branch, run.State, run.Note }.OfType<string>().Distinct()), () => shell.Navigation.Push(new RunScreen(run.Id)));
    }

    internal static Control Approval(Shell shell, PhoneSession session, ApprovalRow approval)
    {
        var who = string.Join(", ", new[] { approval.Stage, approval.By }.OfType<string>());
        var before = who.Length > 0 ? $"{who}, " : string.Empty;
        Control? second = approval.Since is { } since ? new AgeText(since, session.Time, age => before + (age == "now" ? "just now" : $"{age} ago"), "Text.Secondary")
            : who.Length > 0 ? Ui.Small(who, "Text.Secondary") : null;
        return Ui.ListRow(Ui.StatusIcon(StatusKind.Waiting), Ui.Text(approval.Title, bold: true), second,
            $"Waits for your approval: {approval.Title}{(who.Length > 0 ? $", {who}" : null)}", approval.RunId is { } run ? () => shell.Navigation.Push(new RunScreen(run)) : null);
    }

    /// <summary>A box with a coloured edge: what one looks at first on a run's page.</summary>
    internal static Control Box(string title, IReadOnlyList<Control> lines, StatusKind status)
    {
        var words = Ui.Column(Sizes.SmallGap, Ui.Text(title, bold: true));
        words.Children.AddRange(lines);
        return new Border
        {
            Child = words,
            Margin = new Thickness(Sizes.Edge, Sizes.Gap),
            Padding = new Thickness(Sizes.IconGap),
            CornerRadius = new CornerRadius(Sizes.SmallRadius),
            BorderThickness = new Thickness(Sizes.BoxEdge, 0, 0, 0),
        }.Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, Colour(status));
    }

    internal static string Colour(StatusKind status) => status == StatusKind.Neutral ? "Text.Secondary" : $"Status.{status}.Foreground";
}
