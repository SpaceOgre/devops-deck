using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using Android.Views;
using AndroidX.Activity;
using Avalonia.Android;
using Avalonia.Media;
using Avalonia.Styling;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// The app's one activity. A turned phone, a new theme or a split screen is handled here and nothing is made anew; a new
/// font size makes a new activity, which finds the state in <see cref="Host"/>. When Android stops the whole app, only
/// which screens were open is saved (<see cref="Phone.Navigation.Save"/>), or the address when a token was asked for: never a token and nothing that was read.
/// </summary>
[Activity(Name = "io.github.spaceogre.devopsdeck.MainActivity", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden,
    WindowSoftInputMode = SoftInput.AdjustResize,
    Theme = "@style/Theme.AppCompat.DayNight.NoActionBar")]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const string ScreensKey = "screens";
    private const string AddressKey = "address";

    private BackCallback? _back;

    internal static MainActivity? Current { get; private set; }

    /// <summary>The person sees it and can use it.</summary>
    internal bool IsInFront { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Before the first screen is made. Only a stopped process has lost its screens.
        if (!Host.WasStarted && savedInstanceState is not null)
        {
            Host.App.Navigation.Restore(savedInstanceState.GetString(ScreensKey));
            Host.App.AddressToGoOnWith = savedInstanceState.GetString(AddressKey);
        }

        Host.WasStarted = true;
        (Avalonia.Application.Current as DeckApp)?.SetFontScale(Resources!.Configuration!.FontScale);

        // Null: Avalonia's views keep nothing in Android's saved state, and a text field must not start to.
        base.OnCreate(null);
        Current = this;
        var content = FindViewById(Android.Resource.Id.Content)!;
        content.SetOnApplyWindowInsetsListener(new ContentInsets());

        // No password manager is asked to keep what is typed here.
        content.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;
        content.RequestApplyInsets();
        FollowSettings();

        // Off at the first screen, where Android's own back leaves the app.
        _back = new BackCallback();
        OnBackPressedDispatcher.AddCallback(this, _back);
        Host.App.Navigation.Changed += UpdateBack;
        Host.App.Changed += UpdateBack;
        Host.App.Changed += FollowSettings;
        UpdateBack();
    }

    protected override void OnDestroy()
    {
        Host.App.Navigation.Changed -= UpdateBack;
        Host.App.Changed -= UpdateBack;
        Host.App.Changed -= FollowSettings;
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }

        base.OnDestroy();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutString(ScreensKey, Host.App.Navigation.Save());
        outState.PutString(AddressKey, Host.App.AddressToGoOnWith);
    }

    protected override void OnResume()
    {
        base.OnResume();
        IsInFront = true;
        Controls.AgeText.Run(true);
        Shell.Current?.Resumed();
    }

    protected override void OnPause()
    {
        IsInFront = false;
        Controls.AgeText.Run(false);
        base.OnPause();
    }

    protected override void OnStop()
    {
        base.OnStop();

        // An activity Android only makes anew (another font size) was not left.
        if (!IsChangingConfigurations)
        {
            Host.App.Left();
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        FollowTheme();
    }

    /// <summary>Opens a web address in the browser; false when the phone has nothing for it.</summary>
    internal bool OpenInBrowser(Uri address)
    {
        if (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp)
        {
            return false;
        }

        try
        {
            StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(address.AbsoluteUri)));
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The text on the clipboard, which is empty after it.</summary>
    internal string? TakeFromClipboard()
    {
        if (GetSystemService(ClipboardService) is not ClipboardManager clipboard || clipboard.PrimaryClip is not { ItemCount: > 0 } clip)
        {
            return null;
        }

        var text = clip.GetItemAt(0)?.Text;
        if (!string.IsNullOrEmpty(text))
        {
            clipboard.ClearPrimaryClip();
        }

        return text;
    }

    /// <summary>Empties the clipboard when the token in the field is still on it; false when it is not, or Android does not say.</summary>
    internal bool EmptyClipboardOf(string? field)
    {
        if (GetSystemService(ClipboardService) is not ClipboardManager clipboard || clipboard.PrimaryClip is not { ItemCount: > 0 } clip
            || !Phone.Connection.PastedToken.IsStillOn(clip.GetItemAt(0)?.Text, field))
        {
            return false;
        }

        clipboard.ClearPrimaryClip();
        return true;
    }

    /// <summary>Android's own list of where to send an address.</summary>
    internal void Share(string title, Uri address)
    {
        var send = new Intent(Intent.ActionSend);
        send.SetType("text/plain");
        send.PutExtra(Intent.ExtraSubject, title);
        send.PutExtra(Intent.ExtraText, address.AbsoluteUri);
        StartActivity(Intent.CreateChooser(send, (string?)null));
    }

    private void UpdateBack() => _back?.Enabled = Host.App.CanGoBack;

    private void FollowSettings()
    {
        FollowTheme();
        var settings = Host.App.Settings;

        var isHidden = Host.App.BlocksScreenshots;
        if (isHidden)
        {
            Window!.AddFlags(WindowManagerFlags.Secure);
        }
        else
        {
            Window!.ClearFlags(WindowManagerFlags.Secure);
        }

        // An app that asks who it is shows nothing in the list of recent apps either.
        SetRecentsScreenshotEnabled(!isHidden && !settings.AskFingerprint);
    }

    // Avalonia does not follow a theme switched while the app runs. Behind the system bars is the app's own surface.
    // The phone's own night mode: a theme chosen here changes what this activity's configuration says.
    private void FollowTheme()
    {
        var phone = Android.Content.Res.Resources.System!.Configuration!;
        var night = Host.App.Settings.Theme switch
        {
            ThemeChoice.Light => false,
            ThemeChoice.Dark => true,
            _ => (phone.UiMode & UiMode.NightMask) == UiMode.NightYes,
        };
        var theme = night ? ThemeVariant.Dark : ThemeVariant.Light;
        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme;
            if (app.TryGetResource("Surface.Panel", theme, out var surface) && surface is ISolidColorBrush { Color: var colour })
            {
                Window!.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(new Android.Graphics.Color(colour.R, colour.G, colour.B)));
            }
        }

        var light = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
        Window!.InsetsController?.SetSystemBarsAppearance(night ? 0 : light, light);
    }

    private sealed class BackCallback() : OnBackPressedCallback(false)
    {
        public override void HandleOnBackPressed()
        {
            Shell.Current?.BackProgress(0);
            Host.App.Back();
        }

        public override void HandleOnBackProgressed(BackEventCompat backEvent) => Shell.Current?.BackProgress(backEvent.Progress);

        public override void HandleOnBackCancelled() => Shell.Current?.BackProgress(0);
    }

    // Everything the app draws is beside the system bars, the camera and the keyboard.
    private sealed class ContentInsets : Java.Lang.Object, Android.Views.View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(Android.Views.View? view, WindowInsets? insets)
        {
            ArgumentNullException.ThrowIfNull(insets);
            var safe = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime());
            view!.SetPadding(safe.Left, safe.Top, safe.Right, safe.Bottom);
            return WindowInsets.Consumed!;
        }
    }
}

[Application]
public sealed class DeckAndroidApplication(IntPtr handle, JniHandleOwnership ownership) : AvaloniaAndroidApplication<DeckApp>(handle, ownership);
