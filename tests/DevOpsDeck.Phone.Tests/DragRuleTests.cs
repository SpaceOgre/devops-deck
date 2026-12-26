namespace DevOpsDeck.Phone.Tests;

/// <summary>Whose a finger is, over a wide table or wide code on a page that scrolls: its way is given as points.</summary>
public sealed class DragRuleTests
{
    // Each point is where the finger is, from where it came down: x to the right, y downwards. Moving left is what brings
    // more of a table that is at its start.
    [Test]
    [Arguments("level", "-12,0 -60,0", DragWay.Sideways)]
    [Arguments("a thumb that starts downwards", "-3,5 -7,9 -20,18", DragWay.Sideways)]
    [Arguments("a thumb's arc", "-2,3 -5,6 -11,9 -40,22 -120,35", DragWay.Sideways)]
    [Arguments("a slow start", "-1,0 -2,1 -3,1 -4,2 -5,2 -6,3 -8,4 -10,5", DragWay.Sideways)]
    [Arguments("a jitter first", "2,1 -2,2 1,-1 -1,1 -30,6", DragWay.Sideways)]
    [Arguments("a diagonal", "-30,30", DragWay.Sideways)]
    [Arguments("steep, but within reach", "-20,32", DragWay.Sideways)]
    [Arguments("steeper", "-18,32", DragWay.Page)]
    [Arguments("up and down", "0,12 -1,60", DragWay.Page)]
    [Arguments("up and down with a drift", "-3,10 -12,80", DragWay.Page)]
    [Arguments("upwards and across", "-20,-10", DragWay.Sideways)]
    [Arguments("a tap that trembles", "-4,3 -5,5 2,-6", DragWay.Unknown)]
    public async Task The_finger_is_the_blocks_when_it_goes_mostly_sideways(string what, string points, DragWay expected)
    {
        var way = Followed(new DragRule(), points, canGoRight: false, canGoLeft: true);

        await Assert.That(way).IsEqualTo(expected).Because(what);
    }

    /// <summary>At the end of the text in the finger's direction the page has it, also a slanted one; the other direction is the block's.</summary>
    [Test]
    [Arguments(true, false, "-40,10", DragWay.Page)]
    [Arguments(true, false, "40,10", DragWay.Sideways)]
    [Arguments(false, true, "40,10", DragWay.Page)]
    [Arguments(true, true, "40,10", DragWay.Sideways)]
    [Arguments(true, true, "-40,10", DragWay.Sideways)]
    public async Task A_block_at_its_end_lets_the_finger_go(bool canGoRight, bool canGoLeft, string points, DragWay expected)
    {
        var way = Followed(new DragRule(), points, canGoRight, canGoLeft);

        await Assert.That(way).IsEqualTo(expected);
    }

    /// <summary>What fits has nothing to move: the page is not kept waiting for the finger to come further.</summary>
    [Test]
    public async Task A_block_that_fits_waits_for_nothing()
    {
        await Assert.That(new DragRule().Moved(1, 0, canGoRight: false, canGoLeft: false)).IsEqualTo(DragWay.Page);
    }

    [Test]
    [Arguments("-40,0 -40,200", DragWay.Sideways)]
    [Arguments("0,40 -200,40", DragWay.Page)]
    public async Task What_was_decided_stays_until_the_finger_is_lifted(string points, DragWay expected)
    {
        var way = Followed(new DragRule(), points, canGoRight: true, canGoLeft: true);

        await Assert.That(way).IsEqualTo(expected);
    }

    private static DragWay Followed(DragRule rule, string points, bool canGoRight, bool canGoLeft)
    {
        foreach (var point in points.Split(' '))
        {
            var parts = point.Split(',').Select(p => double.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            rule.Moved(parts[0], parts[1], canGoRight, canGoLeft);
        }

        return rule.Way;
    }
}
