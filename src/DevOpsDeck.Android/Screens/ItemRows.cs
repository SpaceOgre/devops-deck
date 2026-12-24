using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The rows of pull requests and work items, the same in every list. A tap opens the item here.</summary>
internal static class ItemRows
{
    internal static Control PullRequest(Shell shell, PhoneSession session, PullRequestRow pr, bool withAuthor)
    {
        var second = Ui.Wrapped(Ui.Small($"!{pr.Id}"), withAuthor ? Ui.Person(session.Pictures, pr.Person, pr.Repository) : Ui.Small(pr.Repository, "Text.Secondary"));
        if (pr.Badge is { } badge)
        {
            second.Children.Add(Ui.Badge(badge, pr.BadgeStatus));
        }

        var icon = pr.Status == StatusKind.Neutral ? Ui.Icon("Icon.PullRequest") : Ui.StatusIcon(pr.Status);
        return Ui.ListRow(icon, Ui.Text(pr.Title, bold: true), second, $"Pull request {pr.Id}, {pr.Title}, by {pr.Author} in {pr.Repository}{(pr.Badge is null ? null : ", " + pr.Badge)}",
            () => shell.Navigation.Push(new PullRequestScreen(pr.Id)));
    }

    /// <param name="shell">The shell.</param>
    /// <param name="item">The work item.</param>
    /// <param name="withType">Its number has its type's name before it: where work items of any type are linked.</param>
    internal static Control WorkItem(Shell shell, WorkItemRow item, bool withType = false) =>
        Ui.ListRow(TypeIcon(item), Ui.Text(item.Title), Ui.Wrapped(Ui.Small(withType ? $"{item.Type} {Ui.Count(item.Id)}" : Ui.Count(item.Id)), Ui.Badge(item.State, item.Status)),
            $"{item.Type} {item.Id}, {item.Title}, {item.State}", () => Open(shell, item));

    /// <summary>A work item of a version, further in when it belongs to the one above it.</summary>
    internal static Control OfRelease(Shell shell, ReleaseItem item)
    {
        var (row, second) = (item.Item, Ui.Wrapped(Ui.Small(Ui.Count(item.Item.Id)), Ui.Badge(item.Item.State, item.Item.Status)));
        if (item.Note is { } note)
        {
            second.Children.Add(Ui.Small(note));
        }

        // One that is only there for what is under it is quieter than those the version has.
        var isQuiet = item.IsUnder || item.Note is not null;
        var drawn = Ui.ListRow(TypeIcon(row, item.IsUnder ? Sizes.SmallIcon : Sizes.Icon), Ui.Text(row.Title, colour: isQuiet ? "Text.Secondary" : "Text.Primary"), second,
            string.Join(", ", new[] { $"{row.Type} {row.Id}", row.Title, row.State, item.Note }.OfType<string>()), () => Open(shell, row));
        drawn.Margin = new Thickness(item.IsUnder ? Sizes.Icon + Sizes.IconGap : 0, 0, 0, 0);
        return drawn;
    }

    /// <summary>A pull request linked to a work item; one of another project opens in the browser, and shows that it does.</summary>
    internal static Control Linked(Shell shell, LinkedPullRequestRow pr)
    {
        var second = Ui.Wrapped(Ui.Small($"!{pr.Id}"));
        if (pr.State is { } state)
        {
            second.Children.Add(Ui.Badge(state, pr.Status));
        }

        if (pr.Browser is not null)
        {
            second.Children.Add(Ui.Icon("Icon.External", Sizes.SmallIcon, "Text.Muted"));
        }

        return Ui.ListRow(Ui.Icon("Icon.PullRequest"), Ui.Text(pr.Title, colour: pr.State is null ? "Text.Secondary" : "Text.Primary"), second,
            $"Pull request {pr.Id}, {pr.Title}{(pr.State is null ? null : ", " + pr.State)}", () =>
            {
                if (pr.Browser is { } address)
                {
                    shell.OpenInBrowser(address);
                }
                else
                {
                    shell.Navigation.Push(new PullRequestScreen(pr.Id));
                }
            });
    }

