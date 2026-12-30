using Avalonia;
using Avalonia.iOS;
using DevOpsDeck.PhoneUi;
using Foundation;
using ObjCRuntime;
using UIKit;

// Where the trial's files are, and what the workflow asks for: a screen to start on, and lying on the side.
var arguments = NSProcessInfo.ProcessInfo.Arguments;
var at = Array.IndexOf(arguments, "--screen");
var documents = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)[0].Path!;
Trial.Start = new TrialStart(
    Path.Combine(NSBundle.MainBundle.BundlePath, "fixtures", "default"),
    documents,
    at >= 0 && at + 1 < arguments.Length ? arguments[at + 1] : null,
    UIDevice.CurrentDevice.SystemName + " " + UIDevice.CurrentDevice.SystemVersion,
    arguments.Contains("--landscape"));

// Before the first screen, which asks the phone for what only it has.
var app = new Lazy<DevOpsDeck.Phone.PhoneApp>(() => Trial.Open(Trial.Start));
Host.Give(IosPhone.Device(() => app.Value));

// Leaving, coming back and the text size, from the start.
IosWindow.Follow();
UIApplication.Main(args, null, typeof(AppDelegate));

/// <summary>What iOS starts; Avalonia makes the window.</summary>
[Register("AppDelegate")]
internal sealed class AppDelegate : AvaloniaAppDelegate<DeckApp>
{
    // Inter, not the system's font: with that one Avalonia draws spaces and digits far too wide on iOS.
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont();

    public AppDelegate()
    {
        Trial.Ready += () =>
        {
            IosWindow.AddBackSwipe();
            if (Trial.Start.Landscape && OperatingSystem.IsIOSVersionAtLeast(16)
                && UIApplication.SharedApplication.ConnectedScenes.ToArray<UIScene>().OfType<UIWindowScene>().FirstOrDefault() is { } scene)
            {
                scene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesIOS(UIInterfaceOrientationMask.LandscapeRight), _ => { });
            }
        };
    }
}
