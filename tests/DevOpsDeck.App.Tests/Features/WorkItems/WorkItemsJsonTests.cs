using System.Text.Json;
using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

public class WorkItemsJsonTests
{
    [Test]
    public async Task State_categories_are_cached_by_name_and_old_numbers_still_read()
    {
        var states = new WorkItemTypeStates("Task", [new WorkItemState("Removed", WorkItemStateCategory.Removed)]);

        var json = JsonSerializer.Serialize(states, WorkItemsJsonContext.Default.WorkItemTypeStates);
        var old = JsonSerializer.Deserialize(
            json.Replace("\"Category\":\"Removed\"", "\"Category\":5", StringComparison.Ordinal),
            WorkItemsJsonContext.Default.WorkItemTypeStates);

        await Assert.That(json).Contains("\"Category\":\"Removed\"");
        await Assert.That(old!.States[0].Category).IsEqualTo(WorkItemStateCategory.Removed);
    }

    [Test]
    public async Task A_state_colour_is_cached_and_states_cached_without_one_still_read()
    {
        var states = new WorkItemTypeStates("Task", [new WorkItemState("In review", WorkItemStateCategory.InProgress, "773b93")]);

        var json = JsonSerializer.Serialize(states, WorkItemsJsonContext.Default.WorkItemTypeStates);
        var back = JsonSerializer.Deserialize(json, WorkItemsJsonContext.Default.WorkItemTypeStates);
        var old = JsonSerializer.Deserialize(
            """{"Type":"Task","States":[{"Name":"Active","Category":"InProgress"}]}""",
            WorkItemsJsonContext.Default.WorkItemTypeStates);
        var oldList = JsonSerializer.Deserialize(
            """{"Sprints":[],"Items":[],"Parents":[],"States":[{"Type":"Task","States":[{"Name":"Active","Category":2}]}]}""",
            WorkItemsJsonContext.Default.WorkItemList);

        await Assert.That(back!.States[0].Color).IsEqualTo("773b93");
        await Assert.That(old!.States[0]).IsEqualTo(new WorkItemState("Active", WorkItemStateCategory.InProgress));
        await Assert.That(old.States[0].Color).IsNull();
        await Assert.That(oldList!.States[0].States[0].Color).IsNull();
        await Assert.That(oldList.States[0].States[0].Category).IsEqualTo(WorkItemStateCategory.InProgress);
    }

    [Test]
    public async Task A_type_colour_is_cached_and_an_entry_cached_before_it_reads_as_version_0()
    {
        var states = new WorkItemTypeStates("Bug", [], "CC293D", WorkItemTypeStates.CurrentVersion);

        var back = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(states, WorkItemsJsonContext.Default.WorkItemTypeStates),
            WorkItemsJsonContext.Default.WorkItemTypeStates);
        var old = JsonSerializer.Deserialize(
            """{"Type":"Bug","States":[{"Name":"New","Category":"Proposed"}]}""",
            WorkItemsJsonContext.Default.WorkItemTypeStates);

        await Assert.That(back!.Color).IsEqualTo("CC293D");
        await Assert.That(back.Version).IsEqualTo(1);
        await Assert.That(old!.Color).IsNull();
        await Assert.That(old.Version).IsEqualTo(0);
        await Assert.That(back.IsCurrent).IsTrue();
        await Assert.That(old.IsCurrent).IsFalse();
        // Written by a later version of the app, it may mean something else: read again too.
        await Assert.That((back with { Version = WorkItemTypeStates.CurrentVersion + 1 }).IsCurrent).IsFalse();
    }
}