    /// <summary>A row of a sprint: a story with who has it and what is done, or a task or bug under it, further in.</summary>
    /// <param name="shell">The shell.</param>
    /// <param name="session">The connection.</param>
    /// <param name="row">The row.</param>
    /// <param name="withPerson">A task says who has it: not where all of them are the same person's.</param>
    internal static Control Sprint(Shell shell, PhoneSession session, SprintRow row, bool withPerson)
    {
        var item = row.Item;
        var name = string.Join(", ", new[]
        {
            $"{item.Type} {item.Id}", item.Title, item.State, row.Person?.Name ?? "nobody has it", row.Progress, row.Note,
        }.OfType<string>());
        if (row.Kind == WorkItemRowKind.Child)
        {
            var child = Ui.ListRow(TypeIcon(item, Sizes.SmallIcon), Ui.Text(item.Title, colour: "Text.Secondary"), UnderTask(item, withPerson ? row.Person?.Name : null), name, () => Open(shell, item));
            child.Margin = new Thickness(Sizes.Icon + Sizes.IconGap, 0, 0, 0);
            return child;
        }

        var second = Ui.Wrapped(Ui.Small(Ui.Count(item.Id)));
        if (row.Person is { } person)
        {
            second.Children.Add(Ui.Person(session.Pictures, person));
        }

        if (row.Progress is { } progress)
        {
            second.Children.Add(Ui.Small(progress, "Text.Secondary"));
        }

        second.Children.Add(Ui.Badge(item.State, item.Status));
        if (row.Note is { } note)
        {
            second.Children.Add(Ui.Small(note));
        }

        // A story that is only there for what is under it is quieter than those that are meant.
        return Ui.ListRow(TypeIcon(item), Ui.Text(item.Title, colour: row.IsContext ? "Text.Secondary" : "Text.Primary", bold: !row.IsContext), second, name, () => Open(shell, item));
    }

    // One line: a long name is cut, not the state after it.
    private static DockPanel UnderTask(WorkItemRow item, string? person)
    {
        var line = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, HorizontalSpacing = Sizes.SmallGap };
        var id = Ui.Small(Ui.Count(item.Id));
        var state = Ui.Small($"· {item.State}");
        DockPanel.SetDock(id, Dock.Left);
        DockPanel.SetDock(state, Dock.Right);
        line.Children.Add(id);
        line.Children.Add(state);
        line.Children.Add(Ui.Text(person is null ? string.Empty : $"· {person}", TextSize.Small, "Text.Muted", wrap: false));
        line.Children[2].IsVisible = person is not null;
        return line;
    }

    private static void Open(Shell shell, WorkItemRow item) => shell.Navigation.Push(new WorkItemScreen(item.Id));

    /// <summary>A work item's type and number for the bar over its page. A long type is cut, not the number after it.</summary>
    /// <param name="type">The type's name.</param>
    /// <param name="id">The number.</param>
    /// <param name="item">The work item, or null while it is not known: the icon is then the one of a type without its own.</param>
    internal static Control TypeAndNumber(string type, int id, WorkItemRow? item)
    {
        var icon = item is null ? Ui.Icon(WorkItemRules.IconKey(type)) : TypeIcon(item);
        var name = Ui.Text(type, TextSize.Type, bold: true, wrap: false);
        var number = Ui.Text(Ui.Count(id), TextSize.Number, "Text.Muted", wrap: false);
        icon.Margin = new Thickness(0, 0, Sizes.SmallGap, 0);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        return new SpokenLine { HorizontalAlignment = HorizontalAlignment.Left, HorizontalSpacing = Sizes.Gap, Children = { icon, number, name } }.Named($"{type} {id}");
    }

    /// <summary>The icon of a work item's type, as far as it is known.</summary>
    internal static Viewbox TypeIcon(Phone.WorkItems.WorkItemPage page) =>
        page.Shown is { } item ? TypeIcon(item) : Ui.Icon(WorkItemRules.IconKey(page.TypeName));

    private static Viewbox TypeIcon(WorkItemRow item, double size = Sizes.Icon) =>
        Ui.Icon(item.Icon, size, brush: Color.TryParse(item.TypeColour, out var colour) ? new SolidColorBrush(colour) : null);
}
