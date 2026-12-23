using Android.Content;
using Android.Graphics;
using Android.Util;
using Android.Views;
using Android.Widget;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// The logo and the name over everything the app draws: while it starts, and from when it leaves the screen until it is
/// decided whether it asks who it is. A view of Android's own, because Avalonia draws on a thread of its own: one frame
/// of what was there before could be seen when the app comes back. <see cref="MainActivity"/> shows and removes it.
/// </summary>
internal sealed class Cover : FrameLayout
{
    private readonly TextView _name;

    internal Cover(Context context)
        : base(context)
    {
        // Nothing under it is touched.
        Clickable = true;
        var picture = new ImageView(context);
        picture.SetImageResource(Resource.Drawable.start);
        AddView(picture, new LayoutParams(Pixels(Sizes.Start), Pixels(Sizes.Start), GravityFlags.Center));

        // As LockView has it: a line of a fixed height at a fixed distance under the logo.
        _name = new TextView(context) { Text = "DevOpsDeck", Gravity = GravityFlags.Center, Typeface = Typeface.Create(Typeface.Default, 600, false) };
        _name.SetIncludeFontPadding(false);
        _name.SetTextSize(ComplexUnitType.Dip, (float)PhoneType.Name);
        var line = PhoneType.Name * Sizes.NameLine;
        AddView(_name, new LayoutParams(ViewGroup.LayoutParams.MatchParent, Pixels(line), GravityFlags.Center)
        {
            TopMargin = Pixels(Sizes.Logo / 2 + Sizes.UnderLogo + line / 2),
        });
    }

    internal void Colour(Color surface, Color text)
    {
        SetBackgroundColor(surface);
        _name.SetTextColor(text);
    }

    private int Pixels(double dp) => (int)Math.Round(dp * Resources!.DisplayMetrics!.Density);
}
