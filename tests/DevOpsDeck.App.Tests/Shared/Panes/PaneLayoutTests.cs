using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

/// <summary>
/// How the page area is shared between the list, the detail pane and the side pane (<see cref="PaneLayout"/>): three
/// columns from <see cref="PaneLimits.WideFrom"/>, the list giving way first, then the side pane, the detail pane never
/// under its minimum; below that the side pane takes the detail pane's place.
/// </summary>
public class PaneLayoutTests
{
    private static readonly PaneLimits _limits = PaneLimits.Default;

    [Test]
    public async Task Three_columns_start_where_each_pane_gets_its_minimum()
    {
        // 360 + 480 + 400 and two 4 px dividers: a 1296 px window less the 48 px rail.
        await Assert.That(_limits.WideFrom).IsEqualTo(1248);
        await Assert.That(PaneLayout.Compute(1248, 560, 440, hasSide: true, _limits).Mode).IsEqualTo(PaneMode.Wide);
        await Assert.That(PaneLayout.Compute(1247, 560, 440, hasSide: true, _limits).Mode).IsEqualTo(PaneMode.Narrow);
        await Assert.That(PaneLayout.Compute(2000, 560, 440, hasSide: false, _limits).Mode).IsEqualTo(PaneMode.TwoColumns);
    }

    [Test]
    [Arguments(1392.0, 560.0, 440.0)]
    [Arguments(1248.0, 560.0, 440.0)]
    [Arguments(1600.0, 900.0, 900.0)]
    [Arguments(2560.0, 560.0, 440.0)]
    [Arguments(1300.0, 100.0, 100.0)]
    public async Task Wide_widths_add_up_and_keep_every_minimum(double available, double savedList, double savedSide)
    {
        var widths = PaneLayout.Compute(available, savedList, savedSide, hasSide: true, _limits);

        await Assert.That(widths.List + widths.Detail + widths.Side + (2 * _limits.Splitter)).IsEqualTo(available);
        await Assert.That(widths.List).IsGreaterThanOrEqualTo(_limits.ListMin);
        await Assert.That(widths.Detail).IsGreaterThanOrEqualTo(_limits.DetailMin);
        await Assert.That(widths.Side).IsGreaterThanOrEqualTo(_limits.SideMin);
    }

    [Test]
    public async Task At_1440_the_saved_widths_fit_and_the_list_gives_way_first()
    {
        // 1440 less the rail: 1392. Side 440, list 560 would leave the detail pane 384, so the list gives way to 464.
        var widths = PaneLayout.Compute(1392, 560, 440, hasSide: true, _limits);

        await Assert.That(widths.Side).IsEqualTo(440);
        await Assert.That(widths.Detail).IsEqualTo(480);
        await Assert.That(widths.List).IsEqualTo(464);
    }

    [Test]
    public async Task A_side_pane_saved_too_wide_gives_way_before_the_list_reaches_its_minimum_and_the_detail_pane_never_does()
    {
        var widths = PaneLayout.Compute(1300, 560, 900, hasSide: true, _limits);

        await Assert.That(widths.List).IsEqualTo(_limits.ListMin);
        await Assert.That(widths.Detail).IsEqualTo(_limits.DetailMin);
        await Assert.That(widths.Side).IsEqualTo(1300 - 360 - 480 - 8);
    }

    [Test]
    public async Task Below_wide_the_side_pane_takes_the_detail_pane_s_place()
    {
        var widths = PaneLayout.Compute(1000, 560, 440, hasSide: true, _limits);

        await Assert.That(widths.Mode).IsEqualTo(PaneMode.Narrow);
        await Assert.That(widths.Side).IsEqualTo(widths.Detail);
        await Assert.That(widths.List + widths.Detail + _limits.Splitter).IsEqualTo(1000);
        await Assert.That(widths.Detail).IsGreaterThanOrEqualTo(_limits.DetailMin);
    }

    [Test]
    public async Task Without_a_side_pane_the_list_keeps_its_saved_width_while_the_detail_pane_has_its_minimum()
    {
        await Assert.That(PaneLayout.Compute(1392, 560, 440, hasSide: false, _limits).List).IsEqualTo(560);
        await Assert.That(PaneLayout.Compute(900, 560, 440, hasSide: false, _limits).List).IsEqualTo(900 - 4 - 480);
        await Assert.That(PaneLayout.Compute(600, 560, 440, hasSide: false, _limits).List).IsEqualTo(_limits.ListMin);
    }

