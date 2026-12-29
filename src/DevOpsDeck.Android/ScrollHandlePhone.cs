using Android.Animation;
using Android.Views;
using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi;

/// <summary>What the scroll handle needs of Android: the tick, the animations setting and the back gesture at the edge.</summary>
internal static class ScrollHandlePhone
{
    // Whose place Android was told last: another handle's going does not take it away.
    private static WeakReference<Control>? _owner;

    internal static void Register()
    {
        ScrollHandle.Tick = () => MainActivity.Current?.Window?.DecorView.PerformHapticFeedback(FeedbackConstants.ClockTick);
        ScrollHandle.Moves = () => ValueAnimator.AreAnimatorsEnabled();
        ScrollHandle.Claim = Claim;
    }

    // Android takes a swipe from the screen's side for back; in this rectangle it is the handle's.
    private static void Claim(Control handle, Rect? place)
    {
        // What Avalonia draws on: its places are counted from the window's top left.
        if ((MainActivity.Current?.FindViewById(Android.Resource.Id.Content) as ViewGroup)?.GetChildAt(0) is not { } view)
        {
            return;
        }

        if (place is { } rect && TopLevel.GetTopLevel(handle) is { RenderScaling: var scale })
        {
            _owner = new(handle);
            view.SystemGestureExclusionRects =
            [
                new Android.Graphics.Rect((int)(rect.Left * scale), (int)(rect.Top * scale), (int)Math.Ceiling(rect.Right * scale), (int)Math.Ceiling(rect.Bottom * scale)),
            ];
        }
        else if (_owner is not null && _owner.TryGetTarget(out var owner) && ReferenceEquals(owner, handle))
        {
            _owner = null;
            view.SystemGestureExclusionRects = [];
        }
    }
}
