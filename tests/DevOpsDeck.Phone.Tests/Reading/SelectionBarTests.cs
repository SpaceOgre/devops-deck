using DevOpsDeck.Phone.Reading;

namespace DevOpsDeck.Phone.Tests.Reading;

public sealed class SelectionBarTests
{
    // A page from 100 to 700, a handle of 22, a bar of 48 and 8 around it.
    private static double Top(double start, double end) => SelectionBar.Top(start, end, 22, 48, 8, 100, 700);

    [Test]
    [Arguments(200.0, 220.0, 250.0, "under its last line and the handle")]
    [Arguments(640.0, 660.0, 584.0, "above it, where there is no room under it")]
    [Arguments(120.0, 680.0, 376.0, "in the middle of a selection that fills the page, where it is on neither handle")]
    [Arguments(double.NegativeInfinity, double.PositiveInfinity, 644.0, "at the bottom, when both ends are far away")]
    [Arguments(double.NegativeInfinity, 680.0, 376.0, "in the middle, when it ends at the bottom and begins far above")]
    [Arguments(double.NegativeInfinity, 300.0, 330.0, "under its end, when it begins far above")]
    [Arguments(40.0, 60.0, 644.0, "at the bottom, when it scrolled away above")]
    [Arguments(720.0, 740.0, 644.0, "at the bottom, when it scrolled away below")]
    public async Task The_bar_is_where_it_covers_the_least(double start, double end, double top, string where) =>
        await Assert.That(Top(start, end)).IsEqualTo(top).Because(where);

    [Test]
    [Arguments(200.0, 100.0)]
    [Arguments(10.0, 8.0)]
    [Arguments(390.0, 192.0)]
    public async Task The_bar_stays_on_the_screen(double middle, double left) =>
        await Assert.That(SelectionBar.Left(middle, 200, 8, 400)).IsEqualTo(left);

    [Test]
    [Arguments(400.0, 0.0)]
    [Arguments(148.0, 0.0)]
    [Arguments(124.0, -450.0)]
    [Arguments(50.0, -900.0)]
    [Arguments(676.0, 450.0)]
    [Arguments(900.0, 900.0)]
    public async Task A_finger_at_the_edge_scrolls_the_faster_the_nearer_it_is(double finger, double speed) =>
        await Assert.That(SelectionBar.Speed(finger, 100, 700, 48, 900)).IsEqualTo(speed);
}
