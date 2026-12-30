using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>How viewed marks show: over the changed files, on each of them and in a file.</summary>
internal static class ViewedViews
{
    public const string Changed = "Changed since you viewed it";

    private const double Box = 24;

    /// <summary>"3 of 9 viewed" with its bar, and the switch that leaves the viewed ones out.</summary>
    internal static Control Head(PullRequestMarks marks, IReadOnlyList<ChangedFile> files)
    {
        var viewed = marks.CountViewed(files);
        var bar = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(viewed, GridUnitType.Star), new ColumnDefinition(files.Count - viewed, GridUnitType.Star) },
            Height = 5,
        };
        var rest = new Border { CornerRadius = new CornerRadius(3) }.Token(Border.BackgroundProperty, "Border.Subtle");
        Grid.SetColumnSpan(rest, 2);
        bar.Children.Add(rest);
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(3) }.Token(Border.BackgroundProperty, "Accent"));

        var words = Ui.Column(Sizes.SmallGap, Ui.Text($"{viewed} of {files.Count} viewed", bold: true), bar);
        words.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Edge };
        grid.Children.Add(words);
        grid.Children.Add(Ui.Chip("Hide viewed", marks.HideViewed, marks.ToggleHideViewed).At(column: 1));
        return new Border { Child = grid, Padding = new Thickness(Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    /// <summary>A file's row with its box at the end, which a tap marks without opening the file.</summary>
    internal static Control WithBox(Control row, PullRequestMarks marks, ChangedFile file)
    {
        var viewed = marks.IsViewed(file);
        var circle = new Border
        {
            Width = Box,
            Height = Box,
            CornerRadius = new CornerRadius(Box / 2),
            BorderThickness = new Thickness(viewed ? 0 : 1.5),
            Child = viewed ? Ui.Icon("Icon.Check", Sizes.SmallIcon, "Text.OnAccent") : null,
        }.Token(Border.BorderBrushProperty, "Text.Muted").Token(Border.BackgroundProperty, viewed ? "Accent" : "Surface.Panel");
        var box = Ui.Flat(circle, () => marks.Set(file, !viewed), viewed ? $"{file.Name} is viewed. Mark it as not viewed" : $"Mark {file.Name} as viewed");
        box.HorizontalAlignment = HorizontalAlignment.Right;
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(0, 0, Sizes.SmallGap, 0);
        return new Grid { Children = { row, box } };
    }

    /// <summary>The line in place of the files that are left out, or null.</summary>
    internal static Control? Hidden(PullRequestMarks marks, IReadOnlyList<ChangedFile> files) =>
        marks.HideViewed && marks.CountViewed(files) is var hidden and > 0
            ? Ui.Padded(Ui.Small(hidden == files.Count ? "Every file is viewed." : $"{WordText.Count(hidden, "viewed file is", "viewed files are")} hidden"), Sizes.IconGap, Sizes.Edge)
            : null;

    /// <summary>
    /// What a file offers: marking it and going to the next one that is not viewed; a viewed one can be marked as not
    /// viewed.
    /// </summary>
    internal static ViewedTool Of(PullRequestMarks marks, IReadOnlyList<ChangedFile> files, ChangedFile file, Action<string> open)
    {
        if (marks.IsViewed(file))
        {
            return new("Mark as not viewed", true, () => marks.Set(file, false));
        }

        var next = marks.NextNotViewed(files, file.Path);
        return new(next is null ? "Mark as viewed" : "Viewed, next file", false, () =>
        {
            marks.Set(file, true);
            if (next is not null)
            {
                open(next.Path);
            }
        });
    }

    /// <summary>The button under a file, where the bar is not in one row.</summary>
    internal static Control Button(ViewedTool tool)
    {
        var button = tool.IsViewed ? Ui.Secondary(tool.Name, tool.Run) : Ui.Primary(tool.Name, tool.Run, icon: "Icon.Check");
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new Border { Child = button, Padding = new Thickness(Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Panel");
    }
}
