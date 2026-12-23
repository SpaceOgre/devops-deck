using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// How the side pane's tabs share the strip (<see cref="ItemTabStripLayout"/>): full tabs while each gets its minimum,
/// then the active one full and the others compact, then compact tabs and "+N"; the active tab always shows.
/// </summary>
public class ItemTabStripLayoutTests
{
    private static readonly ItemTabMetrics _metrics = ItemTabMetrics.Default;

    [Test]
    public async Task Few_tabs_are_full_and_no_wider_than_the_maximum()
    {
        var plan = ItemTabStripLayout.Compute(432, 2, 0, _metrics);

        await Assert.That(plan.Hidden).IsEqualTo(0);
        await Assert.That(plan.Slots.All(s => !s.Compact && !s.Hidden && s.Width == 216)).IsTrue();
        await Assert.That(ItemTabStripLayout.Compute(432, 1, 0, _metrics).Slots[0].Width).IsEqualTo(_metrics.Max);
    }

    [Test]
    public async Task When_they_do_not_fit_the_active_tab_stays_full_and_the_others_turn_compact()
    {
        var plan = ItemTabStripLayout.Compute(432, 4, 2, _metrics);

        await Assert.That(plan.Hidden).IsEqualTo(0);
        await Assert.That(plan.Slots[2].Compact).IsFalse();
        await Assert.That(plan.Slots[2].Width).IsGreaterThanOrEqualTo(_metrics.Min);
        await Assert.That(plan.Slots.Where((_, i) => i != 2).All(s => s.Compact && s.Width == _metrics.Compact)).IsTrue();
    }

    [Test]
    [Arguments(0)]
    [Arguments(3)]
    [Arguments(7)]
    public async Task Eight_tabs_at_440_overflow_and_the_active_one_always_shows(int active)
    {
        var plan = ItemTabStripLayout.Compute(432, 8, active, _metrics);

        await Assert.That(plan.Hidden).IsGreaterThan(0);
        await Assert.That(plan.Slots.Count(s => s.Hidden)).IsEqualTo(plan.Hidden);
        await Assert.That(plan.Slots[active].Hidden).IsFalse();
        await Assert.That(plan.Slots[active].Compact).IsFalse();
    }

    [Test]
    public async Task Whatever_the_width_the_shown_tabs_and_the_overflow_button_fit_in_the_strip()
    {
        for (var width = 0; width <= 1200; width += 7)
        {
            for (var count = 1; count <= 8; count++)
            {
                for (var active = 0; active < count; active++)
                {
                    var plan = ItemTabStripLayout.Compute(width, count, active, _metrics);
                    var used = plan.Slots.Where(s => !s.Hidden).Sum(s => s.Width) + (plan.Hidden > 0 ? _metrics.Overflow : 0);
                    await Assert.That(plan.Slots[active].Hidden).IsFalse();

                    // Below one tab's minimum and the overflow button nothing fits; the active tab shrinks instead.
                    if (width >= _metrics.Min + _metrics.Overflow)
                    {
                        await Assert.That(used).IsLessThanOrEqualTo(width);
                    }
                }
            }
        }
    }

    [Test]
    public async Task No_tabs_no_plan()
    {
        await Assert.That(ItemTabStripLayout.Compute(440, 0, 0, _metrics).Slots).IsEmpty();
    }
}
