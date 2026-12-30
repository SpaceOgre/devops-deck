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
/// The app's one activity with a screen; links come through <see cref="LinkActivity"/>. It reads nothing from the intent that starts it. A turned phone, a new theme or a split screen is handled here and nothing is made anew; a new
/// font size makes a new activity, which finds the state in <see cref="AndroidHost"/>. When Android stops the whole app, only
/// which screens were open is saved (<see cref="Phone.PhoneApp.SaveScreens"/>), or the address when a token was asked for: never a token and nothing that was read.
/// </summary>
[Activity(Name = "io.github.spaceogre.devopsdeck.MainActivity", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden,
    WindowSoftInputMode = SoftInput.AdjustResize,
    Theme = "@style/Start")]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const string ScreensKey = "screens";
    private const string AddressKey = "address";
    private const string ProfileKey = "profileFor";

    // Android makes the activity anew by itself, for another font size: nobody opened the app.
    private static bool _isMadeAnew;

    // What the splash screen was last told, which Android keeps.
    private static ThemeChoice? _told;

    private const int ProfileAnswer = 1;
    private const int ImageAnswer = 2;
    private const int ReadAtOnce = 64 * 1024;

    private BackCallback? _back;
    private Cover? _cover;
    private int _turn;

    internal static MainActivity? Current { get; private set; }

    /// <summary>The person sees it and can use it.</summary>
    internal bool IsInFront { get; private set; }

    /// <summary>The middle of the whole window, from the top of what Avalonia draws on; null while Android has not laid it out.</summary>
    internal double? MiddleBelowTop =>
        Window?.DecorView is { Height: > 0 } window && FindViewById(Android.Resource.Id.Content) is { } content
            ? (window.Height / 2.0 - content.PaddingTop) / Resources!.DisplayMetrics!.Density
            : null;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Before the first screen is made. Only a stopped process has lost its screens.
        if (!AndroidHost.WasStarted && savedInstanceState is not null)
        {
            Host.App.RestoreScreens(savedInstanceState.GetString(ScreensKey));
            Host.App.AddressToGoOnWith = savedInstanceState.GetString(AddressKey);
            Host.App.Profiles.ChoosingFor = Guid.TryParse(savedInstanceState.GetString(ProfileKey), out var project) ? project : null;
        }

        if (AndroidHost.WasStarted && !_isMadeAnew)
        {
            Host.App.OpenedAnew();
        }

        if (!_isMadeAnew)
        {
            Host.App.Links.Opened();
        }

        _isMadeAnew = false;
        AndroidHost.WasStarted = true;
        (Avalonia.Application.Current as DeckApp)?.SetFontScale(Resources!.Configuration!.FontScale);

        // Null: Avalonia's views keep nothing in Android's saved state, and a text field must not start to.
        base.OnCreate(null);
        Current = this;
        var content = FindViewById(Android.Resource.Id.Content)!;
        content.SetOnApplyWindowInsetsListener(new ContentInsets());

        // No password manager is asked to keep what is typed here.
        content.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;
        content.RequestApplyInsets();

        // Over the whole window, also behind the system bars: where Android's own start picture is.
        _cover = new Cover(this);
        ((ViewGroup)Window!.DecorView).AddView(_cover, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SplashScreen.SetOnExitAnimationListener(new NoFade());
        FollowSettings();
        FollowCover();

        // Off at the first screen, where Android's own back leaves the app, unless a selection is to be ended first.
        _back = new BackCallback();
        OnBackPressedDispatcher.AddCallback(this, _back);
        Host.App.Navigation.Changed += UpdateBack;
        Host.App.Changed += UpdateBack;
        Controls.TextSelection.Changed += UpdateBack;
        Host.App.Changed += FollowSettings;
        Host.App.Changed += FollowCover;
        UpdateBack();
    }

    protected override void OnDestroy()
    {
        Host.App.Navigation.Changed -= UpdateBack;
        Host.App.Changed -= UpdateBack;
        Controls.TextSelection.Changed -= UpdateBack;
        Host.App.Changed -= FollowSettings;
        Host.App.Changed -= FollowCover;
        _isMadeAnew = IsChangingConfigurations;
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }

        base.OnDestroy();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutString(ScreensKey, Host.App.SaveScreens());
        outState.PutString(AddressKey, Host.App.AddressToGoOnWith);
        outState.PutString(ProfileKey, Host.App.Profiles.ChoosingFor?.ToString());
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Host.App.Links.Opened();
    }

    protected override void OnResume()
    {
        base.OnResume();
        IsInFront = true;
        Controls.AgeText.Run(true);

        // First whether it asks: what is behind the cover is read again only after that.
        Host.App.Returned();
        Shell.Current?.Resumed();
    }

    protected override void OnPause()
    {
        IsInFront = false;
        Controls.AgeText.Run(false);
        Left();
        base.OnPause();
    }

    protected override void OnStop()
    {
        base.OnStop();
        Left();
    }

    // Recent apps, a sheet of Android's or the notifications in front of it: recent apps show the app as it is, and pause it
    // only later. Beside another app it stays in sight.
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus && IsInFront)
        {
            Host.App.Returned();
        }
        else if (!hasFocus && !IsInMultiWindowMode && !Fingerprint.IsAsking)
        {
            Left();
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

        // Android could give an address of Azure DevOps to this app again. Any other may have an app of its own.
        if (Phone.Links.LinkScreens.IsAzureDevOps(address))
        {
            return Browser.Open(this, address);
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

    /// <summary>Puts a text on the clipboard; Android itself says so. False when the clipboard did not take it.</summary>
    internal bool Copy(string what, string text)
    {
        if (GetSystemService(ClipboardService) is not ClipboardManager clipboard)
        {
            return false;
        }

        try
        {
            clipboard.PrimaryClip = ClipData.NewPlainText(what, text);
            return true;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }

    /// <summary>Android's own list of where to send an address.</summary>
    internal void Share(string title, Uri address) => Share(title, address.AbsoluteUri);

    /// <summary>Android's own list of where to send a text.</summary>
    internal void Share(string? title, string text)
    {
        var send = new Intent(Intent.ActionSend);
        send.SetType("text/plain");
        send.PutExtra(Intent.ExtraSubject, title);
        send.PutExtra(Intent.ExtraText, text);
        StartActivity(Intent.CreateChooser(send, (string?)null));
    }

    /// <summary>Android's own list of files, for a team profile: it gives the app that one file to read, and needs no permission.</summary>
    internal void ChooseProfile(Guid project)
    {
        Host.App.Profiles.ChoosingFor = project;
        var choose = new Intent(Intent.ActionOpenDocument);
        choose.AddCategory(Intent.CategoryOpenable);

        // A profile is JSON, and many apps that keep files do not say so.
        choose.SetType("*/*");
        try
        {
            StartActivityForResult(choose, ProfileAnswer);
        }
        catch (ActivityNotFoundException)
        {
            Host.App.Profiles.Choose(null, null);
        }
    }

    /// <summary>Android's own picker of photos, for a comment: the app gets the one image that is chosen, sees no other, and needs no permission.</summary>
    internal void ChooseImage(Phone.CommentScreen screen)
    {
        var choose = new Intent(Android.Provider.MediaStore.ActionPickImages);
        choose.SetType("image/*");
        Host.App.BeginImage(screen);
        try
        {
            StartActivityForResult(choose, ImageAnswer);
        }
        catch (ActivityNotFoundException)
        {
            Host.App.ChooseImage(static _ => new Phone.Writing.ChosenFile(null, null));
        }
    }

    protected override async void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode is not (ProfileAnswer or ImageAnswer) || resultCode != Result.Ok || data?.Data is not { } file || ContentResolver is not { } files)
        {
            return;
        }

        if (requestCode == ImageAnswer)
        {
            // Before it is read, which another app may take long for: the comment says so and waits.
            Host.App.ChooseImage(ends => Read(files, file, Phone.PhoneApp.MaxImageFile + 1, ends));
            return;
        }

        var chosen = await Task.Run(() => Read(files, file, Phone.Team.TeamProfile.MaxBytes + 1, CancellationToken.None));
        Host.App.Profiles.Choose(chosen.Name, chosen.Content?.ToArray());
    }

    // What another app gives can fail in any way it likes, and be of any length.
    private static Phone.Writing.ChosenFile Read(ContentResolver files, Android.Net.Uri file, int most, CancellationToken ends)
    {
        try
        {
            string? name = null;
            var size = 0L;
            using (var about = files.Query(file, [Android.Provider.IOpenableColumns.DisplayName, Android.Provider.IOpenableColumns.Size], null, null, null))
            {
                if (about?.MoveToFirst() == true)
                {
                    (name, size) = (about.GetString(0), about.IsNull(1) ? 0 : about.GetLong(1));
                }
            }

            using var stream = files.OpenInputStream(file);
            if (stream is null)
            {
                return new(name, null);
            }

            // As large as it says it is, so that a large one is not in memory twice; it may be wrong about that.
            var content = new MemoryStream((int)Math.Clamp(size, ReadAtOnce, most));
            var part = new byte[ReadAtOnce];
            for (var length = 1; length > 0 && content.Length < most;)
            {
                ends.ThrowIfCancellationRequested();
                length = stream.Read(part, 0, (int)Math.Min(part.Length, most - content.Length));
                content.Write(part, 0, length);
            }

            return new(name, content.GetBuffer().AsMemory(0, (int)content.Length));
        }
        catch (Exception e) when (e is Java.Lang.Exception or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            return new(null, null);
        }
    }

    /// <summary>
    /// The cover is there while nothing is drawn yet and while the app does not know whether to ask. It goes only when what
    /// is under it has been drawn.
    /// </summary>
    internal async void FollowCover()
    {
        var turn = ++_turn;
        if (!IsCoverNeeded)
        {
            await Shell.Current!.DrawnAsync();
            if (turn != _turn || IsCoverNeeded)
            {
                return;
            }
        }

        var isNeeded = IsCoverNeeded;
        _cover?.Visibility = isNeeded ? ViewStates.Visible : ViewStates.Gone;
        FindViewById(Android.Resource.Id.Content)?.ImportantForAccessibility =
            isNeeded ? ImportantForAccessibility.NoHideDescendants : ImportantForAccessibility.Auto;
    }

    private static bool IsCoverNeeded => Host.App.IsCovered || Shell.Current is not { HasContent: true };

    // An activity Android only makes anew was not left.
    private void Left()
    {
        if (!IsChangingConfigurations)
        {
            Host.App.Left();
        }
    }

    private void UpdateBack() => _back?.Enabled = Host.App.CanGoBack || Controls.TextSelection.Current is not null;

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

        // Android's own start picture is there before the app: it has to know a theme that is not the phone's.
        if (_told != settings.Theme && GetSystemService(UiModeService) is UiModeManager themes)
        {
            _told = settings.Theme;
            themes.SetApplicationNightMode((int)(settings.Theme switch
            {
                ThemeChoice.Light => UiNightMode.No,
                ThemeChoice.Dark => UiNightMode.Yes,
                ThemeChoice.AsThePhone => UiNightMode.Auto,
            }));
        }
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
            ThemeChoice.AsThePhone => (phone.UiMode & UiMode.NightMask) == UiMode.NightYes,
        };
        var theme = night ? ThemeVariant.Dark : ThemeVariant.Light;
        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme;
            var surface = Colour(app, theme, "Surface.Panel");
            Window!.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(surface));
            _cover?.Colour(surface, Colour(app, theme, "Text.Primary"));
        }

        var light = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
        Window!.InsetsController?.SetSystemBarsAppearance(night ? 0 : light, light);
    }

    private static Android.Graphics.Color Colour(Avalonia.Application app, ThemeVariant theme, string key) =>
        app.TryGetResource(key, theme, out var brush) && brush is ISolidColorBrush { Color: var c } ? new(c.R, c.G, c.B) : throw new InvalidOperationException(key);

    // The cover has the same picture in the same place: Android's fade between the two would make the logo blink.
    private sealed class NoFade : Java.Lang.Object, Android.Window.ISplashScreenOnExitAnimationListener
    {
        public void OnSplashScreenExit(Android.Window.SplashScreenView view) => view.Remove();
    }

    private sealed class BackCallback() : OnBackPressedCallback(false)
    {
        public override void HandleOnBackPressed()
        {
            Shell.Current?.BackProgress(0);

            // As in Android's own texts: the first back ends a selection.
            if (!Controls.TextSelection.End())
            {
                Host.App.Back();
            }
        }

        public override void HandleOnBackProgressed(BackEventCompat backEvent) =>
            Shell.Current?.BackProgress(Controls.TextSelection.Current is null ? backEvent.Progress : 0);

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
public sealed class DeckAndroidApplication : AvaloniaAndroidApplication<DeckApp>
{
    // Before any activity: the screens ask for the phone from the first one on.
    public DeckAndroidApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership) => AndroidPhone.Give();
}
