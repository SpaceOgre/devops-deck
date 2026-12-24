using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>The versions a branch offers for a new tag, what they are counted from, and what is odd about a typed name.</summary>
public class VersionTagChoicesTests
{
    private static readonly VersioningSettings _versioning = new("orders-api", Sample.Pattern) { ReleaseBranch = "release/{major}.{minor}" };
    private static readonly VersionTag[] _tags = [Sample.Tag("v2.7.0"), Sample.Tag("v2.7.1"), Sample.Tag("v2.8.0"), Sample.Tag("v2.6.3")];

    [Test]
    public async Task Main_offers_the_next_version_and_the_next_major_and_a_release_branch_its_next_patch()
    {
        await Assert.That(Names("main")).IsEquivalentTo(["v2.9.0", "v3.0.0"], CollectionOrdering.Matching);
        await Assert.That(Names("release/2.7")).IsEquivalentTo(["v2.7.2"]);
        await Assert.That(Names("release/2.9")).IsEquivalentTo(["v2.9.0"]);
        await Assert.That(Names("feature/order-notes")).IsEmpty();
        await Assert.That(Names("Main")).IsEmpty();
        await Assert.That(Names(null)).IsEmpty();
        await Assert.That(VersionTagChoices.For("main", [], _versioning)).IsEmpty();
        await Assert.That(VersionTagChoices.For("main", _tags, _versioning).Select(c => c.IsNext)).IsEquivalentTo([true, false], CollectionOrdering.Matching);
    }

    [Test]
    public async Task What_is_in_it_is_counted_from_the_last_version_on_its_line()
    {
        var commit = new string('c', 40);
        await Assert.That(Since("main", _tags)).IsEqualTo("v2.8.0");
        await Assert.That(Since("release/2.7", _tags)).IsEqualTo("v2.7.1");
        await Assert.That(Since("release/2.9", _tags)).IsEqualTo("v2.8.0");
        await Assert.That(Since("feature/order-notes", _tags)).IsNull();
        await Assert.That(Since("main", [])).IsNull();
        await Assert.That(VersionTagChoices.Since("main", commit, _tags, _versioning)!.To.Commit).IsEqualTo(commit);

        string? Since(string branch, VersionTag[] tags) => VersionTagChoices.Since(branch, commit, tags, _versioning)?.From.Name;
    }

    [Test]
    public async Task An_odd_name_is_said_and_never_refused()
    {
        await Assert.That(Notes("main", "v2.9.0")).IsEmpty();
        await Assert.That(Notes("release/2.7", "v2.7.2")).IsEmpty();
        await Assert.That(Notes("main", "nightly")).IsEquivalentTo(["nightly does not have the form v{major}.{minor}.{patch}: the Releases page will not show it."]);
        await Assert.That(Notes("release/2.7", "v2.9.0")).IsEquivalentTo(["release/2.7 is the branch of 2.7, and v2.9.0 is a version of 2.9."]);
        await Assert.That(Notes("release/2.6", "v2.6.1")).IsEquivalentTo(["v2.6.1 is lower than v2.6.3, which is there already."]);
        await Assert.That(Notes("main", "v2.7.9")).IsEquivalentTo(["v2.7.9 is lower than v2.8.0, the newest version."]);
        await Assert.That(Notes("main", "v2.5.0")).IsEquivalentTo(["v2.5.0 is lower than v2.8.0, the newest version."]);

        static IReadOnlyList<string> Notes(string branch, string name) => VersionTagChoices.Notes(branch, name, _tags, _versioning);
    }

    [Test]
    public async Task Main_comes_first_then_the_newest_release_branches_then_the_others()
    {
        await Assert.That(VersionTagChoices.Order(["zeta", "release/2.7", "alpha", "main", "release/2.10", "main"], _versioning)).IsEquivalentTo(
            ["main", "release/2.10", "release/2.7", "alpha", "zeta"], CollectionOrdering.Matching);
    }

    private static IEnumerable<string> Names(string? branch) => VersionTagChoices.For(branch, _tags, _versioning).Select(c => c.Name);
}
