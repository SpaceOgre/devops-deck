using DevOpsDeck.App.Features.GitTags;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.GitTags;

public sealed class EarlierTagChoiceTests
{
    private const string Pattern = "v{major}.{minor}.{patch}";

    private static readonly string[] _tags = ["deploy-1", "nightly", "v2.7.0", "v2.7.2", "v2.8.0", "v2.9.0", "v3.0.0", "web-1"];

    private static async Task IsAsync(string name, string[] alike, string[] judged, string[]? tags = null, string? pattern = Pattern)
    {
        var choice = EarlierTagChoice.Of(name, tags ?? _tags, pattern);
        await Assert.That(choice.Alike).IsEquivalentTo(alike, CollectionOrdering.Matching);
        await Assert.That(choice.Judged).IsEquivalentTo(judged, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_version_is_compared_with_the_highest_three_and_the_one_below_it()
    {
        await IsAsync("v3.1.0", ["v3.0.0", "v2.9.0", "v2.8.0"], ["v3.0.0", "v2.9.0", "v2.8.0"]);
        await IsAsync("v2.7.3", ["v3.0.0", "v2.9.0", "v2.8.0"], ["v3.0.0", "v2.9.0", "v2.8.0", "v2.7.2"]);
        // Below them all: there is none below it.
        await IsAsync("v1.0.0", ["v3.0.0", "v2.9.0", "v2.8.0"], ["v3.0.0", "v2.9.0", "v2.8.0"]);
    }

    [Test]
    public async Task A_name_of_a_kind_with_too_few_is_filled_up_with_versions_then_the_others()
    {
        await IsAsync("deploy-2", ["deploy-1"], ["deploy-1", "v3.0.0", "v2.9.0"]);
        await IsAsync("Test", [], ["v3.0.0", "v2.9.0", "v2.8.0"]);
        await IsAsync("Test", [], ["v3.0.0", "deploy-1", "nightly"], tags: ["deploy-1", "nightly", "v3.0.0"]);
        await IsAsync("v2.0.0", ["v1.0.0"], ["v1.0.0", "deploy-1", "nightly"], tags: ["deploy-1", "nightly", "v1.0.0", "web-1"]);
        await IsAsync("Test", [], ["deploy-1", "nightly"], tags: ["deploy-1", "nightly"]);
        // Without a profile no name is a version.
        await IsAsync("Test", [], ["deploy-1", "nightly", "v2.7.0"], pattern: null);
    }

    [Test]
    public async Task The_new_name_itself_is_never_one_of_them()
    {
        await IsAsync("V3.0.0", ["v2.9.0", "v2.8.0", "v2.7.2"], ["v2.9.0", "v2.8.0", "v2.7.2"]);
        await IsAsync("nightly", [], ["v3.0.0", "v2.9.0", "v2.8.0"]);
    }
}
