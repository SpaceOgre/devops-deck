using Avalonia.Styling;
using CoreGraphics;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.PhoneUi.Controls;
using Foundation;
using UIKit;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// The window the screens are in: leaving and coming back, the cover the app switcher sees, the swipe back from the left
/// edge and the text size set in iOS.
/// </summary>
internal static class IosWindow
{
    // The most the screens are made for, as on Android; iOS has larger sizes still.
    private const double LargestText = 2;

    // The size of iOS's body text as it comes.
    private const int BodyText = 17;

    private static readonly List<NSObject> _observers = [];
    private static UIView? _cover;
    private static int _turn;
    private static bool _wasLeft;

    private static bool _wasInFront;

    /// <summary>The person sees the app and can use it.</summary>
    internal static bool IsInFront { get; private set; }

    private static UIWindow? Window => UIApplication.SharedApplication.ConnectedScenes.ToArray<UIScene>().OfType<UIWindowScene>()
        .SelectMany(scene => scene.Windows).OrderByDescending(window => window.IsKeyWindow).FirstOrDefault();

    /// <summary>What is in front of everything, which a sheet is presented over.</summary>
    internal static UIViewController? Top
    {
        get
        {
            var top = Window?.RootViewController;
            while (top?.PresentedViewController is { IsBeingDismissed: false } next)
            {
                top = next;
            }

            return top;
        }
    }

    /// <summary>The system's text size, 1 as it comes.</summary>
    internal static double FontScale =>
        Math.Round(Math.Min((double)UIFontMetrics.DefaultMetrics.GetScaledValue(BodyText) / BodyText, LargestText), 2);

    /// <summary>Listens to iOS from the start of the app.</summary>
    internal static void Follow()
    {
        _observers.Add(UIApplication.Notifications.ObserveWillResignActive((_, _) => Resigned()));
        _observers.Add(UIApplication.Notifications.ObserveDidEnterBackground((_, _) => Left()));
        _observers.Add(UIApplication.Notifications.ObserveDidBecomeActive((_, _) => BecameActive()));
        _observers.Add(UIApplication.Notifications.ObserveContentSizeCategoryChanged((_, _) => TextSizeChanged()));
    }

    /// <summary>A swipe from the left edge does what Android's back does, and the screen follows the finger a little.</summary>
    internal static void AddBackSwipe()
    {
        Window?.AddGestureRecognizer(new UIScreenEdgePanGestureRecognizer(Swiped)
        {
            Edges = UIRectEdge.Left,
            ShouldBegin = _ => Host.App.CanGoBack || TextSelection.Current is not null,
        });
    }

    /// <summary>
    /// The cover is there while the app does not know whether to ask, and while it is not in front and keeps its content to
    /// itself. It goes only when what is under it has been drawn.
    /// </summary>
    internal static async void FollowCover()
    {
        FollowTheme();
        var turn = ++_turn;
        if (IsCoverNeeded)
        {
            // At once: iOS takes its picture for the app switcher as soon as the app has left.
            if (_cover is null && Window is { } window)
            {
                window.AddSubview(_cover = Cover(window.Bounds));
            }

            return;
        }

        if (_cover is null)
        {
            return;
        }

        if (Shell.Current is { } shell)
        {
            await shell.DrawnAsync();
        }

        if (turn == _turn && !IsCoverNeeded)
        {
            _cover?.RemoveFromSuperview();
            _cover = null;
        }
    }

    private static bool IsCoverNeeded =>
        Host.App.IsCovered || !IsInFront && !IosLock.IsAsking && (Host.App.Settings.AskFingerprint || Host.App.BlocksScreenshots);

    // The app switcher, a call, the control centre: in front of the app, which was not left.
    private static void Resigned()
    {
        IsInFront = false;
        AgeText.Run(false);
        FollowCover();
    }

    // Left for another app or the home screen, or the phone's screen went off.
    private static void Left()
    {
        _wasLeft = true;
        Host.App.Left();
    }

    private static void BecameActive()
    {
        IsInFront = true;
        AgeText.Run(true);

        // At the start too: the lock asks only over an app that is in front.
        if (_wasLeft || !_wasInFront)
        {
            (_wasLeft, _wasInFront) = (false, true);

            // First whether it asks: what is behind the cover is read again only after that.
            Host.App.Returned();
            Shell.Current?.Resumed();
        }

        FollowCover();
    }

    // Android makes its activity anew for another size; here the screens are drawn anew.
    private static void TextSizeChanged()
    {
        if (Avalonia.Application.Current is DeckApp app && PhoneType.Factor != FontScale)
        {
            app.SetFontScale(FontScale);
            app.Redraw();
        }
    }

    private static void Swiped(UIScreenEdgePanGestureRecognizer swipe)
    {
        if (swipe.View is not { } view)
        {
            return;
        }

        var progress = Math.Clamp((double)(swipe.TranslationInView(view).X / view.Bounds.Width), 0, 1);
        switch (swipe.State)
        {
            case UIGestureRecognizerState.Changed:
                Shell.Current?.BackProgress(TextSelection.Current is null ? progress : 0);
                break;
            case UIGestureRecognizerState.Ended:
                Shell.Current?.BackProgress(0);

                // Far enough, or flung. As on Android, the first back ends a selection.
                if ((progress > 0.3 || swipe.VelocityInView(view).X > 500) && !TextSelection.End())
                {
                    Host.App.Back();
                }

                break;
            case UIGestureRecognizerState.Cancelled or UIGestureRecognizerState.Failed:
                Shell.Current?.BackProgress(0);
                break;
        }
    }

    // A theme chosen in the app, or the phone's.
    private static void FollowTheme()
    {
        var choice = Host.App.Settings.Theme;
        if (Window is { } window)
        {
            window.OverrideUserInterfaceStyle = choice switch
            {
                ThemeChoice.Light => UIUserInterfaceStyle.Light,
                ThemeChoice.Dark => UIUserInterfaceStyle.Dark,
                ThemeChoice.AsThePhone => UIUserInterfaceStyle.Unspecified,
            };
        }

        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = choice switch
            {
                ThemeChoice.Light => ThemeVariant.Light,
                ThemeChoice.Dark => ThemeVariant.Dark,
                ThemeChoice.AsThePhone => ThemeVariant.Default,
            };
        }
    }

    private static UIView Cover(CGRect bounds)
    {
        var cover = new UIView(bounds) { AutoresizingMask = UIViewAutoresizing.FlexibleDimensions, BackgroundColor = UIColor.SystemBackground };
        cover.AddSubview(new UILabel(bounds)
        {
            AutoresizingMask = UIViewAutoresizing.FlexibleDimensions,
            Text = "DevOpsDeck",
            TextAlignment = UITextAlignment.Center,
            Font = UIFont.SystemFontOfSize(22, UIFontWeight.Semibold),
            TextColor = UIColor.Label,
        });
        return cover;
    }
}
