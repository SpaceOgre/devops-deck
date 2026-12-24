using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.PM.Verify.Domain;
using DevOpsDeck.Phone.Links;

namespace DevOpsDeck.PhoneUi;

/// <summary>Whether Android gives this app its links, and Android's own page for it.</summary>
internal static class LinkState
{
    /// <summary>Null when Android does not say.</summary>
    internal static LinkSetup? Now()
    {
        try
        {
            var context = Application.Context;
            return context.GetSystemService(Java.Lang.Class.FromType(typeof(DomainVerificationManager))) is DomainVerificationManager manager
                && manager.GetDomainVerificationUserState(context.PackageName!) is { HostToStateMap: { } hosts } state
                    ? new LinkSetup(state.IsLinkHandlingAllowed, hosts.ToDictionary(h => h.Key, h => h.Value.IntValue() != 0))
                    : null;
        }
        catch (Exception ex) when (ex is PackageManager.NameNotFoundException or Java.Lang.RuntimeException)
        {
            return null;
        }
    }

    /// <summary>Opens Android's page; false when this phone has none.</summary>
    internal static bool OpenPage(Activity activity)
    {
        try
        {
            activity.StartActivity(new Intent(Android.Provider.Settings.ActionAppOpenByDefaultSettings, Android.Net.Uri.Parse("package:" + activity.PackageName)));
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }
}
