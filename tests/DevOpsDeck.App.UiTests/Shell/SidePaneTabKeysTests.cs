using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>Enter, Space and Delete on an item tab of the side pane that has the keyboard focus, in the real window.</summary>
public class SidePaneTabKeysTests
{
    private static readonly string[] _manyItems = ["4150", "4101", "4110", "4112", "4130", "4131"];

    [Test]
    [Arguments(Key.Enter)]
    [Arguments(Key.Space)]
    public async Task A_key_on_another_items_tab_shows_that_item(Key key)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            var first = shell.OpenBeside(new ItemRef(WorkItemsFeature.ItemKind, "4150"))!;
            var second = shell.OpenBeside(new ItemRef(PullRequestsFeature.ItemKind, "4760"))!;
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var tab = window.GetVisualDescendants().OfType<ItemTab>().Single(t => t.Label == first.ShortLabel);
            tab.Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            Keys.Press(window, key, RawInputModifiers.None);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            if (!ReferenceEquals(shell.SidePane.ActiveTab, first))
            {
                found.Add($"{key} on {first.Name}'s tab left {second.Name} shown");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Enter_on_the_more_tabs_button_opens_its_menu()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            foreach (var id in _manyItems)
            {
                shell.OpenBeside(new ItemRef(WorkItemsFeature.ItemKind, id));
            }

            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var more = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Overflow" && b.IsEffectivelyVisible);
            var clicks = 0;
            more.Click += (_, _) => clicks++;
            more.Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (clicks != 1)
            {
                found.Add($"Enter on \"{more.Content}\" clicked it {clicks} times");
            }
        });

        await Assert.That(problems).IsEmpty();
    }
}
