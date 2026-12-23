using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class VersionRangesTests
{
    private static readonly VersioningSettings _versioning = new("orders-api", Sample.Pattern, "main", "release/{major}.{minor}", true);

    private static readonly VersionTag[] _tags =
    [
        Sample.Tag("v2.6.0", "2026-11-24"),
        Sample.Tag("v2.6.1", "2026-11-26"),
        Sample.Tag("v2.6.2", "2026-11-28"),
        Sample.Tag("v2.7.0", "2026-11-30"),
        Sample.Tag("v2.6.3", "2026-12-02"),
        Sample.Tag("v2.7.1", "2026-12-09"),
        Sample.Tag("v2.8.0", "2026-12-14"),
    ];

    [Test]
    public async Task A_line_start_runs_from_the_previous_line_start()
    {
        var range = VersionRanges.Of(new VersionNumber(2, 8, 0), _tags)!;

        await Assert.That(range.From.Name).IsEqualTo("v2.7.0");
        await Assert.That(range.To.Name).IsEqualTo("v2.8.0");
        await Assert.That(range.IsFixed).IsTrue();
        await Assert.That(range.From.Descriptor).IsEqualTo(GitVersionDescriptor.Commit(_tags[3].CommitId));
    }

    [Test]
    public async Task A_patch_runs_from_the_previous_tag_of_its_line()
    {
        await Assert.That(VersionRanges.Of(new VersionNumber(2, 6, 2), _tags)!.From.Name).IsEqualTo("v2.6.1");
        await Assert.That(VersionRanges.Of(new VersionNumber(2, 7, 1), _tags)!.From.Name).IsEqualTo("v2.7.0");
    }

    [Test]
    public async Task The_first_version_and_an_unknown_one_have_no_range()
    {
        await Assert.That(VersionRanges.Of(new VersionNumber(2, 6, 0), _tags)).IsNull();
        await Assert.That(VersionRanges.Of(new VersionNumber(2, 9, 0), _tags)).IsNull();
    }

    [Test]
    public async Task What_is_not_tagged_yet_runs_to_the_branch()
    {
        var main = VersionRanges.NextOnMain(_tags, _versioning)!;
        var release = VersionRanges.NextOnReleaseBranch(new VersionLine(2, 7), _tags, _versioning)!;

        await Assert.That(main.From.Name).IsEqualTo("v2.8.0");
        await Assert.That(main.To.Descriptor).IsEqualTo(GitVersionDescriptor.Branch("main"));
        await Assert.That(main.IsFixed).IsFalse();
        await Assert.That(release.From.Name).IsEqualTo("v2.7.1");
        await Assert.That(release.To.Descriptor).IsEqualTo(GitVersionDescriptor.Branch("release/2.7"));
        await Assert.That(VersionRanges.NextOnReleaseBranch(new VersionLine(2, 9), _tags, _versioning)).IsNull();
        await Assert.That(VersionRanges.NextOnReleaseBranch(new VersionLine(2, 7), _tags, _versioning with { ReleaseBranch = null })).IsNull();
        await Assert.That(VersionRanges.NextOnMain([], _versioning)).IsNull();
    }

    [Test]
    public async Task A_line_start_leaves_out_older_lines_patches_tagged_in_its_window()
    {
        var now = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        // v2.7.0 (30 Nov) to v2.8.0 (14 Dec): v2.6.3 and v2.7.1, not v2.6.2 (before the window).
        var window = VersionRanges.EarlierWindow(VersionRanges.Of(new VersionNumber(2, 8, 0), _tags)!, _tags, now).Patches;
        await Assert.That(window.Select(t => t.Name)).IsEquivalentTo(["v2.6.3", "v2.7.1"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // A patch's range and a release branch's leave nothing out; main's runs to now.
        await Assert.That(VersionRanges.EarlierWindow(VersionRanges.Of(new VersionNumber(2, 7, 1), _tags)!, _tags, now).Patches).IsEmpty();
        await Assert.That(VersionRanges.EarlierWindow(VersionRanges.NextOnReleaseBranch(new VersionLine(2, 7), _tags, _versioning)!, _tags, now).Patches).IsEmpty();
        var later = _tags.Append(Sample.Tag("v2.7.2", "2026-12-16")).Append(Sample.Tag("v2.8.1", "2026-12-17")).ToList();
        await Assert.That(VersionRanges.EarlierWindow(VersionRanges.NextOnMain(later, _versioning)!, later, now).Patches.Select(t => t.Name))
            .IsEquivalentTo(["v2.7.2", "v2.8.1"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_window_without_its_dates_leaves_nothing_out()
    {
        var undated = new[] { Sample.Tag("v2.7.0"), Sample.Tag("v2.7.1", "2026-12-09"), Sample.Tag("v2.8.0", "2026-12-14") };

        await Assert.That(VersionRanges.EarlierWindow(VersionRanges.Of(new VersionNumber(2, 8, 0), undated)!, undated, DateTimeOffset.MaxValue).Patches).IsEmpty();
    }

    [Test]
    public async Task A_release_branchs_next_range_from_an_x_y_0_collects_no_older_patches_main_does()
    {
        VersionTag[] tags = [.. _tags, Sample.Tag("v2.6.4", "2026-12-15")];
        var now = new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);

        // release/2.8 since v2.8.0 leads to v2.8.1, a patch: no window. Before, it read as main's and listed v2.6.4.
        var branch = VersionRanges.NextOnReleaseBranch(new VersionLine(2, 8), tags, _versioning)!;
        await Assert.That(VersionRanges.EarlierWindow(branch, tags, now).IsKnown).IsFalse();
        await Assert.That(VersionRanges.EarlierWindow(branch, tags, now).Patches).IsEmpty();
        var main = VersionRanges.NextOnMain(tags, _versioning)!;
        await Assert.That(main.IsMain).IsTrue();
        await Assert.That(VersionRanges.EarlierWindow(main, tags, now).Patches.Select(t => t.Name)).IsEquivalentTo(["v2.6.4"]);
    }

    [Test]
    public async Task Consecutive_x_y_0_windows_meet_so_a_dated_patch_is_in_exactly_one()
    {
        var now = new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
        var v270 = VersionRanges.EarlierWindow(VersionRanges.Of(new VersionNumber(2, 7, 0), _tags)!, _tags, now);
        var v280 = VersionRanges.EarlierWindow(VersionRanges.Of(new VersionNumber(2, 8, 0), _tags)!, _tags, now);

        await Assert.That(v270.To).IsEqualTo(v280.From);
        await Assert.That(v270.Patches.Select(t => t.Name)).IsEquivalentTo(["v2.6.1", "v2.6.2"]);
        await Assert.That(v280.Patches.Select(t => t.Name)).IsEquivalentTo(["v2.6.3", "v2.7.1"]);
    }
}

public class VersionContentsRulesTests
{
    private static LinkedWorkItem Item(int id, string type, int? parent = null) =>
        LinkedWorkItem.Create(new WorkItemSnapshot(id, 1, type, $"{type} {id}", "Active", null, null, null, parent, null, string.Empty, false), null);

    [Test]
    public async Task Tasks_and_bugs_under_a_story_show_as_the_story_with_its_children()
    {
        var linked = new[] { Item(4103, "Bug", 4101), Item(4102, "Task", 4101), Item(4110, "User Story"), Item(4112, "Task", 4110), Item(4124, "Bug", 4090), Item(4114, "Task") };
        var parents = new Dictionary<int, LinkedWorkItem> { [4101] = Item(4101, "User Story"), [4090] = Item(4090, "Feature") };

        var groups = VersionContentsRules.Fold(linked, parents, WorkItemRules.IsStory);

        await Assert.That(groups.Select(g => g.Head.Id)).IsEquivalentTo([4101, 4110, 4114, 4124], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(groups[0].IsLinked).IsFalse();
        await Assert.That(groups[0].Children.Select(c => c.Id)).IsEquivalentTo([4102, 4103], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(groups[1].IsLinked).IsTrue();
        await Assert.That(groups[1].Children.Select(c => c.Id)).IsEquivalentTo([4112]);
        await Assert.That(groups[3].Children).IsEmpty();
    }

    [Test]
    public async Task A_child_whose_parent_was_not_read_stands_alone()
    {
        var groups = VersionContentsRules.Fold([Item(4102, "Task", 4101)], new Dictionary<int, LinkedWorkItem>(), WorkItemRules.IsStory);

        await Assert.That(groups.Single().Head.Id).IsEqualTo(4102);
    }

    [Test]
    public async Task Work_items_an_earlier_patch_released_are_left_out_once()
    {
        var (kept, leftOut) = VersionContentsRules.LeaveOutEarlier(
            [4102, 4103, 4112, 4124],
            [(Sample.Tag("v2.6.3"), [4124, 4999]), (Sample.Tag("v2.7.1"), [4103, 4124])]);

        await Assert.That(kept).IsEquivalentTo([4102, 4112], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(leftOut.Select(l => (l.Tag.Name, string.Join(',', l.Ids)))).IsEquivalentTo(
            [("v2.6.3", "4124"), ("v2.7.1", "4103")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
