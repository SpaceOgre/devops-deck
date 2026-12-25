using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.Phone.Diagrams;

namespace DevOpsDeck.Phone.Tests.Diagrams;

/// <summary>A diagram opened large: where it begins, and what the fingers do.</summary>
public sealed class LargeDiagramTests
{
    private const double Width = 400;
    private const double Height = 600;
    private const double Text = 15;

    /// <summary>The words are as large as the text, and the first part is in sight wherever along the edge it stands.</summary>
    [Test]
    [Arguments(3000, 500, 60, 250)]
    [Arguments(3000, 2000, 1500, 30)]
    [Arguments(300, 5000, 150, 30)]
    public async Task It_begins_at_its_first_part_in_words_that_can_be_read(double width, double height, double x, double y)
    {
        var large = Opened(width, height, x, y);
        await Assert.That(large.Scale * 12).IsEqualTo(Text).Within(0.001);
        await Assert.That(large.IsWhole).IsFalse();
        await Assert.That(large.X + (x * large.Scale)).IsBetween(0, Width);
        await Assert.That(large.Y + (y * large.Scale)).IsBetween(0, Height);
    }

    [Test]
    public async Task What_is_under_two_fingers_stays_under_them()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        var before = Under(large, 200, 300);
        var scale = large.Scale;
        large.Pressed(1, 150, 300, default);
        large.Pressed(2, 250, 300, default);
        large.Moved(1, 100, 300);
        large.Moved(2, 300, 300);
        await Assert.That(large.Scale).IsEqualTo(scale * 2).Within(0.001);
        await Assert.That(Under(large, 200, 300).X).IsEqualTo(before.X).Within(0.001);
        await Assert.That(Under(large, 200, 300).Y).IsEqualTo(before.Y).Within(0.001);

