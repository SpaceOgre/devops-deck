using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>An item named by kind, id and, for another project than the first, its project.</summary>
public class ItemRefTests
{
    private const string Project = "5a3c1e00000040008000000000000101";

    [Test]
    [Arguments("workitem:4102", "workitem:4102", null)]
    [Arguments("workitem:4102@" + Project, "workitem:4102", Project)]
    [Arguments(" workitem : 4102 @ " + Project, "workitem:4102", Project)]
    public async Task It_is_read_and_written_the_same(string text, string inProject, string? project)
    {
        await Assert.That(ItemRef.TryParse(text, out var item)).IsTrue();
        await Assert.That(item.InProject).IsEqualTo(inProject);
        await Assert.That(item.Project?.ToString("N")).IsEqualTo(project);
        await Assert.That(ItemRef.TryParse(item.ToString(), out var again)).IsTrue();
        await Assert.That(again).IsEqualTo(item);
    }

    [Test]
    [Arguments("workitem:4102@")]
    [Arguments("workitem:4102@Sample Project")]
    [Arguments("workitem:@" + Project)]
    [Arguments("workitem:")]
    [Arguments(null)]
    public async Task A_project_that_is_no_id_is_no_item(string? text) =>
        await Assert.That(ItemRef.TryParse(text, out _)).IsFalse();

    [Test]
    public async Task An_item_of_the_first_project_names_none_and_another_ones_is_another_item()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var projects = test.Services.Connection.Projects;

        var first = projects[0].Item("pullrequest", "4821");
        var second = projects[1].Item("pullrequest", "4821");

        await Assert.That(first).IsEqualTo(PullRequestItemTab.RefOf(4821));
        await Assert.That(first.ToString()).IsEqualTo("pullrequest:4821");
        await Assert.That(second).IsNotEqualTo(first);
        await Assert.That(test.Services.Connection.Of(first)).IsSameReferenceAs(projects[0]);
        await Assert.That(test.Services.Connection.Of(second)).IsSameReferenceAs(projects[1]);
        await Assert.That(test.Services.Connection.Of(second with { Project = Guid.NewGuid() })).IsNull();
    }
}
