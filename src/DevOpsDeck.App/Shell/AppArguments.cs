using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Gallery;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The command line: <c>--gallery [full|composite|rows|details]</c>, <c>--theme dark|light|system</c>,
/// <c>--view &lt;page&gt;</c>, <c>--action &lt;name&gt;</c>, <c>--fixtures &lt;folder&gt;</c>, <c>--screenshot &lt;file.png&gt;</c>, <c>--full-height</c>, <c>--width &lt;px&gt;</c>,
/// <c>--no-profile</c>, <c>--no-connection</c> and <c>--now &lt;time&gt;</c> (fixture mode), <c>--unregister</c> and <c>-ToastActivated</c>. <c>--startup-probe</c> is read by <see cref="StartupProbe"/>, <c>--toast-check</c>
/// by <c>NotificationCommands</c>. Unknown arguments are ignored; wrong values are collected in <see cref="Errors"/>.
/// </summary>
public sealed record AppArguments
{
    public const string GalleryArgument = "--gallery";
    public const string ThemeArgument = "--theme";
    public const string ScreenshotArgument = "--screenshot";
    public const string FullHeightArgument = "--full-height";
    public const string WidthArgument = "--width";

    /// <summary>The narrowest <c>--width</c>: the window's minimum width (<c>Size.Window.MinWidth</c>).</summary>
    public const int MinWidth = 900;

    /// <summary>The widest <c>--width</c>.</summary>
    public const int MaxWidth = 3840;
    public const string ViewArgument = "--view";
    public const string FixturesArgument = "--fixtures";
    public const string ActionArgument = "--action";

    /// <summary>Removes the notification registration and exits without a window (see <c>NotificationCommands</c>).</summary>
    public const string UnregisterArgument = "--unregister";

    /// <summary>Fixture mode only: starts connected with no profile (Settings › Team profile's first state).</summary>
    public const string NoProfileArgument = "--no-profile";

    /// <summary>With <c>--fixtures</c>: starts without a connection, as on the first start.</summary>
    public const string NoConnectionArgument = "--no-connection";

    /// <summary>Fixture mode only: the clock starts at this ISO 8601 time instead of the manifest's <c>now</c>.</summary>
    public const string NowArgument = "--now";

    /// <summary>What COM starts the exe with after a click on a toast when no instance runs (<c>LocalServer32</c>).</summary>
    public const string ToastActivatedArgument = Shared.Notifications.ToastIdentity.ActivatedArgument;

    /// <summary>The <c>--view</c> value that opens the command palette over the home page.</summary>
    public const string PaletteView = "palette";

    public GalleryPage Gallery { get; init; }

    /// <summary>The <c>--theme</c> override, or null to use the theme saved in Settings.</summary>
    public ThemePreference? Theme { get; init; }

    /// <summary>The fixture folder (<c>--fixtures</c>): no network, no token, a temporary data folder.</summary>
    public string? FixturesPath { get; init; }

    /// <summary>The page to open (<c>--view &lt;page key&gt;</c> or <c>palette</c>), or null for the default.</summary>
    public string? View { get; init; }

    /// <summary>
    /// The action to start once the page has loaded (<c>--action approve</c>): opens its confirm dialog, so a
    /// screenshot can show it. Nothing is sent unless someone confirms: a direct action (<c>like-comment:…</c>, sent
    /// without a dialog) runs only in fixture mode and is refused otherwise (<see cref="RefusedAction"/>).
    /// </summary>
    public string? Action { get; init; }

    /// <summary>
    /// Why one name of <c>--action</c> is not started, or null to start it: outside fixture mode a direct action's name
    /// (<see cref="Shared.Actions.DirectActions"/>) is refused, so an <c>--action</c> never sends a write to a real
    /// organisation without Confirm, and so is one that starts a program. (A second start hands nothing of <c>--action</c> to a running instance: the
    /// single-instance message is only <c>show</c> or a toast's click.)
    /// </summary>
    public static string? RefusedAction(string name, bool fixtureMode)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (fixtureMode)
        {
            return null;
        }

        // Enter in the palette runs whatever row is highlighted, so it would get around the two refusals below.
        if (name.StartsWith(ShellActions.PaletteEnterActionName, StringComparison.OrdinalIgnoreCase))
        {
            return $"{ActionArgument}: '{name}' can run any palette row, so it runs only in fixture mode (--fixtures); nothing was run.";
        }

        // The Azure CLI chosen, the next press of Check it would run it.
        if (_startsPrograms.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase)
            || name.Trim().StartsWith(Fixtures.FixtureAzureCli.ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return $"{ActionArgument}: '{name}' starts a program, so it runs only in fixture mode (--fixtures); nothing was started.";
        }

