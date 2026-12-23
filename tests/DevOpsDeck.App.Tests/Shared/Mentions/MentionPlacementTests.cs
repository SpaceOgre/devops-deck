using Avalonia;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary>The list stays inside the window: under the <c>@</c>, else above it.</summary>
public class MentionPlacementTests
{
    private static readonly Size _window = new(900, 600);
    private static readonly Size _list = new(360, 250);

    [Test]
    [Arguments(100, 100, 100, 124, false)]
    [Arguments(880, 100, 536, 124, false)]
    [Arguments(-10, 100, 4, 124, false)]
    [Arguments(100, 500, 100, 246, true)]
    public async Task The_list_is_kept_inside_the_window(double atX, double atY, double x, double y, bool above)
    {
        var place = MentionPlacement.Place(new Rect(atX, atY, 8, 20), _list, _window, gap: 4);

        await Assert.That((place.X, place.Y, place.Above)).IsEqualTo((x, y, above));
        await Assert.That(place.Y + Math.Min(_list.Height, place.MaxHeight)).IsLessThanOrEqualTo(_window.Height);
    }

    [Test]
    public async Task With_room_nowhere_it_takes_the_larger_side_and_is_cut_to_it()
    {
        var place = MentionPlacement.Place(new Rect(100, 180, 8, 20), _list, new Size(900, 300), gap: 4);

        await Assert.That((place.Y, place.MaxHeight, place.Above)).IsEqualTo((4.0, 172.0, true));
    }
}
