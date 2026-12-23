using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class VersionRulesTests
{
    [Test]
    public async Task Tags_order_newest_first_and_by_line()
    {
        var tags = new[] { Sample.Tag("v2.7.1"), Sample.Tag("v2.10.0"), Sample.Tag("v2.8.0"), Sample.Tag("v2.7.0"), Sample.Tag("v2.9.0") };

        await Assert.That(VersionRules.NewestFirst(tags).Select(t => t.Name)).IsEquivalentTo(
            ["v2.10.0", "v2.9.0", "v2.8.0", "v2.7.1", "v2.7.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(VersionRules.NewestFirst([])).IsEmpty();
        await Assert.That(VersionRules.OfLine(tags, new VersionLine(2, 7)).Select(t => t.Name)).IsEquivalentTo(
            ["v2.7.1", "v2.7.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_next_patch_is_one_above_the_lines_highest_and_the_next_minor_one_above_the_highest_line_start()
    {
        var tags = new[] { Sample.Tag("v2.7.0"), Sample.Tag("v2.7.1"), Sample.Tag("v2.8.0"), Sample.Tag("v2.6.4") };

        await Assert.That(VersionRules.NextPatch(tags, new VersionLine(2, 7))).IsEqualTo(new VersionNumber(2, 7, 2));
        await Assert.That(VersionRules.NextPatch(tags, new VersionLine(2, 9))).IsEqualTo(new VersionNumber(2, 9, 0));
        await Assert.That(VersionRules.NextMinor(tags)).IsEqualTo(new VersionLine(2, 9));
        await Assert.That(VersionRules.NextMinor([Sample.Tag("v2.6.4")])).IsNull();
    }
}
