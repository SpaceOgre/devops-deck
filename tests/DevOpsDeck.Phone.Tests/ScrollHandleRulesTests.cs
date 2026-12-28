namespace DevOpsDeck.Phone.Tests;

public class ScrollHandleRulesTests
{
    [Test]
    public async Task A_page_has_a_handle_when_it_is_longer_than_three_screens()
    {
        await Assert.That(ScrollHandleRules.IsLongEnough(3000, 1000)).IsFalse();
        await Assert.That(ScrollHandleRules.IsLongEnough(3001, 1000)).IsTrue();
        await Assert.That(ScrollHandleRules.IsLongEnough(3001, 0)).IsFalse();
        await Assert.That(ScrollHandleRules.HasRoom(ScrollHandleRules.Room)).IsTrue();
        await Assert.That(ScrollHandleRules.HasRoom(ScrollHandleRules.Room - 1)).IsFalse();
    }

    [Test]
    public async Task The_handle_is_as_far_down_as_the_page()
    {
        await Assert.That(ScrollHandleRules.Fraction(0, 5000, 1000)).IsEqualTo(0);
        await Assert.That(ScrollHandleRules.Fraction(1000, 5000, 1000)).IsEqualTo(0.25);
        await Assert.That(ScrollHandleRules.Fraction(9000, 5000, 1000)).IsEqualTo(1);
        await Assert.That(ScrollHandleRules.Fraction(0, 500, 1000)).IsEqualTo(0);
    }

    [Test]
    public async Task A_drag_goes_through_the_whole_page_in_proportion()
    {
        var drag = new HandleDrag(0.25, 1000);
        await Assert.That(drag.OffsetAt(0.25, 4000)).IsEqualTo(1000);
        await Assert.That(drag.OffsetAt(0.5, 4000)).IsEqualTo(2000);
        await Assert.That(drag.OffsetAt(0.125, 4000)).IsEqualTo(500);
        await Assert.That(drag.OffsetAt(0, 4000)).IsEqualTo(0);
        await Assert.That(drag.OffsetAt(1, 4000)).IsEqualTo(4000);
    }

    [Test]
    public async Task A_page_that_grew_as_it_was_taken_does_not_jump_and_its_end_is_the_end()
    {
        // Taken halfway down 2,000 of the way; then 9,000 more was drawn.
        var drag = new HandleDrag(0.5, 1000);
        await Assert.That(drag.OffsetAt(0.5, 11000)).IsEqualTo(1000);
        await Assert.That(drag.OffsetAt(0.75, 11000)).IsEqualTo(6000);
        await Assert.That(drag.OffsetAt(1, 11000)).IsEqualTo(11000);
        await Assert.That(drag.OffsetAt(0.25, 11000)).IsEqualTo(500);
    }

    [Test]
    public async Task Taken_at_an_end_it_still_reaches_both()
    {
        await Assert.That(new HandleDrag(0, 0).OffsetAt(0.5, 4000)).IsEqualTo(2000);
        await Assert.That(new HandleDrag(1, 4000).OffsetAt(0.5, 4000)).IsEqualTo(2000);
        await Assert.That(new HandleDrag(1, 4000).OffsetAt(0, 4000)).IsEqualTo(0);
    }
}
