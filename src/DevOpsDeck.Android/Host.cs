using DevOpsDeck.App.Shared.About;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Storage;
#if FIXTURES
using DevOpsDeck.Phone.Fixtures;
#else
using DevOpsDeck.Phone.Connection;

[assembly: Android.App.UsesPermission(Android.Manifest.Permission.Internet)]
#endif

namespace DevOpsDeck.PhoneUi;

/// <summary>The app's one state, for as long as the process lives: an activity made anew finds what was there.</summary>
internal static class AndroidHost
{
    private static readonly Lazy<Phone.PhoneApp> _app = new(Create);
    private static readonly KeystoreKeys _keys = new();
    private static readonly TokenStore _secrets = new(Private("token"), _keys);

    internal static Phone.PhoneApp App => _app.Value;

    /// <summary>An activity was made in this process already, so its screens are still here.</summary>
    internal static bool WasStarted { get; set; }

    private static string Version => Android.App.Application.Context is var context
        ? context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!.VersionName ?? "?"
        : "?";

    private static string? Commit => AboutVersion.Of(typeof(AndroidHost).Assembly).Commit;

    private static bool IsRelease => AboutVersion.IsReleaseBuild(typeof(AndroidHost).Assembly);

    private static string SystemName => $"Android {Android.OS.Build.VERSION.Release} (API {(int)Android.OS.Build.VERSION.SdkInt})";

    private static string Device => $"{Android.OS.Build.Manufacturer} {Android.OS.Build.Model}";

    private static readonly PhoneOs _os = new("Android", "clear the storage of this app in Android's settings");

    private static CannotAsk? WhyNotAsk() => Fingerprint.IsPossible(Android.App.Application.Context) ? null : new CannotAsk.NoLockSet("Android's settings");

    // No backup takes this folder, whatever its rules say.
    private static string Private(string name) => Path.Combine(Android.App.Application.Context.NoBackupFilesDir!.AbsolutePath, name);

#if FIXTURES
    internal static InventedAzureDevOps Invented { get; } = InventedAzureDevOps.Open(FixtureAssets.Unpacked(Private("fixtures")));

    private static Phone.PhoneApp Create() => new(new PhoneEnvironment(Private("app"), _secrets, Invented.Time, () => Invented.Network, Version)
    {
        Moment = PhoneState.Now,
        WhyNotAsk = WhyNotAsk,
        MakeSmaller = PhotoScaler.Run,
        Keys = _keys,
        Invented = (Invented.Connection, InventedAzureDevOps.Token),
        Commit = Commit,
        Os = _os, SystemName = SystemName,
        Device = Device,
    });

    /// <summary>
    /// What is on this phone's storage of the token: the encrypted value, and whether any private file of the app has it
    /// as it is. For a page that only the fixture build has.
    /// </summary>
    internal static string Stored()
    {
        if (App.InventedToken is not { } token || _secrets.Stored is not { } stored)
        {
            return "No token is stored.";
        }

        var (found, read, notRead) = PlainText.Find(Android.App.Application.Context.DataDir!.AbsolutePath, token);
        return string.Join('\n',
            $"no_backup/token, {stored.Length} bytes:",
            Convert.ToHexString(stored),
            $"The token has {token.Length} characters. {read} private files were searched for it, as text and as a request's header has it.",
            found.Count == 0 ? "It is in none of them." : "FOUND in " + string.Join(", ", found),
            notRead.Count == 0 ? "Every file could be read." : "Not readable: " + string.Join(", ", notRead));
    }
#else
    private static Phone.PhoneApp Create() => new(new PhoneEnvironment(Private("app"), _secrets, TimeProvider.System, PhoneSession.Network, Version) { Moment = PhoneState.Now, WhyNotAsk = WhyNotAsk, MakeSmaller = PhotoScaler.Run, Keys = _keys, Commit = Commit, Os = _os, SystemName = SystemName, Device = Device, IsRelease = IsRelease });
#endif
}
