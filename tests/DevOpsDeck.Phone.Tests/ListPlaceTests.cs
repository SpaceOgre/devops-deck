namespace DevOpsDeck.Phone.Tests;

/// <summary>What is looked at stays in its place when parts of a list are put away (<see cref="ListPlace"/>).</summary>
public class ListPlaceTests
{
    // Four sprints of 300 each under a button of 50.
    private static readonly PlacedPart[] _all = [new("a", 50, 300), new("b", 350, 300), new("c", 650, 300), new("d", 950, 300)];

    [Test]
    public async Task A_part_in_sight_that_stays_keeps_its_place()
    {
        // "a" goes above it: "b" was 50 under the top and still is.
        PlacedPart[] after = [new("b", 50, 300), new("c", 350, 300), new("d", 650, 300)];
        await Assert.That(ListPlace.After(_all, offset: 300, viewport: 400, after, "b")).IsEqualTo(0);
        await Assert.That(ListPlace.After(_all, offset: 700, viewport: 400, after, "b")).IsEqualTo(400);

        // "d" goes under what is looked at: nothing moves.
        await Assert.That(ListPlace.After(_all, offset: 700, viewport: 400, _all[..3], "c")).IsEqualTo(700);
    }

    [Test]
    public async Task When_all_that_was_in_sight_went_the_nearest_is_at_the_top()
    {
        await Assert.That(ListPlace.After(_all, offset: 960, viewport: 200, _all[..3], "c")).IsEqualTo(650);
        await Assert.That(ListPlace.After(_all, offset: 960, viewport: 200, [], null)).IsEqualTo(0);
    }
}
