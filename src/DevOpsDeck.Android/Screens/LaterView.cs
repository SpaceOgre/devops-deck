using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A place that this version does not have yet, and says so.</summary>
internal sealed class LaterView : ScreenView
{
    private readonly Place _place;

    internal LaterView(Shell shell, Place place)
    {
        _place = place;
        var header = PlaceHeader.Build(shell, place, new PlaceLineView { Line = new PlaceLine(null, "Not in this version") });
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        Children.Add(Line("Browsing the code of your repositories comes in a later version of this app.").At(row: 1));
    }

    internal override bool IsOf(Screen screen) => screen is PlaceScreen { Place: var place } && place == _place;
}
