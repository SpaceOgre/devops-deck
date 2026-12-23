using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>
/// The app is closed until Android says who it is. It asks by itself once, and again on the button. The logo and the name
/// stand where <see cref="Cover"/> has them, so nothing jumps.
/// </summary>
internal sealed class LockView : ScreenView
{
    private readonly Phone.PhoneApp _app;
    private Control? _logo;
    private bool _isAsking;
    private bool _hasAsked;
    private bool? _isPossible;

    internal LockView(Phone.PhoneApp app)
    {
        _app = app;
        Draw();
        LayoutUpdated += (_, _) => PlaceLogo();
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
        var name = Centred(Ui.Text("DevOpsDeck", TextSize.Name, bold: true));
        name.LineHeight = PhoneType.Name * Sizes.NameLine;
        name.Margin = new Thickness(0, Sizes.UnderLogo, 0, Sizes.Gap);
        AutomationProperties.SetHeadingLevel(name, 1);
        _logo = Ui.Logo();
        var body = Ui.Column(Sizes.SmallGap, _logo, name);
        body.Spacing = 0;
        body.MaxWidth = Sizes.Reading;
        if (isPossible)
        {
            body.Children.Add(Centred(Ui.Text(LockWords.Locked, colour: "Text.Secondary")));
            body.Children.Add(Ui.Padded(Centred(Ui.Small(LockWords.HowToOpen)), Sizes.SmallGap));
            Children.Add(Ui.Padded(Ui.Primary("Unlock", () => _ = AskAsync(), icon: "Icon.Phone.Fingerprint"), Sizes.Gap, Sizes.Edge).At(row: 2));
        }
        else
        {
            body.Children.Add(Ui.Padded(Ui.Text(LockWords.NoScreenLock), Sizes.IconGap));
            body.Children.Add(new DisconnectBlock(_app));
        }

        // Turned on its side, or with the largest text, it may not all fit.
        Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(row: 1));
    }

    private static TextBlock Centred(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center;
        return text;
    }

    // In the middle of the whole window, as on Android's start picture: this view is only what the system bars leave of it.
    private void PlaceLogo()
    {
        if (_logo is not null && TopLevel.GetTopLevel(this) is { } top && MainActivity.Current?.MiddleBelowTop is { } middle && this.TranslatePoint(default, top) is { } place)
        {
            var above = Math.Max(Sizes.Edge, middle - place.Y - Sizes.Logo / 2);
            if (Math.Abs(_logo.Margin.Top - above) > 0.5)
            {
                _logo.Margin = new Thickness(0, above, 0, 0);
            }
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