        return Shared.Actions.DirectActions.IsDirectArgument(name)
            ? $"{ActionArgument}: '{name}' is sent without a dialog, so it runs only in fixture mode (--fixtures); nothing was sent."
            : null;
    }

    private static readonly string[] _startsPrograms = ["open-in-editor", "open-folder-in-editor", DevOpsDeck.App.Features.Connect.ConnectSignIn.AzureCliAction];

    /// <summary>Where <c>--screenshot</c> writes the PNG of the window's content, or null.</summary>
    public string? ScreenshotPath { get; init; }

    /// <summary>With <c>--full-height</c> the screenshot is 1440 wide and as tall as the content, not 900.</summary>
    public bool ScreenshotFullHeight { get; init; }

    /// <summary>
    /// With <c>--width &lt;px&gt;</c> the screenshot lays the window out that wide instead of
    /// 1440, from <see cref="MinWidth"/> to <see cref="MaxWidth"/>: a narrow window's layout (the side pane's stage) can be
    /// looked at. Null for the default.
    /// </summary>
    public int? Width { get; init; }

    /// <summary>With <c>--unregister</c>: remove the notification registration, print what went, and exit (no window).</summary>
    public bool Unregister { get; init; }

    /// <summary>With <c>--no-profile</c> and <c>--fixtures</c>: the fixture connection starts without its profile.</summary>
    public bool NoProfile { get; init; }

    /// <summary>With <c>--no-connection</c> and <c>--fixtures</c>: the app starts at Connect, as on the first start.</summary>
    public bool NoConnection { get; init; }

    /// <summary>
    /// With <c>--now &lt;time&gt;</c> and <c>--fixtures</c>: the fixture clock starts there (an ISO 8601 time, UTC unless it
    /// names an offset) instead of at the manifest's <c>now</c>, so a screenshot can show the fixtures on another day.
    /// </summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>
    /// Started by Windows after a click on a toast (<c>-ToastActivated</c>): the app starts as usual and registers its
    /// click activator, which COM then calls with the click.
    /// </summary>
    public bool ToastActivated { get; init; }

    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>The values <c>--view</c> takes, in words: <c>home, pullrequests, connect, settings or palette</c>.</summary>
    /// <param name="pageKeys">The registered pages' keys, in rail order.</param>
    public static string ViewChoices(IEnumerable<string> pageKeys)
    {
        ArgumentNullException.ThrowIfNull(pageKeys);
        return $"{string.Join(", ", pageKeys)} or {PaletteView}";
    }

    /// <summary>Reads the arguments; anything wrong is in <see cref="Errors"/>.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="pageKeys">The registered pages' keys, named in the <c>--view</c> error; null names none.</param>
    public static AppArguments Parse(IReadOnlyList<string>? args, IReadOnlyList<string>? pageKeys = null)
    {
        var result = new AppArguments();
        if (args is null)
        {
            return result;
        }

        var errors = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var next = i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
            switch (args[i])
            {
                case GalleryArgument:
                    var page = next is null ? GalleryPage.Full : ParseGalleryPage(next);
                    if (page is null)
                    {
                        errors.Add($"{GalleryArgument}: unknown page '{next}' (use full, composite, rows or details).");
                    }
                    else
                    {
                        result = result with { Gallery = page.Value };
                    }

                    i += next is null ? 0 : 1;
                    break;

                case ThemeArgument:
                    var theme = ParseTheme(next);
                    if (theme is null)
                    {
                        errors.Add($"{ThemeArgument}: expected dark, light or system.");
                    }
                    else
                    {
                        result = result with { Theme = theme.Value };
                    }

                    i += next is null ? 0 : 1;
                    break;

                case ScreenshotArgument:
                    if (next is null)
                    {
                        errors.Add($"{ScreenshotArgument}: expected a file name.");
                    }
                    else
                    {
                        result = result with { ScreenshotPath = next };
                        i++;
                    }

                    break;

                case ViewArgument:
                    if (next is null)
                    {
                        errors.Add(pageKeys is null ? $"{ViewArgument}: expected a page name." : $"{ViewArgument}: expected a page name ({ViewChoices(pageKeys)}).");
                    }
                    else
                    {
                        result = result with { View = next.ToLowerInvariant() };
                        i++;
                    }

                    break;

                case FixturesArgument:
                    if (next is null)
                    {
                        errors.Add($"{FixturesArgument}: expected a folder with a manifest.json.");
                    }
                    else
                    {
                        result = result with { FixturesPath = next };
                        i++;
                    }

                    break;

                case ActionArgument:
                    if (next is null)
                    {
                        errors.Add($"{ActionArgument}: expected an action name, such as approve.");
                    }
                    else
                    {
                        result = result with { Action = next };
                        i++;
                    }

                    break;

                case WidthArgument:
                    if (int.TryParse(next, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var width)
                        && width is >= MinWidth and <= MaxWidth)
                    {
                        result = result with { Width = width };
                    }
                    else
                    {
                        errors.Add($"{WidthArgument}: expected a width in pixels from {MinWidth} to {MaxWidth}.");
                    }

                    i += next is null ? 0 : 1;
                    break;

                case FullHeightArgument:
                    result = result with { ScreenshotFullHeight = true };
                    break;

                case UnregisterArgument:
                    result = result with { Unregister = true };
                    break;

                case NoConnectionArgument:
                    result = result with { NoConnection = true };
                    break;
                case NoProfileArgument:
                    result = result with { NoProfile = true };
                    break;

                case NowArgument:
                    if (DateTimeOffset.TryParse(next, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var now))
                    {
                        result = result with { Now = now };
                    }
                    else
                    {
                        errors.Add($"{NowArgument}: expected an ISO 8601 time, such as 2026-12-24T09:30:00Z.");
                    }

                    i += next is null ? 0 : 1;
                    break;

                case ToastActivatedArgument:
                    result = result with { ToastActivated = true };
                    break;
            }
        }

        if (result.Now is not null && result.FixturesPath is null)
        {
            errors.Add($"{NowArgument}: only with {FixturesArgument} (the real clock is never moved).");
        }

        return result with { Errors = errors };
    }

    private static GalleryPage? ParseGalleryPage(string value) => value.ToUpperInvariant() switch
    {
        "FULL" => GalleryPage.Full,
        "COMPOSITE" => GalleryPage.Composite,
        "ROWS" => GalleryPage.Rows,
        "DETAILS" => GalleryPage.Details,
        _ => null,
    };

    private static ThemePreference? ParseTheme(string? value) => value?.ToUpperInvariant() switch
    {
        "DARK" => ThemePreference.Dark,
        "LIGHT" => ThemePreference.Light,
        "SYSTEM" => ThemePreference.System,
        _ => null,
    };
}
