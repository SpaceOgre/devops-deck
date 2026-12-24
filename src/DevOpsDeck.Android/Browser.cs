using Android.App;
using Android.Content;
using Android.Content.PM;

namespace DevOpsDeck.PhoneUi;

/// <summary>The browser, by its name: an address this app takes from others would come back to it otherwise.</summary>
internal static class Browser
{
    /// <summary>Opens <paramref name="address"/> in the browser itself; false when the phone has none.</summary>
    internal static bool Open(Context context, Uri address)
    {
        if (Name(context) is not { } browser)
        {
            return false;
        }

        try
        {
            context.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(address.AbsoluteUri)).AddCategory(Intent.CategoryBrowsable)!
                .SetPackage(browser)!.AddFlags(ActivityFlags.NewTask));
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The browser started <paramref name="activity"/>.</summary>
    internal static bool IsFrom(Activity activity) => activity.Referrer is { Scheme: "android-app", Host: { } sender } && sender == Name(activity);

    // The one chosen in Android's settings, else the first there is. It is asked with an address that no other app takes.
    private static string? Name(Context context)
    {
        var any = new Intent(Intent.ActionView, Android.Net.Uri.Parse("https://example.com/")).AddCategory(Intent.CategoryBrowsable)!;
        var packages = context.PackageManager!;
        return new[] { packages.ResolveActivity(any, PackageInfoFlags.MatchDefaultOnly) }
            .Concat(packages.QueryIntentActivities(any, PackageInfoFlags.MatchAll))
            .Select(r => r?.ActivityInfo?.PackageName)
            .FirstOrDefault(p => p is not null && p != "android" && p != context.PackageName);
    }
}
