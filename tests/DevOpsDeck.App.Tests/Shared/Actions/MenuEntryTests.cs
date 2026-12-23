using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>The lines of a pane's More and of a button's menu: their order, and what an action's line says.</summary>
public class MenuEntryTests
{
    [Test]
    public async Task More_has_what_did_not_fit_then_the_panes_own_then_copy_and_open_in_browser_last()
    {
        var more = MenuEntry.More(
            [Entry("autocomplete"), Entry("new-comment")],
            [Entry(MenuEntry.OpenAction), Entry("flag"), Entry(CopyActions.LinkName), Entry("mark-draft"), Entry(CopyActions.IdName)]);

        await Assert.That(more.Select(e => e.Name!)).IsEquivalentTo(
            ["autocomplete", "new-comment", "flag", "mark-draft", CopyActions.IdName, CopyActions.LinkName, MenuEntry.OpenAction],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(more.Where(e => e.StartsGroup).Select(e => e.Name!)).IsEquivalentTo(["flag", CopyActions.IdName]);
    }

    [Test]
    public async Task No_rule_stands_above_the_first_line()
    {
        await Assert.That(MenuEntry.More([], [Entry(MenuEntry.OpenAction)])[0].StartsGroup).IsFalse();
        await Assert.That(MenuEntry.More([Entry("reset") with { StartsGroup = true }], [])[0].StartsGroup).IsFalse();
        await Assert.That(MenuEntry.More([], [])).IsEmpty();
    }

    [Test]
    public async Task An_actions_line_has_its_label_key_and_the_reason_it_is_off()
    {
        var on = MenuEntry.For(Action("flag", "G", null));
        var off = MenuEntry.For(Action("mark-draft", "D", "Only its author can"));

        await Assert.That((on.Name, on.Text, on.Keys, on.Reason, on.CanRun)).IsEqualTo(("flag", "flag", "G", null, true));
        await Assert.That((off.Keys, off.Reason, off.CanRun)).IsEqualTo(("D", "Only its author can", false));
    }

    [Test]
    public async Task What_is_chosen_now_and_a_line_to_read_cannot_be_chosen()
    {
        await Assert.That((Entry("approve") with { IsCurrent = true }).CanRun).IsFalse();
        await Assert.That(new MenuEntry("Set by Alex Example").CanRun).IsFalse();
    }

    [Test]
    public async Task A_line_runs_with_its_buttons_parameter_and_not_while_its_button_is_off()
    {
        var ran = new List<string>();
        var command = new RelayCommand<string>(p => ran.Add(p!), p => p == "4101");
        var line = new MenuEntry("Open", command) { Parameter = "4101" };

        line.Run();
        (line with { IsOff = true }).Run();
        (line with { Parameter = "4102" }).Run();

        await Assert.That((line.CanRun, (line with { IsOff = true }).CanRun, (line with { Parameter = "4102" }).CanRun)).IsEqualTo((true, false, false));
        await Assert.That(ran).IsEquivalentTo(["4101"]);
    }

    [Test]
    public async Task A_button_with_several_lines_stands_between_rules()
    {
        var joined = MenuEntry.Join([[Entry("a")], [Entry("b"), Entry("c")], [Entry("d")], [Entry("e")]]);

        await Assert.That(string.Join(" ", joined.Select(e => (e.StartsGroup ? "|" : string.Empty) + e.Name))).IsEqualTo("a |b c |d e");
    }

    private static MenuEntry Entry(string name) => new(name, new RelayCommand(() => { })) { Name = name };

    private static BoundAction Action(string name, string key, string? reason) => new(
        new ActionDescriptor(name, name, name, key),
        () => reason is null ? ActionAvailability.Available : ActionAvailability.Unavailable(reason),
        () => Task.CompletedTask);
}
