using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Lists;

public class SelectionLoadTests
{
    [Test]
    public async Task A_load_shows_loading_then_applies_its_value()
    {
        using var load = new SelectionLoad();
        var answer = new TaskCompletionSource<int>();
        var applied = new List<int>();

        load.Start(_ => answer.Task, applied.Add, "Could not load the commits");
        await Assert.That(load.IsLoading).IsTrue();
        answer.SetResult(3);
        await load.Loaded;

        await Assert.That(load.IsLoading).IsFalse();
        await Assert.That(load.Error).IsNull();
        await Assert.That(applied).IsEquivalentTo([3]);
    }

    [Test]
    public async Task A_failure_shows_its_safe_message_after_the_failure_line()
    {
        using var load = new SelectionLoad();
        var applied = 0;

        load.Start<int>(_ => throw new AdoApiException(AdoErrorKind.NotFound, "Azure DevOps could not find it."), _ => applied++, "Could not load the comments");
        await load.Loaded;

        await Assert.That(load.Error).IsEqualTo("Could not load the comments: Azure DevOps could not find it.");
        await Assert.That(load.IsLoading).IsFalse();
        await Assert.That(applied).IsEqualTo(0);
    }

    [Test]
    public async Task A_new_selection_stops_the_load_before_it_so_its_answer_is_never_applied()
    {
        using var load = new SelectionLoad();
        var first = new TaskCompletionSource<string>();
        var applied = new List<string>();

        load.Start(ct => first.Task.WaitAsync(ct), applied.Add, "Could not load");
        var firstLoaded = load.Loaded;
        load.Start(_ => Task.FromResult("second"), applied.Add, "Could not load");
        await load.Loaded;
        first.SetResult("first");
        await firstLoaded;

        await Assert.That(applied).IsEquivalentTo(["second"]);
        await Assert.That(load.Error).IsNull();
    }
}
