using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>
/// The head over the releases, as the desktop has it: the version of what comes next with what happens to it, a line on the
/// version in test and the calendar. It folds to its first line. Nothing depends on pointing at it: a tap on the calendar
/// writes under it what is there.
/// </summary>
internal static class ReleaseHeadBlock
{
    internal static Control Build(ReleaseHead head, ReleaseCalendar? calendar, IReadOnlyList<EnvironmentName> environments, bool isFolded, Action fold)
    {
        var version = Ui.Text(head.Version, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(version, 2);
        var words = Ui.Wrapped(version, Ui.Text(head.Event, TextSize.Large, bold: true));
        if (head.Date is { } date)
        {
            words.Children.Add(Ui.Small(date));
        }

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        top.Children.Add(words);
        if (calendar is not null)
        {
            var name = isFolded ? "Show the calendar" : "Hide the calendar";
            var button = Ui.Flat(Ui.Icon(isFolded ? "Icon.ChevronDown" : "Icon.ChevronUp", Sizes.BarIcon), fold, name);
            button.Width = button.Height = Sizes.Touch;
            button.Padding = default;
            top.Children.Add(button.At(column: 1));
        }

        var block = Ui.Column(Sizes.Gap, top);
        if (!isFolded)
        {
            if (head.Then is { } then)
            {
                block.Children.Add(Ui.Small(then, "Text.Secondary"));
            }

            if (calendar is not null)
            {
                var tip = Ui.Small(string.Empty, "Text.Secondary");
                tip.IsVisible = false;
                AutomationProperties.SetLiveSetting(tip, AutomationLiveSetting.Polite);
                block.Children.Add(new CalendarView(calendar, environments, said =>
                {
                    // The same again puts it away.
                    tip.IsVisible = !tip.IsVisible || tip.Text != said;
                    tip.Text = said;
                }));
                block.Children.Add(tip);
            }
        }

        return new Border { Child = block, Padding = new Thickness(Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }
}