        // Moved together, they take it with them.
        large.Moved(1, 110, 340);
        large.Moved(2, 310, 340);
        await Assert.That(Under(large, 210, 340).X).IsEqualTo(before.X).Within(0.001);
        await Assert.That(Under(large, 210, 340).Y).IsEqualTo(before.Y).Within(0.001);
    }

    /// <summary>One of two fingers is lifted: the other goes on from where it is, without a jump.</summary>
    [Test]
    public async Task The_finger_that_is_left_goes_on_moving_it()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        large.Pressed(1, 100, 300, default);
        large.Pressed(2, 300, 300, default);
        large.Moved(2, 310, 300);
        large.Released(1, default);
        var (x, y) = (large.X, large.Y);
        await Assert.That((large.X, large.Y)).IsEqualTo((x, y));
        large.Moved(2, 290, 330);
        await Assert.That(large.X).IsEqualTo(x - 20).Within(0.001);
        await Assert.That(large.Y).IsEqualTo(y + 30).Within(0.001);
    }

    [Test]
    public async Task Two_taps_go_between_reading_size_and_all_of_it()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        var reading = large.Scale;
        TapTwice(large, 200, 300);
        await Assert.That(large.IsWhole).IsTrue();
        // The second tap is what counts.
        var under = Under(large, 205, 300);
        TapTwice(large, 200, 300);
        await Assert.That(large.IsWhole).IsFalse();
        await Assert.That(large.Scale).IsEqualTo(reading).Within(0.001);
        await Assert.That(Under(large, 205, 300).X).IsEqualTo(under.X).Within(0.001);
    }

    /// <summary>A finger that moves, rests or is taken by Android is no tap, nor are two taps far apart or two fingers at once.</summary>
    [Test]
    [Arguments("moved")]
    [Arguments("rested")]
    [Arguments("lost")]
    [Arguments("apart")]
    [Arguments("late")]
    [Arguments("two fingers")]
    public async Task What_is_no_tap_changes_no_size(string what)
    {
        var large = Opened(3000, 3000, 1500, 1500);
        var scale = large.Scale;
        large.Pressed(1, 200, 300, At(0));
        switch (what)
        {
            case "moved":
                large.Moved(1, 230, 300);
                large.Released(1, At(50));
                break;
            case "rested":
                large.Released(1, At(900));
                break;
            case "lost":
                large.Lost(1);
                break;
            case "two fingers":
                large.Pressed(2, 220, 300, At(10));
                large.Released(2, At(40));
                large.Released(1, At(50));
                break;
            default:
                large.Released(1, At(50));
                break;
        }

        var x = what == "apart" ? 320 : 200;
        var begins = what switch { "late" => 1500, "rested" => 950, _ => 150 };
        large.Pressed(3, x, 300, At(begins));
        large.Released(3, At(begins + 50));
        await Assert.That(large.IsWhole).IsFalse();
        await Assert.That(large.Scale).IsEqualTo(scale);
    }

    [Test]
    public async Task A_finger_that_trembles_moves_nothing()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        var (x, y) = (large.X, large.Y);
        large.Pressed(1, 200, 300, default);
        large.Moved(1, 204, 303);
        await Assert.That((large.X, large.Y)).IsEqualTo((x, y));
    }

    /// <summary>The phone is turned, and the theme changes: what was in the middle is there still.</summary>
    [Test]
    public async Task The_place_stays_when_the_phone_is_turned()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        large.Larger();
        large.Pressed(1, 200, 300, default);
        large.Moved(1, 120, 180);
        large.Released(1, At(900));
        var (scale, middle) = (large.Scale, Under(large, Width / 2, Height / 2));

        large.Take(Picture(3000, 3000, 1500, 1500), Height, Width, Text);
        await Assert.That(large.Scale).IsEqualTo(scale);
        await Assert.That(Under(large, Height / 2, Width / 2).X).IsEqualTo(middle.X).Within(0.001);
        await Assert.That(Under(large, Height / 2, Width / 2).Y).IsEqualTo(middle.Y).Within(0.001);

        large.Take(Picture(3000, 3000, 1500, 1500), Width, Height, Text);
        await Assert.That(Under(large, Width / 2, Height / 2).X).IsEqualTo(middle.X).Within(0.001);
    }

    [Test]
    public async Task All_of_it_stays_all_of_it_when_the_phone_is_turned()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        large.ShowAll();
        large.Take(Picture(3000, 3000, 1500, 1500), Height, Width, Text);
        await Assert.That(large.IsWhole).IsTrue();
        await Assert.That(large.Scale * 3000).IsEqualTo(Width).Within(0.001);
    }

    /// <summary>A finger before there is a picture, or one nobody saw come down, does nothing.</summary>
    [Test]
    public async Task Nothing_is_moved_before_there_is_a_picture()
    {
        var large = new LargeDiagram();
        var changes = 0;
        large.Changed += () => changes++;
        large.Pressed(1, 0, 0, default);
        large.Moved(1, 100, 100);
        large.Moved(7, 100, 100);
        large.Released(7, default);
        large.Larger();
        large.Take(Picture(100, 100, 50, 50), 0, 600, Text);
        await Assert.That(changes).IsEqualTo(0);
    }

    private static LargeDiagram Opened(double width, double height, double x, double y)
    {
        var large = new LargeDiagram();
        large.Take(Picture(width, height, x, y), Width, Height, Text);
        return large;
    }

    private static DiagramPicture Picture(double width, double height, double x, double y) =>
        new("Flowchart", null, null, width, height, [new DiagramWords("Order placed", new(x, y), 0.5, 12, 500, false, false, false, default)]) { Start = new(x, y) };

    private static DiagramPoint Under(LargeDiagram large, double x, double y) => new((x - large.X) / large.Scale, (y - large.Y) / large.Scale);

    private static TimeSpan At(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private static void TapTwice(LargeDiagram large, double x, double y)
    {
        large.Pressed(1, x, y, At(0));
        large.Released(1, At(60));
        large.Pressed(2, x + 5, y, At(200));
        large.Released(2, At(260));
    }
}
