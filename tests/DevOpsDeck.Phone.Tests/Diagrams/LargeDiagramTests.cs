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

    /// <summary>It opens with its buttons; one tap hides them once no second one has followed, and one more shows them.</summary>
    [Test]
    public async Task One_tap_hides_the_buttons_and_one_more_shows_them()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        var changes = 0;
        large.Changed += () => changes++;
        await Assert.That(large.AreButtonsShown).IsTrue();

        Tap(large, 200, 300, 0);
        await Assert.That(large.IsTapPending).IsTrue();
        await Assert.That(large.AreButtonsShown).IsTrue();
        large.Waited();
        await Assert.That(large.AreButtonsShown).IsFalse();
        await Assert.That(large.IsTapPending).IsFalse();

        Tap(large, 200, 300, 2000);
        large.Waited();
        await Assert.That(large.AreButtonsShown).IsTrue();
        await Assert.That(changes).IsEqualTo(2);
    }

    /// <summary>Two taps change the size and not the buttons, also when the wait ends while the second finger is down.</summary>
    [Test]
    public async Task Two_taps_leave_the_buttons()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        large.Pressed(1, 200, 300, At(0));
        large.Released(1, At(60));
        large.Pressed(2, 205, 300, At(200));
        large.Waited();
        large.Released(2, At(260));
        large.Waited();
        await Assert.That(large.AreButtonsShown).IsTrue();
        await Assert.That(large.IsWhole).IsTrue();
    }

    /// <summary>A drag, a rest, two fingers and a finger Android takes are no tap; nor is a tap with a drag right after it.</summary>
    [Test]
    [Arguments("moved")]
    [Arguments("rested")]
    [Arguments("lost")]
    [Arguments("two fingers")]
    [Arguments("tap and drag")]
    public async Task What_is_no_tap_leaves_the_buttons(string what)
    {
        var large = Opened(3000, 3000, 1500, 1500);
        if (what == "tap and drag")
        {
            Tap(large, 200, 300, 0);
        }

        large.Pressed(1, 200, 300, At(150));
        switch (what)
        {
            case "moved" or "tap and drag":
                large.Moved(1, 250, 300);
                large.Released(1, At(200));
                break;
            case "rested":
                large.Released(1, At(900));
                break;
            case "lost":
                large.Lost(1);
                break;
            default:
                large.Pressed(2, 300, 300, At(160));
                large.Released(2, At(190));
                large.Released(1, At(200));
                break;
        }

        large.Waited();
        await Assert.That(large.AreButtonsShown).IsTrue().Because(what);
    }

    /// <summary>Two taps in two places are two taps of their own: the buttons are hidden and shown again.</summary>
    [Test]
    public async Task Two_taps_far_apart_are_one_each()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        Tap(large, 100, 300, 0);
        Tap(large, 300, 300, 100);
        await Assert.That(large.AreButtonsShown).IsFalse();
        large.Waited();
        await Assert.That(large.AreButtonsShown).IsTrue();
    }

    [Test]
    public async Task With_a_screen_reader_the_buttons_never_hide()
    {
        var large = Opened(3000, 3000, 1500, 1500);
        Tap(large, 200, 300, 0);
        large.Waited();
        large.AlwaysShowsButtons = true;
        await Assert.That(large.AreButtonsShown).IsTrue();

        Tap(large, 200, 300, 2000);
        large.Waited();
        await Assert.That(large.AreButtonsShown).IsTrue();
    }

    /// <summary>
    /// All of a drawing is where no button lies, and as large as it can be there: upright between the two rows, on its side
    /// between the rows or between the buttons at the two sides, whichever gives more.
    /// </summary>
    [Test]
    [Arguments(400, 800, 3000, 500)]
    [Arguments(400, 800, 500, 3000)]
    [Arguments(800, 400, 3000, 500)]
    [Arguments(800, 400, 500, 3000)]
    [Arguments(800, 400, 1000, 1000)]
    [Arguments(800, 400, 100, 60)]
    public async Task All_of_it_is_shown_where_no_button_lies(double roomWidth, double roomHeight, double width, double height)
    {
        var buttons = Buttons(roomWidth, roomHeight);
        var large = new LargeDiagram();
        large.Take(Picture(width, height, width / 2, height / 2), roomWidth, roomHeight, Text, buttons);
        large.ShowAll();

        var drawn = new RoomArea(large.X, large.Y, large.X + (width * large.Scale), large.Y + (height * large.Scale));
        foreach (var button in buttons)
        {
            var apart = drawn.Right <= button.Left + 0.01 || drawn.Left >= button.Right - 0.01
                || drawn.Bottom <= button.Top + 0.01 || drawn.Top >= button.Bottom - 0.01;
            await Assert.That(apart).IsTrue().Because($"{drawn} under {button}");
        }

        await Assert.That(drawn.Left).IsGreaterThanOrEqualTo(-0.01);
        await Assert.That(drawn.Right).IsLessThanOrEqualTo(roomWidth + 0.01);
        var betweenTheRows = Math.Min(2, Math.Min(roomWidth / width, (roomHeight - 144) / height));
        await Assert.That(large.Scale).IsGreaterThanOrEqualTo(betweenTheRows - 0.01);
    }

    /// <summary>A tall drawing on a phone on its side gets the whole height, between the buttons at the two sides.</summary>
    [Test]
    public async Task A_tall_drawing_on_its_side_gets_the_whole_height()
    {
        var large = new LargeDiagram();
        large.Take(Picture(500, 3000, 250, 30), 800, 400, Text, Buttons(800, 400));
        large.ShowAll();
        await Assert.That(large.Scale * 3000).IsEqualTo(400).Within(0.001);
    }

    /// <summary>A drawing that fits between the buttons is in the middle of the room, not of what is left of one side.</summary>
    [Test]
    public async Task A_small_drawing_is_in_the_middle()
    {
        var large = new LargeDiagram();
        large.Take(Picture(100, 60, 50, 30), 800, 400, Text, Buttons(800, 400));
        large.ShowAll();
        await Assert.That(large.X + (50 * large.Scale)).IsEqualTo(400).Within(0.001);
        await Assert.That(large.Y + (30 * large.Scale)).IsEqualTo(200).Within(0.001);
    }

    [Test]
    public async Task The_first_look_begins_under_no_button()
    {
        var large = new LargeDiagram();
        large.Take(Picture(400, 3000, 200, 10), Width, Height, Text, Buttons(Width, Height));
        await Assert.That(large.Y).IsGreaterThanOrEqualTo(72);
    }

    [Test]
    public async Task Turning_keeps_the_buttons_as_they_were_and_fits_again()
    {
        var large = new LargeDiagram();
        var picture = Picture(3000, 500, 60, 250);
        large.Take(picture, Width, Height, Text, Buttons(Width, Height));
        large.ShowAll();
        Tap(large, 200, 300, 0);
        large.Waited();
        large.Take(picture, Height, Width, Text, Buttons(Height, Width));
        await Assert.That(large.AreButtonsShown).IsFalse();
        await Assert.That(large.IsWhole).IsTrue();
        await Assert.That(large.Scale * 3000).IsEqualTo(Height).Within(0.001);
    }

    // As the view has them: back and the name at the top left, three at the top right, three at the bottom right.
    private static RoomArea[] Buttons(double width, double height) =>
        [new(0, 0, 180, 72), new(width - 180, 0, width, 72), new(width - 220, height - 72, width, height)];

    private static void Tap(LargeDiagram large, double x, double y, double at)
    {
        large.Pressed(1, x, y, At(at));
        large.Released(1, At(at + 60));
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