    [Test]
    public async Task A_window_swept_from_1600_to_900_switches_to_the_stage_at_the_threshold_and_keeps_every_minimum()
    {
        const double Rail = 48;
        for (var window = 1600.0; window >= 900; window -= 8)
        {
            var available = window - Rail;
            var widths = PaneLayout.Compute(available, 560, 440, hasSide: true, _limits);

            await Assert.That(widths.Mode).IsEqualTo(window >= 1296 ? PaneMode.Wide : PaneMode.Narrow);
            await Assert.That(widths.List).IsGreaterThanOrEqualTo(_limits.ListMin);
            await Assert.That(widths.Detail).IsGreaterThanOrEqualTo(_limits.DetailMin);
            if (widths.Mode == PaneMode.Wide)
            {
                await Assert.That(widths.List + widths.Detail + widths.Side + (2 * _limits.Splitter)).IsEqualTo(available);
                await Assert.That(widths.Side).IsGreaterThanOrEqualTo(_limits.SideMin);
            }
            else
            {
                // Two columns: the stage is the detail pane's place, and the item tabs are drawn there.
                await Assert.That(widths.List + widths.Detail + _limits.Splitter).IsEqualTo(available);
                await Assert.That(widths.Side).IsEqualTo(widths.Detail);
            }

            // Without a tab beside, the page is two columns at any width, the same list as the stage's.
            var two = PaneLayout.Compute(available, 560, 440, hasSide: false, _limits);
            await Assert.That(two.Mode).IsEqualTo(PaneMode.TwoColumns);
            if (widths.Mode == PaneMode.Narrow)
            {
                await Assert.That(two.List).IsEqualTo(widths.List);
            }
        }
    }

    [Test]
    public async Task At_the_window_s_minimum_the_list_and_the_stage_each_keep_their_minimum()
    {
        // 900 less the rail: 852 = list 368 + divider 4 + stage 480.
        var widths = PaneLayout.Compute(852, 560, 440, hasSide: true, _limits);

        await Assert.That(widths.Mode).IsEqualTo(PaneMode.Narrow);
        await Assert.That(widths.Detail).IsEqualTo(_limits.DetailMin);
        await Assert.That(widths.List).IsEqualTo(368);
    }

    [Test]
    [Arguments(560.0, 440.0)]
    [Arguments(360.0, 400.0)]
    [Arguments(700.0, 600.0)]
    public async Task Crossing_the_threshold_and_back_uses_the_saved_widths_again(double savedList, double savedSide)
    {
        var before = PaneLayout.Compute(1392, savedList, savedSide, hasSide: true, _limits);
        var narrow = PaneLayout.Compute(1000, savedList, savedSide, hasSide: true, _limits);
        var after = PaneLayout.Compute(1392, savedList, savedSide, hasSide: true, _limits);

        // The rule only reads the saved widths: narrow uses the list's (within the stage's minimum), never the side
        // pane's, and the wide layout after is the one before.
        await Assert.That(narrow.List).IsEqualTo(PaneLayout.ListWidth(1000, savedList, _limits));
        await Assert.That(after).IsEqualTo(before);
        await Assert.That(after.Side).IsEqualTo(PaneLayout.SideWidth(1392, savedSide, _limits));
    }

