using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

/// <summary>
/// The one version parser (<see cref="VersionNames"/>, <see cref="VersionNumber"/>): the Releases slice's tag list and
/// release branches and the Deployments slice's run refs read versions through it.
/// </summary>
public class VersionNamesTests
{
    private const string Tag = "v{major}.{minor}.{patch}";

    [Test]
    [Arguments("v2.8.0", 2, 8, 0)]
    [Arguments("refs/tags/v2.8.0", 2, 8, 0)]
    [Arguments("v10.0.12", 10, 0, 12)]
    [Arguments("v0.0.0", 0, 0, 0)]
    public async Task A_tag_that_matches_the_pattern_names_its_version(string name, int major, int minor, int patch)
    {
        await Assert.That(VersionNames.TryParseTag(Tag, name)).IsEqualTo(new VersionNumber(major, minor, patch));
    }

    [Test]
    [Arguments("v2.8.0-rc.1")]
    [Arguments("v2.8")]
    [Arguments("2.8.0")]
    [Arguments("V2.8.0")]
    [Arguments("v2.08.0")]
    [Arguments("v2.8.x")]
    [Arguments("v2..0")]
    [Arguments("v2.8.1234567890")]
    [Arguments("v1234567890.0.0")]
    [Arguments("refs/heads/v2.8.0")]
    [Arguments("")]
    [Arguments(null)]
    public async Task A_malformed_tag_is_not_a_version(string? name)
    {
        await Assert.That(VersionNames.TryParseTag(Tag, name)).IsNull();
    }

    [Test]
    public async Task Patterns_may_have_any_literal_text_and_order()
    {
        await Assert.That(VersionNames.TryParseTag("orders-api/{major}.{minor}.{patch}", "orders-api/3.1.4")).IsEqualTo(new VersionNumber(3, 1, 4));
        await Assert.That(VersionNames.TryParseTag("release-{major}_{minor}_{patch}", "release-2_8_1")).IsEqualTo(new VersionNumber(2, 8, 1));
        await Assert.That(VersionNames.TryParseTag("{patch}-{minor}-{major}", "4-1-3")).IsEqualTo(new VersionNumber(3, 1, 4));
        await Assert.That(VersionNames.TryParseTag("{major}.{minor}.{patch}", "v2.8.0")).IsNull();
    }

    [Test]
    public async Task Versions_compare_numerically()
    {
        await Assert.That(new VersionNumber(2, 10, 0) > new VersionNumber(2, 9, 9)).IsTrue();
        await Assert.That(new VersionNumber(3, 0, 0) > new VersionNumber(2, 99, 99)).IsTrue();
        await Assert.That(new VersionNumber(2, 8, 1) > new VersionNumber(2, 8, 0)).IsTrue();
        await Assert.That(new VersionNumber(2, 8, 0).CompareTo(new VersionNumber(2, 8, 0))).IsEqualTo(0);
        await Assert.That(new VersionLine(2, 10) > new VersionLine(2, 9)).IsTrue();
    }

    [Test]
    public async Task A_version_knows_its_line_and_whether_it_starts_it()
    {
        await Assert.That(new VersionNumber(2, 8, 3).Line).IsEqualTo(new VersionLine(2, 8));
        await Assert.That(new VersionNumber(2, 8, 0).IsLineStart).IsTrue();
        await Assert.That(new VersionNumber(2, 8, 1).IsLineStart).IsFalse();
        await Assert.That(new VersionLine(2, 8).Start).IsEqualTo(new VersionNumber(2, 8, 0));
        await Assert.That(new VersionNumber(2, 8, 1).ToString()).IsEqualTo("2.8.1");
    }

    [Test]
    public async Task Names_are_written_back_through_the_patterns()
    {
        await Assert.That(VersionNames.TagName(Tag, new VersionNumber(2, 9, 0))).IsEqualTo("v2.9.0");
        await Assert.That(VersionNames.ReleaseBranch("release/{major}.{minor}", new VersionLine(2, 8))).IsEqualTo("release/2.8");
        await Assert.That(VersionNames.LiteralPrefix(Tag)).IsEqualTo("v");
        await Assert.That(VersionNames.LiteralPrefix("{major}.{minor}.{patch}")).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_release_branch_names_its_line()
    {
        const string branch = "release/{major}.{minor}";
        await Assert.That(VersionNames.TryParseReleaseBranch(branch, "release/2.8")).IsEqualTo(new VersionLine(2, 8));
        await Assert.That(VersionNames.TryParseReleaseBranch(branch, "refs/heads/release/2.10")).IsEqualTo(new VersionLine(2, 10));
        await Assert.That(VersionNames.TryParseReleaseBranch(branch, "release/2.8.1")).IsNull();
        await Assert.That(VersionNames.TryParseReleaseBranch(branch, "main")).IsNull();
        await Assert.That(VersionNames.TryParseReleaseBranch(Tag, "v2.8.0")).IsNull();
    }

    [Test]
    public async Task Only_a_tag_ref_with_a_versioning_section_has_a_version()
    {
        var versioning = new VersioningSettings("orders-api", Tag);

        await Assert.That(VersionNames.FromRef("refs/tags/v2.8.0", versioning)).IsEqualTo(new VersionNumber(2, 8, 0));
        await Assert.That(VersionNames.FromRef("refs/tags/v2.10.13", versioning)).IsEqualTo(new VersionNumber(2, 10, 13));
        await Assert.That(VersionNames.FromRef("refs/tags/V2.8.0", versioning)).IsNull();
        await Assert.That(VersionNames.FromRef("refs/tags/v2.8.0", null)).IsNull();
        await Assert.That(VersionNames.FromRef("refs/heads/v2.8.0", versioning)).IsNull();
        await Assert.That(VersionNames.FromRef(null, versioning)).IsNull();
        await Assert.That(VersionNames.TagOfRef("refs/tags/")).IsNull();
        await Assert.That(VersionNames.TagOfRef("refs/tags/v2.8.0")).IsEqualTo("v2.8.0");
    }
}
