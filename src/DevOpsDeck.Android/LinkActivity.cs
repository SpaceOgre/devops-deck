using Android.App;
using Android.Content;
using Android.OS;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// Takes a tapped or shared link and is gone: it has no screen and is in no list of recent apps. The app's state keeps what
/// was recognised (<see cref="Phone.Links.PhoneLinks"/>), so the address reaches neither the main activity nor its saved state.
/// </summary>
[Activity(Name = "io.github.spaceogre.devopsdeck.LinkActivity", Exported = true, NoHistory = true, ExcludeFromRecents = true,
    TaskAffinity = "", Theme = "@android:style/Theme.NoDisplay")]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeType = "text/plain")]
// Android's patterns do not go back over what they matched, so each number of parts before the marker has its own: none to
// two, for both forms of an organisation's address, with and without the project.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "https", DataHosts = ["dev.azure.com", "*.visualstudio.com"],
    DataPathAdvancedPatterns =
    [
        "/_workitems/edit/.*", "/[^/]+/_workitems/edit/.*", "/[^/]+/[^/]+/_workitems/edit/.*",
        "/_git/[^/]+/pullrequest/.*", "/[^/]+/_git/[^/]+/pullrequest/.*", "/[^/]+/[^/]+/_git/[^/]+/pullrequest/.*",
        "/_git/[^/]+", "/[^/]+/_git/[^/]+", "/[^/]+/[^/]+/_git/[^/]+",
        "/_build/results", "/[^/]+/_build/results", "/[^/]+/[^/]+/_build/results",
        "/_wiki/wikis/.*", "/[^/]+/_wiki/wikis/.*", "/[^/]+/[^/]+/_wiki/wikis/.*",
    ])]
public sealed class LinkActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (savedInstanceState is null)
        {
            Receive();
        }

        Finish();
    }

    private void Receive()
    {
        var isShared = Intent?.Action == Intent.ActionSend;
        var links = Host.App.Links;
        var receipt = links.Receive(Text(isShared), isShared, Browser.IsFrom(this));
        if (receipt.Browser is { } address && !Browser.Open(this, address))
        {
            receipt = links.Say(Phone.Links.LinkWords.NoBrowser);
        }

        // The same intent as the launcher's, with nothing in it: Android brings the app to the front, or starts it.
        if (receipt.OpensApp && PackageManager!.GetLaunchIntentForPackage(PackageName!) is { } app)
        {
            StartActivity(app);
        }
    }

    // Another app wrote the intent: one that cannot be read is one without a link.
    private string? Text(bool isShared)
    {
        try
        {
            return isShared ? Intent!.GetCharSequenceExtra(Intent.ExtraText) : Intent?.DataString;
        }
        catch (Java.Lang.RuntimeException)
        {
            return null;
        }
    }
}