    [Test]
    public async Task In_the_stage_a_list_dragged_wide_stops_where_the_stage_has_its_minimum()
    {
        var widths = PaneLayout.Compute(1000, 5000, 440, hasSide: true, _limits);

        await Assert.That(widths.Detail).IsEqualTo(_limits.DetailMin);
        await Assert.That(widths.List).IsEqualTo(1000 - 4 - 480);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_hidden_list_gives_its_width_to_the_detail_pane(bool hasSide)
    {
        // Without a side pane, or with one hidden, the detail pane takes the whole page, at any width.
        foreach (var available in new[] { 852.0, 1000, 1392, 2560 })
        {
            var widths = PaneLayout.Compute(available, 560, 440, hasSide, _limits, listHidden: true, sideHidden: hasSide);

            await Assert.That(widths).IsEqualTo(new PaneWidths(PaneMode.TwoColumns, 0, available, 0));
        }
    }

    [Test]
    public async Task With_the_list_hidden_three_columns_become_two_from_where_detail_and_side_get_their_minimums()
    {
        // 480 + 400 and one divider.
        await Assert.That(_limits.WideWithoutListFrom).IsEqualTo(884);

        var wide = PaneLayout.Compute(884, 560, 440, hasSide: true, _limits, listHidden: true);
        await Assert.That(wide).IsEqualTo(new PaneWidths(PaneMode.Wide, 0, 480, 400));

        var narrow = PaneLayout.Compute(883, 560, 440, hasSide: true, _limits, listHidden: true);
        await Assert.That(narrow).IsEqualTo(new PaneWidths(PaneMode.Narrow, 0, 883, 883));

        // A 900 px window (852 px of page) puts the stage over the whole page.
        var window900 = PaneLayout.Compute(852, 560, 440, hasSide: true, _limits, listHidden: true);
        await Assert.That(window900).IsEqualTo(new PaneWidths(PaneMode.Narrow, 0, 852, 852));
    }

    [Test]
    [Arguments(884.0, 440.0)]
    [Arguments(1000.0, 440.0)]
    [Arguments(1392.0, 440.0)]
    [Arguments(1392.0, 5000.0)]
    [Arguments(2560.0, 100.0)]
    public async Task With_the_list_hidden_the_side_pane_keeps_its_width_and_the_detail_pane_its_minimum(double available, double savedSide)
    {
        var widths = PaneLayout.Compute(available, 560, savedSide, hasSide: true, _limits, listHidden: true);

        await Assert.That(widths.Mode).IsEqualTo(PaneMode.Wide);
        await Assert.That(widths.List).IsEqualTo(0);
        await Assert.That(widths.Detail + widths.Side + _limits.Splitter).IsEqualTo(available);
        await Assert.That(widths.Detail).IsGreaterThanOrEqualTo(_limits.DetailMin);
        await Assert.That(widths.Side).IsGreaterThanOrEqualTo(_limits.SideMin);
        await Assert.That(widths.Side).IsEqualTo(Math.Clamp(savedSide, _limits.SideMin, available - _limits.Splitter - _limits.DetailMin));
    }

    [Test]
    [Arguments(852.0)]
    [Arguments(1000.0)]
    [Arguments(1247.0)]
    [Arguments(1248.0)]
    [Arguments(1392.0)]
    [Arguments(2560.0)]
    public async Task A_hidden_side_pane_lays_out_as_if_it_had_no_tab(double available)
    {
        var hidden = PaneLayout.Compute(available, 560, 440, hasSide: true, _limits, sideHidden: true);
        var none = PaneLayout.Compute(available, 560, 440, hasSide: false, _limits);

        await Assert.That(hidden).IsEqualTo(none);
        await Assert.That(hidden.Mode).IsEqualTo(PaneMode.TwoColumns);
    }

    [Test]
    [Arguments(852.0)]
    [Arguments(1247.0)]
    [Arguments(1392.0)]
    public async Task Both_hidden_leave_the_detail_pane_alone(double available)
    {
        var widths = PaneLayout.Compute(available, 560, 440, hasSide: true, _limits, listHidden: true, sideHidden: true);

        await Assert.That(widths).IsEqualTo(new PaneWidths(PaneMode.TwoColumns, 0, available, 0));
    }

    [Test]
    public async Task Hiding_and_showing_again_gives_the_layout_before()
    {
        foreach (var available in new[] { 852.0, 1100, 1392 })
        {
            foreach (var hasSide in new[] { false, true })
            {
                var before = PaneLayout.Compute(available, 500, 460, hasSide, _limits);
                _ = PaneLayout.Compute(available, 500, 460, hasSide, _limits, listHidden: true, sideHidden: true);
                var after = PaneLayout.Compute(available, 500, 460, hasSide, _limits);

                await Assert.That(after).IsEqualTo(before);
            }
        }
    }

    [Test]
    public async Task An_item_in_the_main_area_has_the_page_s_place_and_the_page_its_selection_s()
    {
        // Wide: the item left; beside it the shown tab, or the page's detail pane under the strip.
        await Assert.That(PaneLayout.Place(PaneMode.Wide, showsSelection: true, showsTab: false))
            .IsEqualTo(new MainPlaces(PanePlace.Main, PanePlace.Side, PanePlace.Side, IsStripOnly: true));
        await Assert.That(PaneLayout.Place(PaneMode.Wide, showsSelection: false, showsTab: true))
            .IsEqualTo(new MainPlaces(PanePlace.Main, PanePlace.Hidden, PanePlace.Side, IsStripOnly: false));

        // Narrow: one of the three at a time, under the strip.
        await Assert.That(PaneLayout.Place(PaneMode.Narrow, showsSelection: false, showsTab: false))
            .IsEqualTo(new MainPlaces(PanePlace.Main, PanePlace.Hidden, PanePlace.Main, IsStripOnly: true));
        await Assert.That(PaneLayout.Place(PaneMode.Narrow, showsSelection: true, showsTab: false))
            .IsEqualTo(new MainPlaces(PanePlace.Hidden, PanePlace.Main, PanePlace.Main, IsStripOnly: true));
        await Assert.That(PaneLayout.Place(PaneMode.Narrow, showsSelection: false, showsTab: true))
            .IsEqualTo(new MainPlaces(PanePlace.Hidden, PanePlace.Hidden, PanePlace.Main, IsStripOnly: false));

        // Nothing beside, or the side pane hidden: the item alone.
        await Assert.That(PaneLayout.Place(PaneMode.TwoColumns, showsSelection: true, showsTab: false))
            .IsEqualTo(new MainPlaces(PanePlace.Main, PanePlace.Hidden, PanePlace.Hidden, IsStripOnly: false));
    }
}
