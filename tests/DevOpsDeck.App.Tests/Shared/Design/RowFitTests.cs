using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class RowFitTests
{
    // Dot 16 + id 40 + age 24 = 80 with 3 gaps of 8 = 104 always used.
    private static readonly RowParts _parts = new(Fixed: 80, FixedCount: 3, Title: 300, Metadata: 150, Badges: 200, CompactBadges: 60);

    [Test]
    public async Task Everything_shows_in_full_when_it_fits()
    {
        var layout = RowFit.Compute(1000, 8, _parts, 28);

        await Assert.That(layout).IsEqualTo(new RowLayout(300, 150, 200, 0));
    }

    [Test]
    public async Task The_repository_and_author_trim_first()
    {
        // 104 + 300 + 8 + 200 = 612; 8 more for the metadata gap leaves 100 of the 150.
        var layout = RowFit.Compute(720, 8, _parts, 28);

        await Assert.That(layout).IsEqualTo(new RowLayout(300, 100, 200, 0));
    }

    [Test]
    public async Task Then_the_repository_and_author_go()
    {
        var layout = RowFit.Compute(630, 8, _parts, 28);

        await Assert.That(layout).IsEqualTo(new RowLayout(300, 0, 200, 0));
    }

    [Test]
    public async Task Then_the_badges_go_compact_before_the_title_trims()
    {
        // Full badges need 612; compact ones 104 + 300 + 8 + 60 = 472.
        var layout = RowFit.Compute(560, 8, _parts, 28);

        await Assert.That(layout).IsEqualTo(new RowLayout(300, 0, 0, 60));
    }

    [Test]
    public async Task Only_then_the_title_trims()
    {
        var layout = RowFit.Compute(400, 8, _parts, 28);

        await Assert.That(layout).IsEqualTo(new RowLayout(228, 0, 0, 60));
    }

    [Test]
    public async Task A_row_without_badges_or_metadata_gives_the_title_the_rest()
    {
        var layout = RowFit.Compute(250, 8, _parts with { Metadata = 0, Badges = 0, CompactBadges = 0 }, 28);

        await Assert.That(layout).IsEqualTo(new RowLayout(146, 0, 0, 0));
    }

    // The environment table's change: the full status (Badges 260) and its one-word form (CompactBadges 60) as badges;
    // Used(title, badges) = 80 + title + 8 + badges + 24 gaps. The title's minimum is 120.
    private static readonly RowParts _change = _parts with { Metadata = 0, Badges = 260, CompactBadges = 60 };

    [Test]
    public async Task Title_first_the_full_status_shows_while_the_title_fits_whole_beside_it()
    {
        // 672 = 80 + 300 + 8 + 260 + 24.
        var layout = RowFit.ComputeTitleFirst(672, 8, _change, 120);

        await Assert.That(layout).IsEqualTo(new RowLayout(300, 0, 260, 0));
    }

    [Test]
    public async Task Title_first_the_short_form_replaces_the_full_one_before_the_title_trims()
    {
        // 500 is too narrow for the full status with the title whole, but holds the short form (472) with it.
        var layout = RowFit.ComputeTitleFirst(500, 8, _change, 120);

        await Assert.That(layout).IsEqualTo(new RowLayout(300, 0, 0, 60));
    }

    [Test]
    public async Task Title_first_the_title_trims_beside_the_short_form_and_the_status_is_never_cut()
    {
        // 450 leaves 278 for the title beside the short form (172 without the title).
        var layout = RowFit.ComputeTitleFirst(450, 8, _change, 120);

        await Assert.That(layout).IsEqualTo(new RowLayout(278, 0, 0, 60));
    }

    [Test]
    public async Task Title_first_the_short_form_stays_while_the_title_is_above_its_minimum()
    {
        // 300 leaves 128, still above the 120 minimum.
        var layout = RowFit.ComputeTitleFirst(300, 8, _change, 120);

        await Assert.That(layout).IsEqualTo(new RowLayout(128, 0, 0, 60));
    }

    [Test]
    public async Task Title_first_the_short_form_goes_only_when_the_title_is_at_its_minimum_and_there_is_no_room()
    {
        // 280 leaves 108 beside the short form, below the 120 minimum: the short form goes, the title takes the rest.
        var layout = RowFit.ComputeTitleFirst(280, 8, _change, 120);

        await Assert.That(layout).IsEqualTo(new RowLayout(176, 0, 0, 0));
    }

    [Test]
    public async Task Title_first_the_title_trims_below_its_minimum_only_when_nothing_else_is_left()
    {
        var layout = RowFit.ComputeTitleFirst(200, 8, _change, 120);

        await Assert.That(layout).IsEqualTo(new RowLayout(96, 0, 0, 0));
    }
}
