using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The app is closed until Android says who it is. It asks by itself once, and again on the button.</summary>
internal sealed class LockView : ScreenView
{
    private readonly Phone.PhoneApp _app;
    private bool _isAsking;
    private bool _hasAsked;
    private bool? _isPossible;

    internal LockView(Phone.PhoneApp app)
    {
        _app = app;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => false;

    // Posted: Android asks only over an app that is in front. One that is not says so again when it is (Shell.Resumed).
    internal override void Opened()
    {
        Draw();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_hasAsked && MainActivity.Current is { IsInFront: true })
            {
                _hasAsked = true;
                _ = AskAsync();
            }
        }, DispatcherPriority.Background);
    }

    // At a start there is no activity yet, so the app's own context is asked; and the answer may change in Android's settings.
    private void Draw()
    {
        var isPossible = Fingerprint.IsPossible(Android.App.Application.Context);
        if (isPossible == _isPossible)
        {
            return;
        }

        _isPossible = isPossible;
        Children.Clear();
        var title = Ui.Text("DevOpsDeck", TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        Children.Add(Ui.Padded(title, Sizes.IconGap));
        var body = Ui.Column(Sizes.Edge, Ui.Padded(Ui.Text(isPossible
            ? "The app is locked."
            : "The app is locked, and this phone has no fingerprint or screen lock any more. Set one in Android's settings and open the app again, or remove everything and connect anew."), Sizes.IconGap));
        body.MaxWidth = Sizes.Reading;
        body.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(body.At(row: 1));
        if (isPossible)
        {
            Children.Add(Ui.Padded(Ui.Primary("Open", () => _ = AskAsync()), Sizes.Gap, Sizes.Edge).At(row: 2));
        }
        else
        {
            body.Children.Add(new DisconnectBlock(_app));
        }
    }

    private async Task AskAsync()
    {
        if (_isAsking || MainActivity.Current is not { } activity || !Fingerprint.IsPossible(activity))
        {
            return;
        }

        _isAsking = true;
        var isKnown = await Fingerprint.AskAsync(activity, "Open DevOpsDeck");
        _isAsking = false;
        if (isKnown)
        {
            await _app.UnlockAsync();
        }
    }
}
