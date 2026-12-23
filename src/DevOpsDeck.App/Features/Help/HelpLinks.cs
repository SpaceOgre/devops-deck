using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Help;

/// <summary>A place of the app a help topic links to: the page to show, then the <c>--action</c> names that get there.</summary>
/// <param name="Title">The place as people say it (<c>Settings › Team profile › Deployments</c>), for a notice.</param>
/// <param name="Page">The page's key.</param>
/// <param name="Actions">The page's actions to start once it is shown (<c>tab:profile</c>), in order.</param>
public sealed record HelpPlace(string Title, string Page, IReadOnlyList<string> Actions);

/// <summary>
/// The links a help topic may hold besides plain text: another topic (<c>help:team-profile</c>) and a place of the app the
/// shell already has a route for (<c>place:settings-profile</c>, see <see cref="Places"/>). Anything else in a topic is
/// not a link (an http(s) address shows as plain text), and none of these
/// is a link anywhere but in a help topic (<see cref="Bundled"/>).
/// </summary>
public static class HelpLinks
{
    /// <summary>The scheme of a link to a place of the app.</summary>
    public const string PlaceScheme = "place";

    /// <summary>
    /// The places a topic may link to, each through the shell's existing routes (a page and its <c>--action</c> names):
    /// the pages of Settings, and Team profile's Deployments and Environments forms.
    /// </summary>
    public static IReadOnlyDictionary<string, HelpPlace> Places { get; } = new Dictionary<string, HelpPlace>(StringComparer.Ordinal)
    {
        ["settings-general"] = Settings("General", "general"),
        ["settings-pages"] = Settings("Pages", "pages"),
        ["settings-notifications"] = Settings("Notifications", "notifications"),
        ["settings-connection"] = Settings("Connection", "connection"),
        ["settings-folders"] = Settings("Folders and editor", "localfolders"),
        ["settings-about"] = Settings("About", "about"),
        ["settings-profile"] = new("Settings › Team profile", MainWindowViewModel.SettingsPage, ["tab:profile"]),
        ["settings-profile-deployments"] = new("Settings › Team profile › Deployments", MainWindowViewModel.SettingsPage, ["tab:profile", "profile:edit:deployments"]),
        ["settings-profile-environments"] = new("Settings › Team profile › Environments", MainWindowViewModel.SettingsPage, ["tab:profile", "profile:edit:environments"]),
    };

    /// <summary>The topic a <c>help:</c> link names, or null (another scheme, or no such topic).</summary>
    public static HelpTopic? TopicOf(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == HelpFeature.ItemKind ? HelpTopics.Find(IdOf(uri)) : null;

    /// <summary>The place a <c>place:</c> link names, or null.</summary>
    public static HelpPlace? PlaceOf(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == PlaceScheme && Places.TryGetValue(IdOf(uri), out var place) ? place : null;

    /// <summary>The app's own content for the help topic view's <c>MarkdownView.Bundled</c>: its pictures and these links.</summary>
    public static IBundledMarkdown Bundled { get; } = new HelpContent();

    private static HelpPlace Settings(string title, string tab) =>
        new($"Settings › {title}", MainWindowViewModel.SettingsPage, [$"tab:{tab}"]);

    private static string IdOf(Uri uri) => uri.OriginalString[(uri.Scheme.Length + 1)..];

    private sealed class HelpContent : IBundledMarkdown
    {
        public Stream? OpenPicture(string name) => HelpTopics.OpenPicture(name);

        public bool IsAppLink(Uri uri) => TopicOf(uri) is not null || PlaceOf(uri) is not null;
    }
}
